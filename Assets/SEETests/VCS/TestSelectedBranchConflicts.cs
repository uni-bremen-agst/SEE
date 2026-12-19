using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="SelectedBranchConflicts"/>.
    /// </summary>
    /// <remarks>
    /// The reports are put together by hand, as <see cref="BranchConflictAnalysis"/>
    /// would hand them out: the conflicting paths of a pair lie within the scope
    /// of the city already.
    /// </remarks>
    internal class TestSelectedBranchConflicts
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
        /// A report of the given pairs, whose branches are all active.
        /// </summary>
        /// <param name="pairs">The pairs.</param>
        /// <returns>The report.</returns>
        private static BranchConflictReport Report(params BranchConflictReport.PairOutcome[] pairs)
        {
            List<string> branches = pairs.SelectMany(pair => new[] { pair.First, pair.Second })
                                         .Distinct().OrderBy(branch => branch, StringComparer.Ordinal).ToList();
            return new BranchConflictReport(branches.Count, branches, null, 30, pairs, TimeSpan.Zero);
        }

        /// <summary>
        /// A branch that conflicts with no other marks nothing, even though other
        /// pairs conflict.
        /// </summary>
        [Test]
        public void BranchWithoutConflictsMarksNothing()
        {
            BranchConflictReport report = Report(Pair("origin/a", "origin/b", "src/A.cs"),
                                                 Pair("origin/a", "origin/c"),
                                                 Pair("origin/b", "origin/c"));

            Assert.IsEmpty(SelectedBranchConflicts.ByFile(report, "origin/c"));
        }

        /// <summary>
        /// A file the branch conflicts in with several branches lists all of them,
        /// sorted, whichever side of a pair the branch is on; pairs without the
        /// branch do not count.
        /// </summary>
        [Test]
        public void ConflictsWithSeveralBranchesOnOneFile()
        {
            BranchConflictReport report = Report(Pair("origin/x", "origin/b", "src/A.cs"),
                                                 Pair("origin/a", "origin/x", "src/B.cs", "src/A.cs"),
                                                 Pair("origin/x", "origin/c", "src/B.cs"),
                                                 Pair("origin/a", "origin/b", "src/C.cs"));

            IReadOnlyDictionary<string, IReadOnlyList<string>> byFile
                = SelectedBranchConflicts.ByFile(report, "origin/x");

            CollectionAssert.AreEqual(new[] { "src/A.cs", "src/B.cs" }, byFile.Keys.ToList());
            CollectionAssert.AreEqual(new[] { "origin/a", "origin/b" }, byFile["src/A.cs"]);
            CollectionAssert.AreEqual(new[] { "origin/a", "origin/c" }, byFile["src/B.cs"]);
        }

        /// <summary>
        /// Pairs in conflict outside the scope only, and skipped pairs, mark nothing.
        /// </summary>
        [Test]
        public void ConflictsOutsideTheScopeAreIgnored()
        {
            BranchConflictReport.PairOutcome outside
                = new("origin/x", "1111", "origin/a", "2222", TrialMergeMatrix.SkipReason.None,
                      Array.Empty<string>(), hasConflictsOutsideScope: true, fromCache: false);
            BranchConflictReport.PairOutcome skipped
                = new("origin/x", "1111", "origin/b", "1111", TrialMergeMatrix.SkipReason.SameCommit,
                      Array.Empty<string>(), hasConflictsOutsideScope: false, fromCache: false);
            BranchConflictReport report = Report(outside, skipped);

            Assert.IsEmpty(SelectedBranchConflicts.ByFile(report, "origin/x"));
        }

        /// <summary>
        /// No branch selected, in any of its forms, or no report, marks nothing.
        /// </summary>
        [Test]
        public void NoBranchMarksNothing()
        {
            BranchConflictReport report = Report(Pair("origin/a", "origin/b", "src/A.cs"));

            Assert.IsEmpty(SelectedBranchConflicts.ByFile(report, SelectedBranchConflicts.NoBranch));
            Assert.IsEmpty(SelectedBranchConflicts.ByFile(report, null));
            Assert.IsEmpty(SelectedBranchConflicts.ByFile(report, ""));
            Assert.IsEmpty(SelectedBranchConflicts.ByFile(null, "origin/a"));
        }

        /// <summary>
        /// The entry for no branch, an empty string and null all stand for no
        /// branch; the name of a branch does not.
        /// </summary>
        [Test]
        public void NoBranchHasThreeForms()
        {
            Assert.AreEqual("(none)", SelectedBranchConflicts.NoBranch);
            Assert.IsTrue(SelectedBranchConflicts.IsNoBranch(SelectedBranchConflicts.NoBranch));
            Assert.IsTrue(SelectedBranchConflicts.IsNoBranch(""));
            Assert.IsTrue(SelectedBranchConflicts.IsNoBranch(null));
            Assert.IsFalse(SelectedBranchConflicts.IsNoBranch("origin/a"));
        }

        /// <summary>
        /// The line in the tooltip names the other branches in the given order.
        /// </summary>
        [Test]
        public void HoverLineNamesTheBranches()
        {
            Assert.AreEqual("Merge conflict with: origin/a, origin/b",
                            SelectedBranchConflicts.HoverLine(new[] { "origin/a", "origin/b" }));
        }
    }
}
