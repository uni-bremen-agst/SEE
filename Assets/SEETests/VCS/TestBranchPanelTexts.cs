using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchPanelTexts"/>.
    /// </summary>
    internal class TestBranchPanelTexts
    {
        /// <summary>
        /// A report with the given branches, the first being the default one, without pairs.
        /// </summary>
        /// <param name="mergedLeftOut">The merged branches left out.</param>
        /// <param name="branches">The active branches.</param>
        /// <returns>The report.</returns>
        private static BranchConflictReport Report(string[] mergedLeftOut, params string[] branches)
        {
            return new BranchConflictReport(9, branches, branches[0], 30,
                                            Array.Empty<BranchConflictReport.PairOutcome>(), TimeSpan.Zero,
                                            mergedLeftOut: mergedLeftOut);
        }

        /// <summary>
        /// A summary of origin/x with the given authors.
        /// </summary>
        /// <param name="aheadBy">The number of commits ahead.</param>
        /// <param name="authors">The authors.</param>
        /// <returns>The summary.</returns>
        private static BranchSummary Summary(int aheadBy, params string[] authors)
        {
            return new BranchSummary("origin/x", "1111", "origin/master", "2222", isDefault: false, aheadBy, behindBy: 4,
                                     paths: null, fileCount: 1, linesAdded: 12, linesDeleted: 3, authors,
                                     authorsByFile: null, fromCache: false, TimeSpan.Zero);
        }

        /// <summary>
        /// Every state has its text; the most important one is told.
        /// </summary>
        [Test]
        public void EveryStateHasItsText()
        {
            BranchConflictReport report = Report(null, "origin/master", "origin/x");

            Assert.That(BranchPanelTexts.Status(true, true, false, true, 0, report), Is.EqualTo(BranchPanelTexts.TurnedOff));
            Assert.That(BranchPanelTexts.Status(true, true, true, true, 0.456f, null),
                        Is.EqualTo("Trial merges running... 45 %"));
            Assert.That(BranchPanelTexts.Status(false, false, true, false, 0, null), Is.EqualTo(BranchPanelTexts.NotLoaded));
            Assert.That(BranchPanelTexts.Status(true, false, true, false, 0, null), Is.EqualTo(BranchPanelTexts.NoReport));
            Assert.That(BranchPanelTexts.Status(true, true, true, false, 0, Report(null, "origin/master")),
                        Is.EqualTo("No active branch in the last 30 days."));
            Assert.That(BranchPanelTexts.Status(true, false, true, false, 0, report), Is.EqualTo(BranchPanelTexts.NotDrawn));
            Assert.That(BranchPanelTexts.Status(true, true, true, false, 0, report), Is.Null);
        }

        /// <summary>
        /// A row tells whether its authors are known, still being counted or unknown.
        /// </summary>
        [Test]
        public void RowTellsConflictsAndAuthors()
        {
            BranchList.Row row = BranchList.Rows(Report(null, "origin/master", "origin/x")).Single();
            Dictionary<string, int?> counts = new();

            Assert.That(BranchPanelTexts.Row(row, counts), Is.EqualTo("0 conflicts, ... authors - origin/x"));
            counts["origin/x"] = 1;
            Assert.That(BranchPanelTexts.Row(row, counts), Is.EqualTo("0 conflicts, 1 author - origin/x"));
            counts["origin/x"] = null;
            Assert.That(BranchPanelTexts.Row(row, counts), Is.EqualTo("0 conflicts, ? authors - origin/x"));
        }

        /// <summary>
        /// In the focus view, the name of the branch is on a line of its own without the remote
        /// repository, and every author has a line without the address.
        /// </summary>
        [Test]
        public void FocusViewShowsNamesInFull()
        {
            BranchList.Row row = BranchList.Rows(Report(null, "origin/master", "origin/feature/origin/x")).Single();

            Assert.That(BranchPanelTexts.FocusRow(row, new Dictionary<string, int?>() { [row.Branch] = 2 }),
                        Is.EqualTo("feature/origin/x\n0 conflicts, 2 authors"));
            Assert.That(BranchPanelTexts.ShortBranch("local"), Is.EqualTo("local"));
            Assert.That(BranchPanelTexts.Author("Anna <anna@example.org>", 1), Is.EqualTo("Anna: 1 file"));
            Assert.That(BranchPanelTexts.SummaryLines(Summary(1, "Anna <anna@example.org>"), withAuthors: false).Count(), Is.EqualTo(2));
        }

        /// <summary>
        /// The summary names the authors without their addresses, and states the same
        /// number of authors as the text of the inspector and the console do.
        /// </summary>
        [Test]
        public void SummaryAgreesWithInspectorAndConsole()
        {
            BranchSummary summary = Summary(1, "Alice<alice@example.com>", "Bob<bob@example.com>");

            Assert.That(BranchPanelTexts.SummaryLines(summary),
                        Is.EqualTo(new[] { "1 file in the city, +12 -3 lines", "1 commit ahead, 4 behind origin/master",
                                           "2 authors: Alice, Bob" }));
            Assert.That(summary.Details(), Does.Contain("2 distinct authors"));
            Assert.That(summary.Summary("City"), Does.Contain("2 distinct authors"));
        }

        /// <summary>
        /// A merged branch is said to bring no changes.
        /// </summary>
        [Test]
        public void SummaryOfMergedBranch()
        {
            Assert.That(BranchPanelTexts.SummaryLines(Summary(0)),
                        Is.EqualTo(new[] { "Already merged into origin/master: brings no changes.",
                                           "0 commits ahead, 4 behind origin/master" }));
        }

        /// <summary>
        /// A conflicting file is shown by its name, with the branch on the other side or
        /// the number of branches there, and told if it has no building.
        /// </summary>
        [Test]
        public void ConflictingFiles()
        {
            Assert.That(BranchPanelTexts.ConflictHeading(0), Is.EqualTo(BranchPanelTexts.NoConflicts));
            Assert.That(BranchPanelTexts.ConflictHeading(2), Is.EqualTo("Conflicting files (2)"));
            Assert.That(BranchPanelTexts.ConflictingFile("src/A.cs", new[] { "origin/x", "origin/y" }, true),
                        Is.EqualTo("A.cs with 2 branches"));
            Assert.That(BranchPanelTexts.ConflictingFile("B.cs", new[] { "origin/x" }, false),
                        Is.EqualTo("B.cs (no building) with origin/x"));
        }

        /// <summary>
        /// The merged branches left out are counted, and given as the reason why a
        /// chosen one is chosen no longer.
        /// </summary>
        [Test]
        public void MergedBranchesAreExplained()
        {
            BranchConflictReport report = Report(new[] { "origin/done" }, "origin/master");

            Assert.That(BranchPanelTexts.ShowMerged(report), Is.EqualTo("Show merged branches (1 merged hidden)"));
            Assert.That(BranchPanelTexts.ShowMerged(null), Is.EqualTo("Show merged branches"));
            Assert.That(BranchPanelTexts.Deselected("origin/done", report), Does.Contain("is merged into origin/master"));
            Assert.That(BranchPanelTexts.Deselected("origin/gone", report), Does.Contain("no commit in the last 30 days"));
        }

        /// <summary>
        /// The button for the focus view tells why it cannot be clicked.
        /// </summary>
        [Test]
        public void FocusButtonNamesTheObstacle()
        {
            Assert.That(BranchPanelTexts.FocusButton(false, null), Is.EqualTo("Focus view"));
            Assert.That(BranchPanelTexts.FocusButton(false, BranchPanelTexts.FocusNeedsBranch),
                        Is.EqualTo("Focus view - choose a branch first"));
            Assert.That(BranchPanelTexts.FocusButton(true, null), Is.EqualTo("Back to the room"));
        }
    }
}
