using LibGit2Sharp;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static SEE.VCS.WorkingTreeRepository;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="TrialMergeMatrix"/>, and for <see cref="TrialMerge"/>
    /// on remote-tracking branches and on renamed files.
    /// </summary>
    /// <remarks>
    /// Most tests work on this history, in a repository of their own:
    ///
    /// <code>
    ///          A -- D      origin/conflict-a, origin/same (both at A); origin/descendant (D)
    ///         /
    ///   B ---+--- X        origin/conflict-b
    ///         \
    ///          C           origin/clean
    /// </code>
    ///
    /// B, on the local branch HEAD refers to, holds <see cref="shared"/> and
    /// <see cref="other"/>. A and X change the same line of <see cref="shared"/>
    /// differently; D adds a file on top of A; C changes <see cref="other"/>.
    /// Except for the branch of B, the branches exist only as remote-tracking
    /// branches of origin, as they do in a clone, so that their names are
    /// resolved as such.
    /// </remarks>
    internal class TestTrialMergeMatrix
    {
        /// <summary>
        /// The file A and X change in conflicting ways.
        /// </summary>
        private const string shared = "Shared.cs";

        /// <summary>
        /// The file only C changes.
        /// </summary>
        private const string other = "Other.cs";

        /// <summary>
        /// The remote-tracking branch pointing at A.
        /// </summary>
        private const string conflictA = "origin/conflict-a";

        /// <summary>
        /// The remote-tracking branch pointing at X.
        /// </summary>
        private const string conflictB = "origin/conflict-b";

        /// <summary>
        /// Another remote-tracking branch pointing at A.
        /// </summary>
        private const string same = "origin/same";

        /// <summary>
        /// The remote-tracking branch pointing at D.
        /// </summary>
        private const string descendant = "origin/descendant";

        /// <summary>
        /// The remote-tracking branch pointing at C.
        /// </summary>
        private const string clean = "origin/clean";

        /// <summary>
        /// The repository of the current test.
        /// </summary>
        private WorkingTreeRepository repository;

        /// <summary>
        /// The git repository of <see cref="repository"/>.
        /// </summary>
        private Repository repo => repository.Repo;

        /// <summary>
        /// Creates an empty repository in a fresh directory of the temporary directory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            repository = new WorkingTreeRepository(nameof(TestTrialMergeMatrix));
        }

        /// <summary>
        /// Deletes the repository, whether the test passed or not.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            repository?.Dispose();
            repository = null;
        }

        /// <summary>
        /// <see cref="TrialMerge.Run"/> accepts the names of remote-tracking
        /// branches, here without any local branch of the same name.
        /// </summary>
        [Test]
        public void RemoteBranchesAreAccepted()
        {
            BuildHistory();
            Assert.That(repo.Branches["conflict-a"], Is.Null, "The branch must only exist as a remote-tracking one.");
            Assert.That(repo.Branches["conflict-b"], Is.Null, "The branch must only exist as a remote-tracking one.");

            TrialMerge result = TrialMerge.Run(repo, conflictA, conflictB);

            Assert.That(result.HasConflicts, Is.True);
            Assert.That(result.ConflictingPaths, Is.EqualTo(new[] { shared }));
        }

        /// <summary>
        /// Every pair is reported once, in the order of the list, either skipped
        /// for the right reason or merged with the right outcome.
        /// </summary>
        [Test]
        public void EveryPairHasItsOutcome()
        {
            string main = BuildHistory();
            List<string> branches = new() { main, conflictA, conflictB, same, descendant, clean };

            TrialMergeMatrix matrix = TrialMergeMatrix.Compute(repo, branches, CancellationToken.None);

            // Pairs in the order Compute yields them, with the expected outcome:
            // a skip reason, or the expected conflicting paths for a merged pair.
            (string, string, TrialMergeMatrix.SkipReason, string[])[] expected =
            {
                (main, conflictA, TrialMergeMatrix.SkipReason.Ancestor, null),
                (main, conflictB, TrialMergeMatrix.SkipReason.Ancestor, null),
                (main, same, TrialMergeMatrix.SkipReason.Ancestor, null),
                (main, descendant, TrialMergeMatrix.SkipReason.Ancestor, null),
                (main, clean, TrialMergeMatrix.SkipReason.Ancestor, null),
                (conflictA, conflictB, TrialMergeMatrix.SkipReason.None, new[] { shared }),
                (conflictA, same, TrialMergeMatrix.SkipReason.SameCommit, null),
                (conflictA, descendant, TrialMergeMatrix.SkipReason.Ancestor, null),
                (conflictA, clean, TrialMergeMatrix.SkipReason.None, new string[0]),
                (conflictB, same, TrialMergeMatrix.SkipReason.None, new[] { shared }),
                (conflictB, descendant, TrialMergeMatrix.SkipReason.None, new[] { shared }),
                (conflictB, clean, TrialMergeMatrix.SkipReason.None, new string[0]),
                (same, descendant, TrialMergeMatrix.SkipReason.Ancestor, null),
                (same, clean, TrialMergeMatrix.SkipReason.None, new string[0]),
                (descendant, clean, TrialMergeMatrix.SkipReason.None, new string[0]),
            };
            Assert.That(matrix.Pairs.Count, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                (string first, string second, TrialMergeMatrix.SkipReason reason, string[] paths) = expected[i];
                TrialMergeMatrix.Pair pair = matrix.Pairs[i];
                string label = $"{first} / {second}";
                Assert.That(pair.First, Is.EqualTo(first), label);
                Assert.That(pair.Second, Is.EqualTo(second), label);
                Assert.That(pair.Skipped, Is.EqualTo(reason), label);
                Assert.That(pair.ConflictingPaths, Is.EqualTo(paths ?? new string[0]), label);
                Assert.That(pair.HasConflicts, Is.EqualTo(paths != null && paths.Length > 0), label);
                Assert.That(pair.Elapsed, Is.GreaterThanOrEqualTo(TimeSpan.Zero), label);
            }
            Assert.That(matrix.Count(TrialMergeMatrix.SkipReason.SameCommit), Is.EqualTo(1));
            Assert.That(matrix.Count(TrialMergeMatrix.SkipReason.Ancestor), Is.EqualTo(7));
            Assert.That(matrix.Count(TrialMergeMatrix.SkipReason.None), Is.EqualTo(7));
        }

        /// <summary>
        /// Fewer than two branches make no pair.
        /// </summary>
        [Test]
        public void FewerThanTwoBranchesMakeNoPair()
        {
            BuildHistory();

            Assert.That(TrialMergeMatrix.Compute(repo, new List<string>(), CancellationToken.None).Pairs,
                        Is.Empty);
            Assert.That(TrialMergeMatrix.Compute(repo, new List<string> { conflictA }, CancellationToken.None).Pairs,
                        Is.Empty);
        }

        /// <summary>
        /// A branch that does not exist is reported, naming it, before any pair
        /// is worked out.
        /// </summary>
        [Test]
        public void UnknownBranchIsReportedFirst()
        {
            BuildHistory();
            int reports = 0;

            ArgumentException exception = Assert.Throws<ArgumentException>
                (() => TrialMergeMatrix.Compute(repo, new List<string> { conflictA, conflictB, "origin/nonexistent" },
                                                CancellationToken.None, _ => reports++));

            Assert.That(exception.Message, Does.Contain("'origin/nonexistent'"));
            Assert.That(reports, Is.Zero);
        }

        /// <summary>
        /// A token cancelled from the start stops the computation before any pair.
        /// </summary>
        [Test]
        public void CancelledTokenStopsBeforeAnyPair()
        {
            BuildHistory();
            using CancellationTokenSource source = new();
            source.Cancel();
            int reports = 0;

            Assert.Throws<OperationCanceledException>
                (() => TrialMergeMatrix.Compute(repo, new List<string> { conflictA, conflictB, clean },
                                                source.Token, _ => reports++));

            Assert.That(reports, Is.Zero);
        }

        /// <summary>
        /// A token cancelled after the first pair stops the computation before
        /// the second, by an <see cref="OperationCanceledException"/>, and the
        /// repository can still be used afterwards.
        /// </summary>
        [Test]
        public void CancellationStopsBetweenPairs()
        {
            BuildHistory();
            using CancellationTokenSource source = new();
            List<float> reports = new();

            Assert.Throws<OperationCanceledException>
                (() => TrialMergeMatrix.Compute(repo, new List<string> { conflictA, conflictB, clean },
                                                source.Token,
                                                share =>
                                                {
                                                    reports.Add(share);
                                                    source.Cancel();
                                                }));

            Assert.That(reports, Is.EqualTo(new[] { 1f / 3 }));
            Assert.That(TrialMerge.Run(repo, conflictA, conflictB).ConflictingPaths,
                        Is.EqualTo(new[] { shared }));
        }

        /// <summary>
        /// The progress is reported after every pair, ending at 1.
        /// </summary>
        [Test]
        public void ProgressIsReportedAfterEveryPair()
        {
            BuildHistory();
            List<float> reports = new();

            TrialMergeMatrix.Compute(repo, new List<string> { conflictA, conflictB, clean },
                                     CancellationToken.None, reports.Add);

            Assert.That(reports, Is.EqualTo(new[] { 1f / 3, 2f / 3, 1f }).Within(1e-6f));
        }

        /// <summary>
        /// Where one branch renames a file and modifies it, and the other modifies
        /// the same line under the former name, the merge conflicts, and libgit2
        /// reports the file under both names, whichever branch renamed it; see
        /// the remarks on <see cref="TrialMerge"/>.
        /// </summary>
        [Test]
        public void RenamedFileInConflictIsListedUnderBothNames()
        {
            const string formerName = "Old.cs";
            const string laterName = "New.cs";
            repository.BuildHistory(makeBase: () => repository.Write(formerName, Lines(20)),
                                    ourBranch: "renamer",
                                    changeOurs: () =>
                                    {
                                        Commands.Move(repo, formerName, laterName);
                                        repository.Write(laterName, WithLine(Lines(20), 5, "renamed"));
                                    },
                                    theirBranch: "editor",
                                    changeTheirs: () => repository.Write(formerName, WithLine(Lines(20), 5, "edited")));

            string[] bothNames = { laterName, formerName };
            Assert.That(TrialMerge.Run(repo, "renamer", "editor").ConflictingPaths, Is.EqualTo(bothNames));
            Assert.That(TrialMerge.Run(repo, "editor", "renamer").ConflictingPaths, Is.EqualTo(bothNames));

            TrialMergeMatrix matrix = TrialMergeMatrix.Compute(repo, new List<string> { "renamer", "editor" },
                                                               CancellationToken.None);
            Assert.That(matrix.Pairs.Single().ConflictingPaths, Is.EqualTo(bothNames));
        }

        /// <summary>
        /// Builds the history described in the remarks on this class.
        /// </summary>
        /// <returns>The name of the local branch of B, which HEAD refers to.</returns>
        private string BuildHistory()
        {
            repository.Write(shared, Lines(20));
            repository.Write(other, Lines(5));
            Commit b = repository.CommitStaged("Base");
            // The name of the first branch depends on the configuration of git.
            string main = repo.Head.FriendlyName;

            Commit a = repository.CommitOnNewBranch("conflict-a", b,
                () => repository.Write(shared, WithLine(Lines(20), 5, "changed by A")));
            Commit d = repository.CommitOnNewBranch("descendant", a,
                () => repository.Write("Added.cs", "added by D\n"));
            Commit x = repository.CommitOnNewBranch("conflict-b", b,
                () => repository.Write(shared, WithLine(Lines(20), 5, "changed by X")));
            Commit c = repository.CommitOnNewBranch("clean", b,
                () => repository.Write(other, WithLine(Lines(5), 3, "changed by C")));
            Commands.Checkout(repo, main);

            Publish(conflictA, a);
            Publish(same, a);
            Publish(descendant, d);
            Publish(conflictB, x);
            Publish(clean, c);
            return main;
        }

        /// <summary>
        /// Makes <paramref name="remoteName"/> a remote-tracking branch pointing at
        /// <paramref name="tip"/>, and deletes the local branch of the same name
        /// without the prefix origin/, if there is one.
        /// </summary>
        /// <param name="remoteName">The name of the branch, starting with origin/.</param>
        /// <param name="tip">The commit it is to point at.</param>
        private void Publish(string remoteName, Commit tip)
        {
            repo.Refs.Add("refs/remotes/" + remoteName, tip.Id);
            string localName = remoteName.Substring("origin/".Length);
            if (repo.Branches[localName] is Branch local && !local.IsRemote)
            {
                repo.Branches.Remove(local);
            }
        }
    }
}
