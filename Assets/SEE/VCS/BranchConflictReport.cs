using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// The outcome of a <see cref="BranchConflictAnalysis"/>: for every pair of
    /// active branches, whether merging them would conflict within the scope of
    /// the city, and in which files.
    /// </summary>
    /// <remarks>
    /// Holds names and SHAs only, no object of LibGit2Sharp, so that it can be
    /// handed from the thread it was worked out on to any other and outlive
    /// the repository it was worked out from.
    /// </remarks>
    public sealed class BranchConflictReport
    {
        /// <summary>
        /// The outcome for a single pair of branches.
        /// </summary>
        public sealed class PairOutcome
        {
            /// <summary>
            /// The name of the branch merged into, the one listed first.
            /// </summary>
            public string First { get; }

            /// <summary>
            /// The SHA of the tip of <see cref="First"/> the outcome was worked out for.
            /// </summary>
            public string FirstSha { get; }

            /// <summary>
            /// The name of the branch to be merged, the one listed second.
            /// </summary>
            public string Second { get; }

            /// <summary>
            /// The SHA of the tip of <see cref="Second"/> the outcome was worked out for.
            /// </summary>
            public string SecondSha { get; }

            /// <summary>
            /// Why the pair was skipped without being merged;
            /// <see cref="TrialMergeMatrix.SkipReason.None"/> if it was merged.
            /// </summary>
            public TrialMergeMatrix.SkipReason Skipped { get; }

            /// <summary>
            /// Whether merging the two branches would conflict in at least one file
            /// within the scope.
            /// </summary>
            public bool HasConflicts => ConflictingPaths.Count > 0;

            /// <summary>
            /// The paths of the files within the scope the merge would conflict in,
            /// sorted. Empty for a skipped pair.
            /// </summary>
            public IReadOnlyList<string> ConflictingPaths { get; }

            /// <summary>
            /// Whether the merge would also conflict in at least one file outside
            /// the scope. Those files are not listed.
            /// </summary>
            public bool HasConflictsOutsideScope { get; }

            /// <summary>
            /// Whether the outcome was taken from the cache rather than worked out.
            /// This includes an outcome worked out earlier in the same analysis for
            /// another pair of branches pointing at the same two commits.
            /// </summary>
            public bool FromCache { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="first">The name of the branch listed first.</param>
            /// <param name="firstSha">The SHA of its tip.</param>
            /// <param name="second">The name of the branch listed second.</param>
            /// <param name="secondSha">The SHA of its tip.</param>
            /// <param name="skipped">Why the pair was skipped, if it was.</param>
            /// <param name="conflictingPaths">The conflicting paths within the scope.</param>
            /// <param name="hasConflictsOutsideScope">Whether there are conflicts outside the scope.</param>
            /// <param name="fromCache">Whether the outcome was taken from the cache.</param>
            internal PairOutcome(string first, string firstSha, string second, string secondSha,
                                 TrialMergeMatrix.SkipReason skipped, IReadOnlyList<string> conflictingPaths,
                                 bool hasConflictsOutsideScope, bool fromCache)
            {
                First = first;
                FirstSha = firstSha;
                Second = second;
                SecondSha = secondSha;
                Skipped = skipped;
                ConflictingPaths = conflictingPaths;
                HasConflictsOutsideScope = hasConflictsOutsideScope;
                FromCache = fromCache;
            }
        }

        /// <summary>
        /// The number of branches the city selects, before those not active
        /// were left out.
        /// </summary>
        public int SelectedBranchCount { get; }

        /// <summary>
        /// The names of the active branches, in the order of preference of the
        /// selection.
        /// </summary>
        public IReadOnlyList<string> ActiveBranches { get; }

        /// <summary>
        /// The names of the branches with a recent commit that were left out because
        /// they are merged into <see cref="DefaultBranch"/> already; empty if merged
        /// branches took part. See <see cref="ActiveBranchSelection"/> for what counts
        /// as merged.
        /// </summary>
        public IReadOnlyList<string> MergedLeftOut { get; }

        /// <summary>
        /// The name of the branch origin/HEAD refers to, which is active whatever
        /// the date of its last commit; null if origin/HEAD is not set or refers
        /// to a branch the city does not select.
        /// </summary>
        public string DefaultBranch { get; }

        /// <summary>
        /// The SHA of the tip of every one of <see cref="ActiveBranches"/>, by name,
        /// as read when the analysis started; the tips the pairs were merged at.
        /// </summary>
        public IReadOnlyDictionary<string, string> Tips { get; }

        /// <summary>
        /// How many days old the last commit of a branch may at most be for the
        /// branch to be active.
        /// </summary>
        public int ActiveDays { get; }

        /// <summary>
        /// One entry for every unordered pair of <see cref="ActiveBranches"/>:
        /// the first branch with each later one, then the second with each later
        /// one, and so on.
        /// </summary>
        public IReadOnlyList<PairOutcome> Pairs { get; }

        /// <summary>
        /// How long the analysis took.
        /// </summary>
        public TimeSpan Elapsed { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="selectedBranchCount">The number of branches selected.</param>
        /// <param name="activeBranches">The names of the active branches.</param>
        /// <param name="defaultBranch">The branch origin/HEAD refers to, or null.</param>
        /// <param name="activeDays">The age limit for a branch to be active, in days.</param>
        /// <param name="pairs">The outcome for every pair.</param>
        /// <param name="elapsed">How long the analysis took.</param>
        /// <param name="tips">The SHA of the tip of every active branch, by name;
        /// null for none.</param>
        /// <param name="mergedLeftOut">The merged branches left out; null for none.</param>
        internal BranchConflictReport(int selectedBranchCount, IReadOnlyList<string> activeBranches,
                                      string defaultBranch, int activeDays,
                                      IReadOnlyList<PairOutcome> pairs, TimeSpan elapsed,
                                      IReadOnlyDictionary<string, string> tips = null,
                                      IReadOnlyList<string> mergedLeftOut = null)
        {
            SelectedBranchCount = selectedBranchCount;
            ActiveBranches = activeBranches;
            DefaultBranch = defaultBranch;
            Tips = tips ?? new Dictionary<string, string>();
            MergedLeftOut = mergedLeftOut ?? Array.Empty<string>();
            ActiveDays = activeDays;
            Pairs = pairs;
            Elapsed = elapsed;
        }

        /// <summary>
        /// The number of pairs skipped for <paramref name="reason"/>;
        /// for <see cref="TrialMergeMatrix.SkipReason.None"/>, the number of pairs merged.
        /// </summary>
        /// <param name="reason">The reason asked for.</param>
        /// <returns>The number of pairs.</returns>
        public int Count(TrialMergeMatrix.SkipReason reason)
        {
            return Pairs.Count(pair => pair.Skipped == reason);
        }

        /// <summary>
        /// A summary in a single line, for the console.
        /// </summary>
        /// <param name="cityName">The name of the city the analysis was made for.</param>
        /// <returns>The summary.</returns>
        public string Summary(string cityName)
        {
            int sameCommit = Count(TrialMergeMatrix.SkipReason.SameCommit);
            int ancestor = Count(TrialMergeMatrix.SkipReason.Ancestor);
            string always = DefaultBranch == null ? "" : $", {DefaultBranch} always";
            return $"Trial merge of city \"{cityName}\": "
                + $"{ActiveBranches.Count} of {SelectedBranchCount} branches active "
                + $"(last commit within {ActiveDays} days{always}), "
                + $"{MergedLeftOut.Count} merged branches left out; "
                + $"{Pairs.Count} pairs, {sameCommit + ancestor} skipped "
                + $"({sameCommit} same commit, {ancestor} ancestor), "
                + $"{Pairs.Count(pair => pair.HasConflicts)} in conflict within the city, "
                + $"{Pairs.Count(pair => pair.HasConflictsOutsideScope)} in conflict outside it, "
                + $"{Pairs.Count(pair => pair.FromCache)} from the cache; "
                + $"{Elapsed.TotalMilliseconds:F0} ms.";
        }
    }
}
