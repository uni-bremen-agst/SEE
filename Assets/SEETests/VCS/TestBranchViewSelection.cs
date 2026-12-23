using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchViewSelection"/>.
    /// </summary>
    internal class TestBranchViewSelection
    {
        /// <summary>
        /// The nodes of a small city: the root repo holds src and docs; src holds
        /// src/a, with two files, and src/b, with one; docs holds one file.
        /// </summary>
        private static readonly Dictionary<string, string> parentOf = new()
        {
            { "repo", null },
            { "src", "repo" },
            { "src/a", "src" },
            { "src/a/A.cs", "src/a" },
            { "src/a/B.cs", "src/a" },
            { "src/b", "src" },
            { "src/b/C.cs", "src/b" },
            { "docs", "repo" },
            { "docs/D.md", "docs" },
        };

        /// <summary>
        /// The files of the branch, the nodes containing them and the root are kept;
        /// of the others, only the topmost are to be hidden.
        /// </summary>
        [Test]
        public void BranchFilesAndTheNodesContainingThemAreKept()
        {
            BranchViewSelection selection = BranchViewSelection.Compute(parentOf, new[] { "src/a/A.cs" },
                                                                        Array.Empty<string>());

            Assert.That(selection.KeptFiles, Is.EquivalentTo(new[] { "src/a/A.cs" }));
            Assert.That(selection.KeptNodes, Is.EquivalentTo(new[] { "repo", "src", "src/a", "src/a/A.cs" }));
            Assert.That(selection.TopmostOthers, Is.EquivalentTo(new[] { "src/a/B.cs", "src/b", "docs" }));
            Assert.That(selection.Others,
                        Is.EquivalentTo(new[] { "src/a/B.cs", "src/b", "src/b/C.cs", "docs", "docs/D.md" }));
        }

        /// <summary>
        /// A file the branch would conflict in is kept, though no file of the branch.
        /// </summary>
        [Test]
        public void ConflictingFilesAreKeptOutsideTheBranch()
        {
            BranchViewSelection selection = BranchViewSelection.Compute(parentOf, new[] { "src/a/A.cs" },
                                                                        new[] { "docs/D.md" });

            Assert.That(selection.KeptFiles, Is.EquivalentTo(new[] { "src/a/A.cs", "docs/D.md" }));
            Assert.That(selection.KeptNodes,
                        Is.EquivalentTo(new[] { "repo", "src", "src/a", "src/a/A.cs", "docs", "docs/D.md" }));
            Assert.That(selection.TopmostOthers, Is.EquivalentTo(new[] { "src/a/B.cs", "src/b" }));
        }

        /// <summary>
        /// Files without a node, such as those the branch adds, are counted and
        /// otherwise ignored.
        /// </summary>
        [Test]
        public void FilesWithoutNodeAreCounted()
        {
            BranchViewSelection selection = BranchViewSelection.Compute(parentOf, new[] { "src/a/A.cs", "src/New.cs" },
                                                                        new[] { "Gone.cs" });

            Assert.That(selection.BranchFilesWithoutNode, Is.EqualTo(1));
            Assert.That(selection.ConflictFilesWithoutNode, Is.EqualTo(1));
            Assert.That(selection.KeptFiles, Is.EquivalentTo(new[] { "src/a/A.cs" }));
        }

        /// <summary>
        /// A branch merged already has no files: only those it would conflict in
        /// are kept.
        /// </summary>
        [Test]
        public void MergedBranchKeepsOnlyConflictingFiles()
        {
            BranchViewSelection selection = BranchViewSelection.Compute(parentOf, Array.Empty<string>(),
                                                                        new[] { "src/b/C.cs" });

            Assert.That(selection.KeptFiles, Is.EquivalentTo(new[] { "src/b/C.cs" }));
            Assert.That(selection.KeptNodes, Is.EquivalentTo(new[] { "repo", "src", "src/b", "src/b/C.cs" }));
            Assert.That(selection.TopmostOthers, Is.EquivalentTo(new[] { "src/a", "docs" }));
        }

        /// <summary>
        /// Without files of the branch and conflicts, only the plate of the city stays.
        /// </summary>
        [Test]
        public void MergedBranchWithoutConflictsKeepsOnlyTheRoot()
        {
            BranchViewSelection selection = BranchViewSelection.Compute(parentOf, Array.Empty<string>(),
                                                                        Array.Empty<string>());

            Assert.That(selection.KeptFiles, Is.Empty);
            Assert.That(selection.KeptNodes, Is.EquivalentTo(new[] { "repo" }));
            Assert.That(selection.TopmostOthers, Is.EquivalentTo(new[] { "src", "docs" }));
            Assert.That(selection.Others.Count, Is.EqualTo(parentOf.Count - 1));
        }

        /// <summary>
        /// Null arguments are refused.
        /// </summary>
        [Test]
        public void NullArgumentsAreRefused()
        {
            Assert.Throws<ArgumentNullException>(() => BranchViewSelection.Compute(null, Array.Empty<string>(),
                                                                                   Array.Empty<string>()));
            Assert.Throws<ArgumentNullException>(() => BranchViewSelection.Compute(parentOf, null,
                                                                                   Array.Empty<string>()));
            Assert.Throws<ArgumentNullException>(() => BranchViewSelection.Compute(parentOf, Array.Empty<string>(),
                                                                                   null));
        }
    }
}
