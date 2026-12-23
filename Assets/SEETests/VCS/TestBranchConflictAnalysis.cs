using LibGit2Sharp;
using NUnit.Framework;
using SEE.Utils;
using SEE.Utils.Paths;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using static SEE.VCS.WorkingTreeRepository;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchConflictAnalysis"/>.
    /// </summary>
    /// <remarks>
    /// Every test works on a <see cref="WorkingTreeRepository"/> of its own,
    /// whose branches of interest exist as remote-tracking branches of origin,
    /// as they do in a clone, and are selected by <c>origin/.*</c>, as a
    /// BranchCity selects them. The instant the age of a commit is measured
    /// from is fixed, and so are the dates of the commits.
    /// </remarks>
    internal class TestBranchConflictAnalysis
    {
        /// <summary>
        /// The instant the age of a commit is measured from.
        /// </summary>
        private static readonly DateTimeOffset now = new(2025, 6, 30, 12, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// An age limit every commit of a test meets unless it is dated explicitly.
        /// </summary>
        private const int allDays = 3650;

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
            repository = new WorkingTreeRepository(nameof(TestBranchConflictAnalysis));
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
        /// Only the branches whose last commit is at most the given number of days
        /// old take part; branches not selected by the filter never do.
        /// </summary>
        [Test]
        public void OnlyActiveBranchesTakePart()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base", now.AddDays(-100));
            Branch("recent-a", baseCommit, "B.cs", now.AddDays(-5));
            Branch("recent-b", baseCommit, "C.cs", now.AddDays(-10));
            Branch("old", baseCommit, "D.cs", now.AddDays(-60));

            BranchConflictReport month = Analyse(30, new TrialMergeCache());
            Assert.That(month.SelectedBranchCount, Is.EqualTo(3));
            Assert.That(month.ActiveBranches, Is.EqualTo(new[] { "origin/recent-a", "origin/recent-b" }));
            Assert.That(month.DefaultBranch, Is.Null);
            Assert.That(month.Pairs.Count, Is.EqualTo(1));

            BranchConflictReport quarter = Analyse(90, new TrialMergeCache());
            Assert.That(quarter.ActiveBranches,
                        Is.EqualTo(new[] { "origin/old", "origin/recent-a", "origin/recent-b" }));
            Assert.That(quarter.Pairs.Count, Is.EqualTo(3));
        }

        /// <summary>
        /// The branch origin/HEAD refers to takes part even though its last commit
        /// is older than the limit; origin/HEAD itself does not.
        /// </summary>
        [Test]
        public void DefaultBranchAlwaysTakesPart()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base", now.AddDays(-100));
            repo.Refs.Add("refs/remotes/origin/master", baseCommit.Id);
            repo.Refs.Add("refs/remotes/origin/HEAD", "refs/remotes/origin/master");
            Branch("recent", baseCommit, "B.cs", now.AddDays(-5));
            Branch("old", baseCommit, "C.cs", now.AddDays(-60));

            BranchConflictReport report = Analyse(30, new TrialMergeCache());

            Assert.That(report.SelectedBranchCount, Is.EqualTo(3), "origin/HEAD must not be counted.");
            Assert.That(report.ActiveBranches, Is.EqualTo(new[] { "origin/master", "origin/recent" }));
            Assert.That(report.DefaultBranch, Is.EqualTo("origin/master"));
        }

        /// <summary>
        /// Branches whose tip is an ancestor of the default branch, or its tip, are left
        /// out and counted in the summary, unless they are asked for. A branch squashed
        /// into the default branch is not detected.
        /// </summary>
        [Test]
        public void MergedBranchesAreLeftOutUnlessAskedFor()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Commit merged = Branch("merged", baseCommit, "B.cs");
            // Its change reaches the default branch, but by another commit.
            Branch("squashed", baseCommit, "C.cs");
            Commit master = Branch("master", merged, () => repository.Write("C.cs", "added on squashed\n"));
            repo.Refs.Add("refs/remotes/origin/HEAD", "refs/remotes/origin/master");
            repo.Refs.Add("refs/remotes/origin/new", master.Id);
            Branch("open", baseCommit, "D.cs");

            BranchConflictReport report = Analyse(allDays, new TrialMergeCache());
            Assert.That(report.ActiveBranches,
                        Is.EquivalentTo(new[] { "origin/master", "origin/open", "origin/squashed" }));
            Assert.That(report.MergedLeftOut, Is.EquivalentTo(new[] { "origin/merged", "origin/new" }));
            Assert.That(report.Pairs.Count, Is.EqualTo(3));
            Assert.That(report.Summary("City"), Does.Contain("3 of 5 branches active"));
            Assert.That(report.Summary("City"), Does.Contain("2 merged branches left out"));

            BranchConflictReport all = Analyse(allDays, new TrialMergeCache(), includeMerged: true);
            Assert.That(all.ActiveBranches.Count, Is.EqualTo(5));
            Assert.That(all.MergedLeftOut, Is.Empty);
        }

        /// <summary>
        /// Only the conflicting files within the directories and the globbing of
        /// the filter are listed; conflicts elsewhere are only flagged.
        /// </summary>
        [Test]
        public void ConflictsAreNarrowedToTheScope()
        {
            const string inScope = "src/A.cs";
            const string notMatched = "src/B.txt";
            const string outsideDirectories = "docs/C.cs";
            repository.Write(inScope, Lines(5));
            repository.Write(notMatched, Lines(5));
            repository.Write(outsideDirectories, Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Branch("x", baseCommit, () =>
            {
                repository.Write(inScope, WithLine(Lines(5), 3, "x"));
                repository.Write(notMatched, WithLine(Lines(5), 3, "x"));
                repository.Write(outsideDirectories, WithLine(Lines(5), 3, "x"));
            });
            Branch("y", baseCommit, () =>
            {
                repository.Write(inScope, WithLine(Lines(5), 3, "y"));
                repository.Write(notMatched, WithLine(Lines(5), 3, "y"));
                repository.Write(outsideDirectories, WithLine(Lines(5), 3, "y"));
            });
            Branch("z", baseCommit, () => repository.Write(outsideDirectories, WithLine(Lines(5), 3, "z")));
            Filter filter = new(globbing: new Globbing() { { "**/*.cs", true } },
                                repositoryPaths: new[] { "src" },
                                branches: new[] { "origin/.*" });

            BranchConflictReport report = Analyse(allDays, new TrialMergeCache(), filter);

            BranchConflictReport.PairOutcome xy = PairOf(report, "origin/x", "origin/y");
            Assert.That(xy.HasConflicts, Is.True);
            Assert.That(xy.ConflictingPaths, Is.EqualTo(new[] { inScope }));
            Assert.That(xy.HasConflictsOutsideScope, Is.True);

            BranchConflictReport.PairOutcome xz = PairOf(report, "origin/x", "origin/z");
            Assert.That(xz.HasConflicts, Is.False);
            Assert.That(xz.ConflictingPaths, Is.Empty);
            Assert.That(xz.HasConflictsOutsideScope, Is.True);
        }

        /// <summary>
        /// A renamed file in conflict is listed once, under its new name.
        /// </summary>
        [Test]
        public void RenamedFileIsListedOnce()
        {
            repository.Write("src/Old.cs", Lines(20));
            Commit baseCommit = repository.CommitStaged("Base");
            Branch("renamer", baseCommit, () =>
            {
                Commands.Move(repo, "src/Old.cs", "src/New.cs");
                repository.Write("src/New.cs", WithLine(Lines(20), 5, "renamed"));
            });
            Branch("editor", baseCommit, () => repository.Write("src/Old.cs", WithLine(Lines(20), 5, "edited")));

            BranchConflictReport report = Analyse(allDays, new TrialMergeCache());

            Assert.That(report.Pairs.Single().ConflictingPaths, Is.EqualTo(new[] { "src/New.cs" }));
        }

        /// <summary>
        /// A second analysis without any change takes every outcome from the cache;
        /// after a new commit on one branch, only the pairs of that branch are
        /// merged anew; a different scope does not reuse any outcome.
        /// </summary>
        [Test]
        public void OnlyPairsOfMovedBranchesAreMergedAnew()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Branch("a", baseCommit, "B.cs");
            Branch("b", baseCommit, "C.cs");
            Commit c = Branch("c", baseCommit, "D.cs");
            TrialMergeCache cache = new();

            BranchConflictReport first = Analyse(allDays, cache);
            Assert.That(first.Pairs.Select(pair => pair.FromCache), Is.All.False);
            Assert.That(cache.Count, Is.EqualTo(3));

            BranchConflictReport second = Analyse(allDays, cache);
            Assert.That(second.Pairs.Select(pair => pair.FromCache), Is.All.True);

            Commit moved = repository.CommitOnNewBranch("local-c2", c, () => repository.Write("E.cs", "e\n"));
            repo.Refs.Add("refs/remotes/origin/c", moved.Id, allowOverwrite: true);
            BranchConflictReport third = Analyse(allDays, cache);
            Assert.That(PairOf(third, "origin/a", "origin/b").FromCache, Is.True);
            Assert.That(PairOf(third, "origin/a", "origin/c").FromCache, Is.False);
            Assert.That(PairOf(third, "origin/b", "origin/c").FromCache, Is.False);
            Assert.That(cache.Count, Is.EqualTo(3), "Outcomes for the former tip of c must be dropped.");

            Filter otherScope = new(globbing: null, repositoryPaths: new[] { "src" }, branches: new[] { "origin/.*" });
            BranchConflictReport fourth = Analyse(allDays, cache, otherScope);
            Assert.That(fourth.Pairs.Select(pair => pair.FromCache), Is.All.False);
        }

        /// <summary>
        /// Cancelling stops the analysis between pairs by an
        /// <see cref="OperationCanceledException"/>; the outcomes worked out until
        /// then stay in the cache and are taken from it next time.
        /// </summary>
        [Test]
        public void CancellationKeepsWhatWasWorkedOut()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Branch("a", baseCommit, "B.cs");
            Branch("b", baseCommit, "C.cs");
            Branch("c", baseCommit, "D.cs");
            TrialMergeCache cache = new();
            using CancellationTokenSource source = new();
            List<float> reports = new();

            Assert.Throws<OperationCanceledException>
                (() => BranchConflictAnalysis.Run(Configuration(), allDays, false, now, cache, source.Token,
                                                  share =>
                                                  {
                                                      reports.Add(share);
                                                      source.Cancel();
                                                  }));

            Assert.That(reports.Count, Is.EqualTo(1));
            Assert.That(cache.Count, Is.EqualTo(1));
            BranchConflictReport again = Analyse(allDays, cache);
            Assert.That(again.Pairs.Select(pair => pair.FromCache), Is.EqualTo(new[] { true, false, false }));
        }

        /// <summary>
        /// The tips are read once, at the start: a branch moved while the analysis
        /// runs, as a fetch would move it, does not change the outcome.
        /// </summary>
        [Test]
        public void BranchesMovedMeanwhileAreIgnored()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Commit a = Branch("a", baseCommit, () => repository.Write("A.cs", WithLine(Lines(5), 3, "a")));
            Branch("b", baseCommit, "B.cs");
            Commit c = Branch("c", baseCommit, "C.cs");
            // Would conflict with a, were it merged.
            Commit conflicting = repository.CommitOnNewBranch("local-c2", c,
                () => repository.Write("A.cs", WithLine(Lines(5), 3, "c")));
            bool moved = false;

            BranchConflictReport report = BranchConflictAnalysis.Run
                (Configuration(), allDays, false, now, new TrialMergeCache(), CancellationToken.None,
                 _ =>
                 {
                     if (!moved)
                     {
                         repo.Refs.Add("refs/remotes/origin/c", conflicting.Id, allowOverwrite: true);
                         moved = true;
                     }
                 });

            Assert.That(moved, Is.True);
            BranchConflictReport.PairOutcome ac = PairOf(report, "origin/a", "origin/c");
            Assert.That(ac.FirstSha, Is.EqualTo(a.Sha));
            Assert.That(ac.SecondSha, Is.EqualTo(c.Sha));
            Assert.That(ac.HasConflicts, Is.False);
        }

        /// <summary>
        /// The summary names the counts.
        /// </summary>
        /// <remarks>
        /// origin/same points at the same commit as origin/a, so the pair of b and
        /// same is the same pair of commits as that of a and b, and its outcome is
        /// taken from the cache even in the first analysis.
        /// </remarks>
        [Test]
        public void SummaryStatesTheCounts()
        {
            repository.Write("A.cs", Lines(5));
            Commit baseCommit = repository.CommitStaged("Base");
            Commit a = Branch("a", baseCommit, () => repository.Write("A.cs", WithLine(Lines(5), 3, "a")));
            Branch("b", baseCommit, () => repository.Write("A.cs", WithLine(Lines(5), 3, "b")));
            repo.Refs.Add("refs/remotes/origin/same", a.Id);

            string summary = Analyse(allDays, new TrialMergeCache()).Summary("City");

            Assert.That(summary, Does.Contain("3 of 3 branches active"));
            Assert.That(summary, Does.Contain("0 merged branches left out"));
            Assert.That(summary, Does.Contain("3 pairs, 1 skipped (1 same commit, 0 ancestor)"));
            Assert.That(summary, Does.Contain("2 in conflict within the city"));
            Assert.That(summary, Does.Contain("0 in conflict outside it"));
            Assert.That(summary, Does.Contain("1 from the cache"));
        }

        /// <summary>
        /// The configuration of the repository: every branch of origin, every file.
        /// </summary>
        /// <param name="filter">The filter; null for <c>origin/.*</c> and every file.</param>
        /// <returns>The configuration.</returns>
        private GitRepository Configuration(Filter filter = null)
        {
            return new GitRepository(new DataPath(repository.Location),
                                     filter ?? new Filter(globbing: null, branches: new[] { "origin/.*" }));
        }

        /// <summary>
        /// Runs the analysis with no cancellation and no progress reported.
        /// </summary>
        /// <param name="activeDays">The age limit for a branch to be active, in days.</param>
        /// <param name="cache">The cache.</param>
        /// <param name="filter">The filter; null as for <see cref="Configuration"/>.</param>
        /// <param name="includeMerged">Whether merged branches take part.</param>
        /// <returns>The report.</returns>
        private BranchConflictReport Analyse(int activeDays, TrialMergeCache cache, Filter filter = null,
                                             bool includeMerged = false)
        {
            return BranchConflictAnalysis.Run(Configuration(filter), activeDays, includeMerged, now, cache,
                                              CancellationToken.None);
        }

        /// <summary>
        /// Commits what <paramref name="change"/> stages on top of <paramref name="start"/>
        /// and makes origin/<paramref name="name"/> point at the commit.
        /// </summary>
        /// <param name="name">The name of the branch without the prefix origin/.</param>
        /// <param name="start">The commit the branch starts from.</param>
        /// <param name="change">Stages the changes.</param>
        /// <param name="when">When the commit is made; null for the fixed instant.</param>
        /// <returns>The commit.</returns>
        private Commit Branch(string name, Commit start, Action change, DateTimeOffset? when = null)
        {
            Commit commit = repository.CommitOnNewBranch("local-" + name, start, change, when);
            repo.Refs.Add("refs/remotes/origin/" + name, commit.Id);
            return commit;
        }

        /// <summary>
        /// As <see cref="Branch(string, Commit, Action, DateTimeOffset?)"/>, the change
        /// adding the file <paramref name="addedFile"/>.
        /// </summary>
        /// <param name="name">The name of the branch without the prefix origin/.</param>
        /// <param name="start">The commit the branch starts from.</param>
        /// <param name="addedFile">The file the commit adds.</param>
        /// <param name="when">When the commit is made; null for the fixed instant.</param>
        /// <returns>The commit.</returns>
        private Commit Branch(string name, Commit start, string addedFile, DateTimeOffset? when = null)
        {
            return Branch(name, start, () => repository.Write(addedFile, "added on " + name + "\n"), when);
        }

        /// <summary>
        /// The outcome for the pair of <paramref name="first"/> and <paramref name="second"/>
        /// in <paramref name="report"/>, in that order.
        /// </summary>
        /// <param name="report">The report.</param>
        /// <param name="first">The branch listed first.</param>
        /// <param name="second">The branch listed second.</param>
        /// <returns>The outcome.</returns>
        private static BranchConflictReport.PairOutcome PairOf(BranchConflictReport report, string first, string second)
        {
            return report.Pairs.Single(pair => pair.First == first && pair.Second == second);
        }
    }
}
