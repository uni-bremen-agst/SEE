using LibGit2Sharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SEE.VCS
{
    /// <summary>
    /// The outcome of a <see cref="TrialMerge"/> for every unordered pair of
    /// a list of branches of a git repository.
    /// </summary>
    /// <remarks>
    /// A pair whose merge cannot conflict is skipped without merging: one whose
    /// two branches point at the same commit, and one of which one branch is an
    /// ancestor of the other, that is, where their merge base is the tip of one
    /// of them. Merging those would be a fast-forward.
    ///
    /// As for <see cref="TrialMerge"/>, HEAD, the index, the working tree and
    /// the references are left as they are, but libgit2 may write unreferenced
    /// objects into .git/objects.
    /// </remarks>
    public sealed class TrialMergeMatrix
    {
        /// <summary>
        /// Why a pair was skipped without being merged.
        /// </summary>
        public enum SkipReason
        {
            /// <summary>
            /// The pair was not skipped: it was merged.
            /// </summary>
            None,
            /// <summary>
            /// Both branches point at the same commit.
            /// </summary>
            SameCommit,
            /// <summary>
            /// The tip of one branch is an ancestor of the tip of the other.
            /// </summary>
            Ancestor
        }

        /// <summary>
        /// The outcome for a single pair of branches.
        /// </summary>
        public sealed class Pair
        {
            /// <summary>
            /// The name of the branch merged into, the one listed first.
            /// </summary>
            public string First { get; }

            /// <summary>
            /// The name of the branch to be merged, the one listed second.
            /// </summary>
            public string Second { get; }

            /// <summary>
            /// Why the pair was skipped; <see cref="SkipReason.None"/> if it was merged.
            /// </summary>
            public SkipReason Skipped { get; }

            /// <summary>
            /// Whether merging the two branches would conflict. Never true for a
            /// skipped pair.
            /// </summary>
            public bool HasConflicts => ConflictingPaths.Count > 0;

            /// <summary>
            /// The paths of the files the merge would conflict in, as
            /// <see cref="TrialMerge.ConflictingPaths"/> states them. Empty for a
            /// skipped pair.
            /// </summary>
            public IReadOnlyList<string> ConflictingPaths { get; }

            /// <summary>
            /// How long working out the outcome for this pair took, including the
            /// checks for skipping it.
            /// </summary>
            public TimeSpan Elapsed { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="first">The name of the branch listed first.</param>
            /// <param name="second">The name of the branch listed second.</param>
            /// <param name="skipped">Why the pair was skipped, if it was.</param>
            /// <param name="conflictingPaths">The paths of the conflicting files.</param>
            /// <param name="elapsed">How long working out the outcome took.</param>
            internal Pair(string first, string second, SkipReason skipped,
                          IReadOnlyList<string> conflictingPaths, TimeSpan elapsed)
            {
                First = first;
                Second = second;
                Skipped = skipped;
                ConflictingPaths = conflictingPaths;
                Elapsed = elapsed;
            }
        }

        /// <summary>
        /// One entry for every unordered pair of the branches given to
        /// <see cref="Compute"/>, in the order of that list: the first branch
        /// with each later one, then the second with each later one, and so on.
        /// </summary>
        public IReadOnlyList<Pair> Pairs { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="pairs">The outcome for every pair.</param>
        private TrialMergeMatrix(IReadOnlyList<Pair> pairs)
        {
            Pairs = pairs;
        }

        /// <summary>
        /// The number of pairs skipped for <paramref name="reason"/>;
        /// for <see cref="SkipReason.None"/>, the number of pairs merged.
        /// </summary>
        /// <param name="reason">The reason asked for.</param>
        /// <returns>The number of pairs.</returns>
        public int Count(SkipReason reason)
        {
            return Pairs.Count(pair => pair.Skipped == reason);
        }

        /// <summary>
        /// Carries out the trial merge of every unordered pair of
        /// <paramref name="branchNames"/> in <paramref name="repository"/>,
        /// skipping those whose merge cannot conflict.
        /// </summary>
        /// <param name="repository">The repository holding the branches.</param>
        /// <param name="branchNames">The names of the branches, as
        /// <see cref="TrialMerge.Run"/> accepts them, e.g. <c>origin/master</c>.
        /// A name listed twice makes a pair skipped as <see cref="SkipReason.SameCommit"/>.</param>
        /// <param name="token">Checked before each pair; the computation stops by
        /// throwing an <see cref="OperationCanceledException"/> once it is cancelled.</param>
        /// <param name="changePercentage">Called after each pair with the share of
        /// pairs done so far, from 0 to 1; may be null.</param>
        /// <returns>The outcome for every pair.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="repository"/>,
        /// <paramref name="branchNames"/> or any name in it is null.</exception>
        /// <exception cref="ArgumentException">Thrown, before any pair is merged, if
        /// <paramref name="repository"/> has no branch of one of the names.</exception>
        /// <exception cref="OperationCanceledException">Thrown if <paramref name="token"/>
        /// is cancelled.</exception>
        public static TrialMergeMatrix Compute(Repository repository, IList<string> branchNames,
                                               CancellationToken token,
                                               Action<float> changePercentage = null)
        {
            if (repository == null)
            {
                throw new ArgumentNullException(nameof(repository));
            }
            if (branchNames == null)
            {
                throw new ArgumentNullException(nameof(branchNames));
            }

            // All tips are looked up first, so that a misspelt name is reported
            // before any time has been spent merging.
            Commit[] tips = new Commit[branchNames.Count];
            for (int i = 0; i < branchNames.Count; i++)
            {
                tips[i] = TipOf(repository, branchNames[i]);
            }

            int total = branchNames.Count * (branchNames.Count - 1) / 2;
            List<Pair> pairs = new(total);
            for (int i = 0; i < branchNames.Count; i++)
            {
                for (int j = i + 1; j < branchNames.Count; j++)
                {
                    token.ThrowIfCancellationRequested();
                    pairs.Add(Outcome(repository, branchNames[i], tips[i], branchNames[j], tips[j]));
                    changePercentage?.Invoke((float)pairs.Count / total);
                }
            }
            return new TrialMergeMatrix(pairs);
        }

        /// <summary>
        /// The outcome for the pair of the branches <paramref name="first"/> and
        /// <paramref name="second"/>, whose tips are <paramref name="firstTip"/>
        /// and <paramref name="secondTip"/>.
        /// </summary>
        /// <param name="repository">The repository holding the branches.</param>
        /// <param name="first">The name of the branch merged into.</param>
        /// <param name="firstTip">The tip of <paramref name="first"/>.</param>
        /// <param name="second">The name of the branch to be merged.</param>
        /// <param name="secondTip">The tip of <paramref name="second"/>.</param>
        /// <returns>The outcome.</returns>
        /// <remarks>
        /// The tips are merged as given; the names are not looked up again, so
        /// that a branch moved in the meantime, for instance by a fetch, does
        /// not change the outcome. Also used by <see cref="BranchConflictAnalysis"/>.
        /// </remarks>
        internal static Pair Outcome(Repository repository, string first, Commit firstTip,
                                     string second, Commit secondTip)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            SkipReason skipped = SkipReason.None;
            IReadOnlyList<string> conflictingPaths = Array.Empty<string>();

            if (firstTip.Id == secondTip.Id)
            {
                skipped = SkipReason.SameCommit;
            }
            else
            {
                // Null where the branches have no common ancestor; they are merged then.
                Commit mergeBase = repository.ObjectDatabase.FindMergeBase(firstTip, secondTip);
                if (mergeBase != null && (mergeBase.Id == firstTip.Id || mergeBase.Id == secondTip.Id))
                {
                    skipped = SkipReason.Ancestor;
                }
                else
                {
                    conflictingPaths = TrialMerge.Run(repository, firstTip, secondTip).ConflictingPaths;
                }
            }
            stopwatch.Stop();
            return new Pair(first, second, skipped, conflictingPaths, stopwatch.Elapsed);
        }

        /// <summary>
        /// The commit the branch <paramref name="branchName"/> of
        /// <paramref name="repository"/> points at.
        /// </summary>
        /// <param name="repository">The repository holding the branch.</param>
        /// <param name="branchName">The name of the branch.</param>
        /// <returns>The tip of the branch.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="branchName"/>
        /// is null.</exception>
        /// <exception cref="ArgumentException">Thrown if there is no such branch.</exception>
        private static Commit TipOf(Repository repository, string branchName)
        {
            if (branchName == null)
            {
                throw new ArgumentNullException(nameof(branchName));
            }
            Branch branch = repository.Branches[branchName];
            if (branch == null || branch.Tip == null)
            {
                throw new ArgumentException
                    ($"The repository at {repository.Info.Path} has no branch named '{branchName}'.",
                     nameof(branchName));
            }
            return branch.Tip;
        }
    }
}
