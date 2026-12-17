using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using SEE.Graphs;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="IssueLinkIndex"/>.
    /// </summary>
    internal class TestIssueLinkIndex
    {
        /// <summary>
        /// An issue mentioning the types Old and New.
        /// </summary>
        private readonly Issue issue = new() { Id = "1", Key = "#1", Title = "Replace `Old`", Body = "Use N.New instead of `Old`." };

        /// <summary>
        /// The index to be tested.
        /// </summary>
        private IssueLinkIndex index;

        /// <summary>
        /// Creates an empty index.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            index = new IssueLinkIndex(new[] { new MentionLinkStrategy() });
        }

        /// <summary>
        /// Returns a new graph.
        /// </summary>
        /// <param name="ids">The IDs of its nodes.</param>
        /// <returns>The graph.</returns>
        private static Graph GraphWith(params string[] ids)
        {
            Graph result = new("");
            foreach (string id in ids)
            {
                result.AddNode(new Node { ID = id, Type = "Class" });
            }
            return result;
        }

        [Test]
        public async Task TestBothDirections()
        {
            index.Show(GraphWith("N.Old", "N.New", "N.Other"));
            await index.AddAsync(issue);

            Assert.That(index.LinksOf(issue).Select(link => link.NodeID), Is.EquivalentTo(new[] { "N.Old", "N.New" }));
            Assert.That(index.LinksTo("N.New").Select(link => link.Issue), Is.EqualTo(new[] { issue }));
            Assert.That(index.LinksTo("N.New")[0].Reason, Is.EqualTo("Mentioned in text: \"N.New\" in the description"));
            Assert.That(index.LinksTo("N.Other"), Is.Empty);
            Assert.That(index.MissingNodesOf(issue), Is.Empty);
        }

        [Test]
        public async Task TestLinksFollowTheShownRevision()
        {
            Graph first = GraphWith("N.Old");
            Graph second = GraphWith("N.Old", "N.New");
            Graph third = GraphWith("N.New");
            Graph[] revisions = { first, second, third };
            await index.AddAsync(issue);

            index.Show(first, revisions);
            Assert.That(index.LinksOf(issue).Select(link => link.NodeID), Is.EqualTo(new[] { "N.Old" }));
            Assert.That(index.MissingNodesOf(issue), Is.EqualTo(new[] { "N.New" }));

            index.Show(second, revisions);
            Assert.That(index.LinksOf(issue).Select(link => link.NodeID), Is.EquivalentTo(new[] { "N.Old", "N.New" }));
            Assert.That(index.MissingNodesOf(issue), Is.Empty);

            index.Show(third, revisions);
            Assert.That(index.LinksOf(issue).Select(link => link.NodeID), Is.EqualTo(new[] { "N.New" }));
            Assert.That(index.MissingNodesOf(issue), Is.EqualTo(new[] { "N.Old" }));
            Assert.That(index.LinksTo("N.Old"), Is.Empty);
        }

        [Test]
        public async Task TestShowTakesChangesOfTheGraphIntoAccount()
        {
            Graph graph = GraphWith("N.Old");
            index.Show(graph);
            await index.AddAsync(issue);

            graph.AddNode(new Node { ID = "N.New", Type = "Class" });
            index.Show(graph);

            Assert.That(index.LinksTo("N.New"), Has.Count.EqualTo(1));
        }

        [Test]
        public async Task TestAddReplacesIssue()
        {
            index.Show(GraphWith("N.Old", "N.New"));
            await index.AddAsync(issue);
            Issue updated = new() { Id = issue.Id, Key = issue.Key, Title = "Remove `Old`" };
            await index.AddAsync(updated);

            Assert.That(index.LinksOf(updated).Select(link => link.NodeID), Is.EqualTo(new[] { "N.Old" }));
            Assert.That(index.LinksTo("N.New"), Is.Empty);
        }

        [Test]
        public async Task TestNothingShown()
        {
            await index.AddAsync(issue);

            Assert.That(index.LinksOf(issue), Is.Empty);
            Assert.That(index.MissingNodesOf(issue), Is.Empty);
        }
    }
}
