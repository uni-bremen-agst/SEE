using NUnit.Framework;
using System;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchList"/>.
    /// </summary>
    internal class TestBranchList
    {
        /// <summary>
        /// A pair that was merged, with the given conflicting paths within the scope.
        /// </summary>
        /// <param name="first">The first branch.</param>
        /// <param name="second">The second branch.</param>
        /// <param name="paths">The conflicting paths within the scope.</param>
        /// <returns>The outcome of the pair.</returns>
        private static BranchConflictReport.PairOutcome Pair(string first, string second, params string[] paths)
        {
            return new BranchConflictReport.PairOutcome(first, "1111", second, "2222",
                                                        TrialMergeMatrix.SkipReason.None, paths,
                                                        hasConflictsOutsideScope: false, fromCache: false);
        }

        /// <summary>
        /// A report on master, the default branch, and four more branches: b conflicts
        /// in A.cs with master and c and in B.cs with c; d and E conflict with none.
        /// </summary>
        /// <returns>The report.</returns>
        private static BranchConflictReport Report()
        {
            return new BranchConflictReport(5, new[] { "origin/master", "origin/E", "origin/d", "origin/c", "origin/b" },
                                            "origin/master", 30,
                                            new[] { Pair("origin/master", "origin/b", "A.cs"),
                                                    Pair("origin/c", "origin/b", "A.cs", "B.cs"),
                                                    Pair("origin/master", "origin/c"),
                                                    Pair("origin/d", "origin/E") },
                                            TimeSpan.Zero);
        }

        /// <summary>
        /// The default branch is no row, but a conflict with it counts; a file in
        /// conflict with several branches counts once.
        /// </summary>
        [Test]
        public void DistinctFilesAreCounted()
        {
            BranchConflictReport onlyMaster = new(2, new[] { "origin/master", "origin/b" }, "origin/master", 30,
                                                  new[] { Pair("origin/master", "origin/b", "A.cs") }, TimeSpan.Zero);
            BranchList.Row row = BranchList.Rows(onlyMaster).Single();
            Assert.That(row.Branch, Is.EqualTo("origin/b"));
            Assert.That(row.ConflictCount, Is.EqualTo(1));

            Assert.That(BranchList.Rows(Report()).Single(r => r.Branch == "origin/b").ConflictCount, Is.EqualTo(2));
        }

        /// <summary>
        /// The most conflicts come first; branches with as many are sorted by name,
        /// whatever the case of its letters.
        /// </summary>
        [Test]
        public void RowsAreSortedByConflictsThenByName()
        {
            Assert.That(BranchList.Rows(Report()).Select(row => row.Branch),
                        Is.EqualTo(new[] { "origin/b", "origin/c", "origin/d", "origin/E" }));
        }

        /// <summary>
        /// Every word searched for must occur, in any case and order; the order of the
        /// rows stays. A blank search finds everything.
        /// </summary>
        [Test]
        public void SearchIgnoresCaseAndOrderOfWords()
        {
            BranchConflictReport report = new(3, new[] { "origin/fix/Undo-Node", "origin/fix/network", "origin/undo" },
                                              null, 30, Array.Empty<BranchConflictReport.PairOutcome>(), TimeSpan.Zero);

            Assert.That(Found("undo"), Is.EqualTo(new[] { "origin/fix/Undo-Node", "origin/undo" }));
            Assert.That(Found("UNDO  fix"), Is.EqualTo(new[] { "origin/fix/Undo-Node" }));
            Assert.That(Found("nowhere"), Is.Empty);
            Assert.That(Found(" ").Length, Is.EqualTo(3));
            Assert.That(Found(null).Length, Is.EqualTo(3));

            string[] Found(string search)
                => BranchList.Search(BranchList.Rows(report), search).Select(row => row.Branch).ToArray();
        }

        /// <summary>
        /// Without a report, there are no rows.
        /// </summary>
        [Test]
        public void NoReportYieldsNoRows()
        {
            Assert.That(BranchList.Rows(null), Is.Empty);
        }
    }
}
