using LibGit2Sharp;
using NUnit.Framework;
using SEE.Utils;
using SEE.Utils.Paths;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using static SEE.VCS.WorkingTreeRepository;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchSummaryAnalysis"/>.
    /// </summary>
    /// <remarks>
    /// Every test works on a <see cref="WorkingTreeRepository"/> of its own, whose
    /// branches exist as remote-tracking branches of origin, as they do in a clone,
    /// origin/HEAD referring to origin/master, the default branch.
    /// </remarks>
    internal class TestBranchSummaryAnalysis
    {
        /// <summary>
        /// The default branch.
        /// </summary>
        private const string master = "origin/master";

        /// <summary>
        /// An author of commits other than the developer of <see cref="WorkingTreeRepository"/>.
        /// </summary>
        private static readonly Signature alice = new("Alice", "alice@example.com", DateTimeOffset.UnixEpoch);

        /// <summary>
        /// Another author, who used an older address once.
        /// </summary>
        private static readonly Signature bob = new("Bob Builder", "bob@example.com", DateTimeOffset.UnixEpoch);

        /// <summary>
        /// Bob under his older name and address.
        /// </summary>
        private static readonly Signature oldBob = new("Robert", "bob@old.example.com", DateTimeOffset.UnixEpoch);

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
            repository = new WorkingTreeRepository(nameof(TestBranchSummaryAnalysis));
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
        /// The files of a branch are those changed from its merge base with the
        /// default branch to its tip: neither what the default branch has changed
        /// since, though later, nor anything before the merge base.
        /// </summary>
        [Test]
        public void FilesAreThoseChangedSinceTheMergeBase()
        {
            repository.Write("A.cs", Lines(5));
            repository.Write("B.cs", Lines(5));
            Commit oldBase = repository.CommitStaged("Old base", new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
            repository.Write("D.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base", new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero));
            Remote("feature", repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("A.cs", WithLine(Lines(5), 2, "feature")),
                new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero)));
            // Later than the change of the branch.
            Default(repository.CommitOnNewBranch("local-master", mergeBase, () =>
            {
                repository.Write("B.cs", WithLine(Lines(5), 2, "master"));
                repository.Write("C.cs", Lines(3));
            }, new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero)));

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache());

            Assert.That(summary.Paths, Is.EqualTo(new[] { "A.cs" }));
            Assert.That(summary.FileCount, Is.EqualTo(1));
            Assert.That(summary.MergeBaseSha, Is.EqualTo(mergeBase.Sha));
            Assert.That(summary.MergeBaseSha, Is.Not.EqualTo(oldBase.Sha));
            Assert.That(summary.IsDefault, Is.False);
            Assert.That(summary.IsMerged, Is.False);
        }

        /// <summary>
        /// Only the files within the directories and the globbing of the filter
        /// count, and only their lines.
        /// </summary>
        [Test]
        public void OnlyFilesWithinTheScopeCount()
        {
            repository.Write("src/A.cs", Lines(5));
            repository.Write("src/B.txt", Lines(5));
            repository.Write("docs/C.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            Remote("feature", repository.CommitOnNewBranch("local-feature", mergeBase, () =>
            {
                repository.Write("src/A.cs", WithLine(Lines(5), 2, "feature"));
                repository.Write("src/B.txt", WithLine(Lines(5), 2, "feature"));
                repository.Write("docs/C.cs", WithLine(Lines(5), 2, "feature"));
            }));
            Filter filter = new(globbing: new Globbing() { { "**/*.cs", true } },
                                repositoryPaths: new[] { "src" },
                                branches: new[] { "origin/.*" });

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache(), filter);

            Assert.That(summary.Paths, Is.EqualTo(new[] { "src/A.cs" }));
            Assert.That(summary.FileCount, Is.EqualTo(1));
            Assert.That(summary.LinesAdded, Is.EqualTo(1));
            Assert.That(summary.LinesDeleted, Is.EqualTo(1));
        }

        /// <summary>
        /// The commits the branch has that the default branch lacks, and the other
        /// way round.
        /// </summary>
        [Test]
        public void AheadAndBehindAreCounted()
        {
            repository.Write("A.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            repository.CommitOnNewBranch("local-feature", mergeBase, () => repository.Write("B.cs", "1\n"));
            repository.Write("B.cs", "2\n");
            Remote("feature", repository.CommitStaged("Second on feature"));
            repository.CommitOnNewBranch("local-master", mergeBase, () => repository.Write("C.cs", "1\n"));
            repository.Write("C.cs", "2\n");
            repository.CommitStaged("Second on master");
            repository.Write("C.cs", "3\n");
            Default(repository.CommitStaged("Third on master"));

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache());

            Assert.That(summary.AheadBy, Is.EqualTo(2));
            Assert.That(summary.BehindBy, Is.EqualTo(3));
        }

        /// <summary>
        /// The lines added and removed from the merge base to the tip, a changed line
        /// counting as one removed and one added.
        /// </summary>
        [Test]
        public void LinesAddedAndRemovedAreCounted()
        {
            repository.Write("A.cs", Lines(10));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            Remote("feature", repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("A.cs", WithLine(Lines(10), 3, "changed") + "extra 1\nextra 2\n")));

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache());

            Assert.That(summary.LinesAdded, Is.EqualTo(3));
            Assert.That(summary.LinesDeleted, Is.EqualTo(1));
            Assert.That(summary.LinesByFile["A.cs"], Is.EqualTo((3, 1)));
        }

        /// <summary>
        /// A deleted file has only removed lines. Both names of a renamed file have the lines
        /// changed in it, which count once in the sum.
        /// </summary>
        [Test]
        public void LinesOfDeletedAndRenamedFilesAreCounted()
        {
            repository.Write("Deleted.cs", Lines(7));
            repository.Write("Old.cs", Lines(20));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            Remote("feature", repository.CommitOnNewBranch("local-feature", mergeBase, () =>
            {
                Commands.Remove(repository.Repo, "Deleted.cs");
                Commands.Remove(repository.Repo, "Old.cs");
                repository.Write("New.cs", WithLine(Lines(20), 3, "changed"));
                // Unlike the deleted file, which would be taken for renamed otherwise.
                repository.Write("Added.cs", "a\nb\nc\nd\n");
            }));

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache());

            Assert.That(summary.FileCount, Is.EqualTo(3));
            Assert.That(summary.LinesByFile, Is.EquivalentTo(new Dictionary<string, (int, int)>
            {
                ["Added.cs"] = (4, 0),
                ["Deleted.cs"] = (0, 7),
                ["New.cs"] = (1, 1),
                ["Old.cs"] = (1, 1)
            }));
            Assert.That(summary.LinesAdded, Is.EqualTo(5));
            Assert.That(summary.LinesDeleted, Is.EqualTo(8));
        }

        /// <summary>
        /// The distinct authors of all commits of the branch, after the .mailmap,
        /// those whose commits touch no file within the scope included.
        /// </summary>
        [Test]
        public void DistinctAuthorsOfAllCommitsAreCounted()
        {
            repository.Write("src/A.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("src/A.cs", WithLine(Lines(5), 2, "alice")), author: alice);
            repository.Write("src/A.cs", WithLine(Lines(5), 3, "alice"));
            repository.CommitStaged("Again by Alice", author: alice);
            repository.Write("docs/Readme.md", "outside the scope\n");
            repository.CommitStaged("By Bob, outside the scope", author: bob);
            repository.Write("docs/Readme.md", "outside the scope, again\n");
            Remote("feature", repository.CommitStaged("By Bob under his old name", author: oldBob));
            File.WriteAllText(Path.Combine(repository.Location, ".mailmap"),
                              "Bob Builder <bob@example.com> <bob@old.example.com>\n");
            Filter filter = new(globbing: null, repositoryPaths: new[] { "src" }, branches: new[] { "origin/.*" });

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache(), filter);

            Assert.That(summary.Authors, Is.EqualTo(new[] { "Alice<alice@example.com>", "Bob Builder<bob@example.com>" }));
            Assert.That(summary.Summary("City"),
                        Does.Contain("2 distinct authors over all commits of the branch, within the city or not"));
        }

        /// <summary>
        /// No file of the default branch itself is a file of the branch.
        /// </summary>
        [Test]
        public void DefaultBranchHasNoFiles()
        {
            repository.Write("A.cs", Lines(5));
            Commit first = repository.CommitStaged("First");
            repository.Write("A.cs", WithLine(Lines(5), 2, "master"));
            Default(repository.CommitStaged("Second"));
            Remote("other", first);

            BranchSummary summary = Summarize(master, new BranchSummaryCache());

            Assert.That(summary.IsDefault, Is.True);
            Assert.That(summary.IsMerged, Is.False);
            Assert.That(summary.Paths, Is.Empty);
            Assert.That(summary.FileCount, Is.Zero);
            Assert.That(summary.Summary("City"), Does.Contain("origin/master is the default branch"));
        }

        /// <summary>
        /// A branch whose tip the default branch already contains brings nothing,
        /// and says so.
        /// </summary>
        [Test]
        public void MergedBranchBringsNoChanges()
        {
            repository.Write("A.cs", Lines(5));
            Commit first = repository.CommitStaged("First");
            repository.Write("A.cs", WithLine(Lines(5), 2, "master"));
            Default(repository.CommitStaged("Second"));
            Remote("merged", first);

            BranchSummary summary = Summarize("origin/merged", new BranchSummaryCache());

            Assert.That(summary.IsMerged, Is.True);
            Assert.That(summary.AheadBy, Is.Zero);
            Assert.That(summary.BehindBy, Is.EqualTo(1));
            Assert.That(summary.Paths, Is.Empty);
            Assert.That(summary.Summary("City"),
                        Does.Contain("origin/merged is already merged into origin/master: brings no changes"));
            Assert.That(summary.Details(), Does.Contain("brings no changes"));
        }

        /// <summary>
        /// The changes are taken from the cache as long as the tip, the merge base
        /// and the scope are the same, even if the default branch has moved on,
        /// whereas how far the branch is behind is worked out anew.
        /// </summary>
        [Test]
        public void ChangesAreCachedByTipMergeBaseAndScope()
        {
            repository.Write("A.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            Commit feature = repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("A.cs", WithLine(Lines(5), 2, "feature")));
            Remote("feature", feature);
            BranchSummaryCache cache = new();

            BranchSummary first = Summarize("origin/feature", cache);
            BranchSummary second = Summarize("origin/feature", cache);
            Assert.That(first.FromCache, Is.False);
            Assert.That(second.FromCache, Is.True);
            Assert.That(second.Paths, Is.EqualTo(first.Paths));
            Assert.That(cache.Count, Is.EqualTo(1));

            // The default branch moves on; the merge base stays.
            Default(repository.CommitOnNewBranch("local-master", mergeBase, () => repository.Write("B.cs", "1\n")));
            BranchSummary afterMaster = Summarize("origin/feature", cache);
            Assert.That(afterMaster.FromCache, Is.True);
            Assert.That(afterMaster.BehindBy, Is.EqualTo(1));

            // The branch moves on.
            repository.Repo.Refs.Add("refs/remotes/origin/feature",
                                     repository.CommitOnNewBranch("local-feature-2", feature,
                                         () => repository.Write("E.cs", "1\n")).Id,
                                     allowOverwrite: true);
            BranchSummary afterFeature = Summarize("origin/feature", cache);
            Assert.That(afterFeature.FromCache, Is.False);
            Assert.That(afterFeature.Paths, Is.EqualTo(new[] { "A.cs", "E.cs" }));
            Assert.That(cache.Count, Is.EqualTo(2));

            // Another scope.
            Filter filter = new(globbing: new Globbing() { { "**/*.cs", true } }, branches: new[] { "origin/.*" });
            Assert.That(Summarize("origin/feature", cache, filter).FromCache, Is.False);
            Assert.That(cache.Count, Is.EqualTo(3));
        }

        /// <summary>
        /// The authors of every file of the branch are those of the commits with a
        /// single parent that change it; the author of a merge commit counts among
        /// the authors of the branch, but of no file.
        /// </summary>
        [Test]
        public void AuthorsOfEveryFileLeaveOutMergeCommits()
        {
            repository.Write("src/A.cs", Lines(5));
            repository.Write("src/B.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("src/A.cs", WithLine(Lines(5), 2, "alice")), author: alice);
            repository.Write("src/A.cs", WithLine(WithLine(Lines(5), 2, "alice"), 4, "bob"));
            repository.Write("src/B.cs", WithLine(Lines(5), 2, "bob"));
            Commit byBob = repository.CommitStaged("By Bob", author: bob);
            Commit side = repository.CommitOnNewBranch("local-side", mergeBase,
                () => repository.Write("docs/Readme.md", "side\n"), author: oldBob);
            Signature merger = new("Merger", "merger@example.com", DateTimeOffset.UnixEpoch);
            // A merge keeping the tree of the branch, so that only its own commits
            // change files of the branch.
            Commit merge = repo.ObjectDatabase.CreateCommit(merger, merger, "Merge side", byBob.Tree,
                                                            new[] { byBob, side }, prettifyMessage: false);
            Remote("feature", merge);

            BranchSummary summary = Summarize("origin/feature", new BranchSummaryCache());

            Assert.That(summary.Paths, Is.EqualTo(new[] { "src/A.cs", "src/B.cs" }));
            Assert.That(summary.Authors, Does.Contain("Merger<merger@example.com>"));
            Assert.That(summary.AuthorsByFile.Keys, Is.EquivalentTo(new[] { "src/A.cs", "src/B.cs" }));
            Assert.That(summary.AuthorsByFile["src/A.cs"],
                        Is.EqualTo(new[] { "Alice<alice@example.com>", "Bob Builder<bob@example.com>" }));
            Assert.That(summary.AuthorsByFile["src/B.cs"], Is.EqualTo(new[] { "Bob Builder<bob@example.com>" }));
        }

        /// <summary>
        /// A cancelled token stops the analysis before anything is worked out or kept.
        /// </summary>
        [Test]
        public void CancelledTokenStopsTheAnalysis()
        {
            repository.Write("A.cs", Lines(5));
            Commit mergeBase = repository.CommitStaged("Base");
            Default(mergeBase);
            Remote("feature", repository.CommitOnNewBranch("local-feature", mergeBase,
                () => repository.Write("A.cs", WithLine(Lines(5), 2, "feature"))));
            BranchSummaryCache cache = new();
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            Assert.Throws<OperationCanceledException>(() => Summarize("origin/feature", cache, token: cancellation.Token));
            Assert.That(cache.Count, Is.Zero);
        }

        /// <summary>
        /// Makes origin/<paramref name="name"/> point at <paramref name="commit"/>.
        /// </summary>
        /// <param name="name">The name of the branch without the prefix origin/.</param>
        /// <param name="commit">The commit.</param>
        private void Remote(string name, Commit commit)
        {
            repo.Refs.Add("refs/remotes/origin/" + name, commit.Id, allowOverwrite: true);
        }

        /// <summary>
        /// Makes origin/master, the default branch origin/HEAD refers to, point at
        /// <paramref name="commit"/>.
        /// </summary>
        /// <param name="commit">The commit.</param>
        private void Default(Commit commit)
        {
            Remote("master", commit);
            if (repo.Refs["refs/remotes/origin/HEAD"] == null)
            {
                repo.Refs.Add("refs/remotes/origin/HEAD", "refs/remotes/origin/master");
            }
        }

        /// <summary>
        /// The summary of <paramref name="branch"/> against origin/master, with the
        /// tips the remote-tracking branches point at now.
        /// </summary>
        /// <param name="branch">The branch, with its prefix origin/.</param>
        /// <param name="cache">The cache.</param>
        /// <param name="filter">The filter; null for every file.</param>
        /// <param name="token">Cancels the analysis.</param>
        /// <returns>The summary.</returns>
        private BranchSummary Summarize(string branch, BranchSummaryCache cache, Filter filter = null,
                                        CancellationToken token = default)
        {
            GitRepository configuration = new(new DataPath(repository.Location),
                                              filter ?? new Filter(globbing: null, branches: new[] { "origin/.*" }));
            return BranchSummaryAnalysis.Run(configuration, branch, TipOf(branch), master, TipOf(master), cache, token);
        }

        /// <summary>
        /// The SHA the remote-tracking branch <paramref name="branch"/> points at.
        /// </summary>
        /// <param name="branch">The branch, with its prefix origin/.</param>
        /// <returns>The SHA.</returns>
        private string TipOf(string branch)
        {
            return repo.Refs["refs/remotes/" + branch].ResolveToDirectReference().TargetIdentifier;
        }
    }
}
