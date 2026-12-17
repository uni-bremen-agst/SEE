using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="MentionLinkStrategy"/>.
    /// </summary>
    internal class TestMentionLinkStrategy
    {
        /// <summary>
        /// Returns the references found in an issue.
        /// </summary>
        /// <param name="body">The description of the issue.</param>
        /// <param name="title">The title of the issue.</param>
        /// <returns>The references found.</returns>
        private static async Task<IList<NodeReference>> FindAsync(string body, string title = "")
        {
            return await new MentionLinkStrategy().FindReferencesAsync(new Issue { Id = "1", Title = title, Body = body });
        }

        /// <summary>
        /// Returns the values of all <paramref name="references"/> of the given <paramref name="kind"/>.
        /// </summary>
        /// <param name="references">The references.</param>
        /// <param name="kind">The kind of the references to be selected.</param>
        /// <returns>The values.</returns>
        private static IEnumerable<string> Values(IEnumerable<NodeReference> references, NodeReferenceKind kind)
        {
            return references.Where(reference => reference.Kind == kind).Select(reference => reference.Value);
        }

        [Test]
        public async Task TestPaths()
        {
            IList<NodeReference> references
                = await FindAsync("See Assets/SEE/City.cs, SEE\\Net\\Network.cs:42 and (Util.cs).");

            Assert.That(Values(references, NodeReferenceKind.MentionedPath),
                        Is.EquivalentTo(new[] { "Assets/SEE/City.cs", "SEE\\Net\\Network.cs", "Util.cs" }));
        }

        [Test]
        public async Task TestPathWithBlanksInCode()
        {
            IList<NodeReference> references = await FindAsync("Open `My Folder/My File.cs`.");

            Assert.That(Values(references, NodeReferenceKind.MentionedPath), Has.Member("My Folder/My File.cs"));
        }

        [Test]
        public async Task TestQualifiedNames()
        {
            IList<NodeReference> references
                = await FindAsync("SEE.Game.SEECity.Load() calls Parser::parse and `Foo#bar(int)`. Done.");

            Assert.That(Values(references, NodeReferenceKind.QualifiedName),
                        Is.EquivalentTo(new[] { "SEE.Game.SEECity.Load", "Parser::parse", "Foo#bar" }));
        }

        [Test]
        public async Task TestNoQualifiedNameWithinPath()
        {
            IList<NodeReference> references = await FindAsync("src/A.B.C/x and https://example.org/A.B");

            Assert.That(Values(references, NodeReferenceKind.QualifiedName), Is.Empty);
        }

        [Test]
        public async Task TestSimpleNamesOnlyInCode()
        {
            IList<NodeReference> references = await FindAsync("The Node in `Graph` and `Clear()`, but not `a b`.");

            Assert.That(references.Select(reference => (reference.Kind, reference.Value)),
                        Is.EquivalentTo(new[] { (NodeReferenceKind.SimpleName, "Graph"), (NodeReferenceKind.SimpleName, "Clear") }));
        }

        [Test]
        public async Task TestEvidence()
        {
            IList<NodeReference> references = await FindAsync("`Graph` again", "Bug in `Graph`");

            Assert.That(references, Has.Count.EqualTo(1));
            Assert.That(references[0].Strategy, Is.EqualTo(new MentionLinkStrategy().Name));
            Assert.That(references[0].Evidence, Is.EqualTo("\"Graph\" in the title"));
        }

        [Test]
        public async Task TestEmptyIssue()
        {
            Assert.That(await FindAsync(string.Empty, null), Is.Empty);
        }
    }
}
