using NUnit.Framework;
using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="BranchAuthorSelection"/>.
    /// </summary>
    internal class TestBranchAuthorSelection
    {
        /// <summary>
        /// An author with a sphere.
        /// </summary>
        private const string alice = "Alice<alice@example.com>";

        /// <summary>
        /// Another author with a sphere.
        /// </summary>
        private const string bob = "Bob<bob@example.com>";

        /// <summary>
        /// An author with a sphere who has no commit in the branch.
        /// </summary>
        private const string carol = "Carol<carol@example.com>";

        /// <summary>
        /// An author without a sphere.
        /// </summary>
        private const string dave = "Dave<dave@example.com>";

        /// <summary>
        /// The authors the spheres of the city stand for.
        /// </summary>
        private static readonly string[] spheres = { alice, bob, carol };

        /// <summary>
        /// Only the spheres of authors of the branch stay; an author of the branch
        /// without a sphere is told.
        /// </summary>
        [Test]
        public void OnlyAuthorsOfTheBranchKeepTheirSphere()
        {
            BranchAuthorSelection selection = BranchAuthorSelection.Compute
                (spheres, new[] { alice, bob, dave }, Files(("A.cs", new[] { alice })), new[] { "A.cs" });

            Assert.That(selection.VisibleAuthors, Is.EquivalentTo(new[] { alice, bob }));
            Assert.That(selection.AuthorsWithoutSphere, Is.EqualTo(new[] { dave }));
        }

        /// <summary>
        /// A line is drawn from an author to every visible file they changed in the
        /// branch, and to no other file.
        /// </summary>
        [Test]
        public void LinesGoToTheVisibleFilesChangedInTheBranch()
        {
            IReadOnlyDictionary<string, IReadOnlyList<string>> files
                = Files(("A.cs", new[] { alice }), ("B.cs", new[] { alice, bob }), ("Hidden.cs", new[] { bob }));

            BranchAuthorSelection selection = BranchAuthorSelection.Compute
                (spheres, new[] { alice, bob }, files, new[] { "A.cs", "B.cs", "Conflicting.cs" });

            Assert.That(Pairs(selection), Is.EqualTo(new[] { alice + " A.cs", alice + " B.cs", bob + " B.cs" }));
        }

        /// <summary>
        /// The authors of the branch and of the spheres are compared as the city
        /// reads them, trimmed; the line names the author as the sphere does.
        /// </summary>
        [Test]
        public void AuthorsAreComparedAsTheCityReadsThem()
        {
            BranchAuthorSelection selection = BranchAuthorSelection.Compute
                (spheres, new[] { "Alice <alice@example.com>" }, Files(("A.cs", new[] { "Alice <alice@example.com>" })),
                 new[] { "A.cs" });

            Assert.That(selection.VisibleAuthors, Is.EquivalentTo(new[] { alice }));
            Assert.That(Pairs(selection), Is.EqualTo(new[] { alice + " A.cs" }));
            Assert.That(selection.AuthorsWithoutSphere, Is.Empty);
        }

        /// <summary>
        /// A branch merged already has no commits, hence no authors: no sphere stays
        /// and no line is drawn.
        /// </summary>
        [Test]
        public void MergedBranchKeepsNoSphere()
        {
            BranchAuthorSelection selection = BranchAuthorSelection.Compute
                (spheres, Array.Empty<string>(), Files(), new[] { "Conflicting.cs" });

            Assert.That(selection.VisibleAuthors, Is.Empty);
            Assert.That(selection.Links, Is.Empty);
            Assert.That(selection.AuthorsWithoutSphere, Is.Empty);
        }

        /// <summary>
        /// Null arguments are refused.
        /// </summary>
        [Test]
        public void NullArgumentsAreRefused()
        {
            Assert.Throws<ArgumentNullException>(() => BranchAuthorSelection.Compute
                (null, Array.Empty<string>(), Files(), Array.Empty<string>()));
            Assert.Throws<ArgumentNullException>(() => BranchAuthorSelection.Compute
                (spheres, null, Files(), Array.Empty<string>()));
            Assert.Throws<ArgumentNullException>(() => BranchAuthorSelection.Compute
                (spheres, Array.Empty<string>(), null, Array.Empty<string>()));
            Assert.Throws<ArgumentNullException>(() => BranchAuthorSelection.Compute
                (spheres, Array.Empty<string>(), Files(), null));
        }

        /// <summary>
        /// The authors of every file, as <see cref="BranchSummary.AuthorsByFile"/> gives them.
        /// </summary>
        /// <param name="files">Every file with its authors.</param>
        /// <returns>The authors by file.</returns>
        private static IReadOnlyDictionary<string, IReadOnlyList<string>> Files
            (params (string File, string[] Authors)[] files)
        {
            Dictionary<string, IReadOnlyList<string>> result = new();
            foreach ((string file, string[] authors) in files)
            {
                result[file] = authors;
            }
            return result;
        }

        /// <summary>
        /// The lines of <paramref name="selection"/>, each as its author and file.
        /// </summary>
        /// <param name="selection">The selection.</param>
        /// <returns>The lines, in their order.</returns>
        private static List<string> Pairs(BranchAuthorSelection selection)
        {
            List<string> result = new();
            foreach (BranchAuthorSelection.Link link in selection.Links)
            {
                result.Add(link.Author + " " + link.File);
            }
            return result;
        }
    }
}
