using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SEE.Graphs;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="NodeReferenceResolver"/>.
    /// </summary>
    internal class TestNodeReferenceResolver
    {
        /// <summary>
        /// The graph the references are resolved against.
        /// </summary>
        private Graph graph;

        /// <summary>
        /// Creates an empty graph.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            graph = new Graph("");
        }

        /// <summary>
        /// Adds a new node to <see cref="graph"/>.
        /// </summary>
        /// <param name="id">The ID of the node.</param>
        /// <param name="directory">The directory of its file; may be null.</param>
        /// <param name="filename">The name of its file; may be null.</param>
        /// <param name="parent">Its parent; may be null.</param>
        /// <param name="sourceName">Its name; may be null.</param>
        /// <returns>The new node.</returns>
        private Node Add(string id, string directory = null, string filename = null, Node parent = null, string sourceName = null)
        {
            Node node = new() { ID = id, Type = "Class" };
            if (filename != null)
            {
                node.Directory = directory;
                node.Filename = filename;
            }
            if (sourceName != null)
            {
                node.SourceName = sourceName;
            }
            graph.AddNode(node);
            parent?.AddChild(node);
            return node;
        }

        /// <summary>
        /// Returns the IDs of the nodes a reference is resolved to.
        /// </summary>
        /// <param name="kind">The kind of the reference.</param>
        /// <param name="value">The value of the reference.</param>
        /// <returns>The IDs of the nodes.</returns>
        private IEnumerable<string> Resolve(NodeReferenceKind kind, string value)
        {
            return new NodeReferenceResolver(graph).Resolve(new NodeReference(kind, value, "", "")).Select(node => node.ID);
        }

        [TestCase("Assets/SEE/City.cs", Description = "Complete")]
        [TestCase("./Assets/SEE/City.cs", Description = "Relative to the current directory")]
        [TestCase("SEE\\City.cs", Description = "Other separator")]
        [TestCase("City.cs", Description = "File name only")]
        [TestCase("//github.com/owner/repository/blob/master/Assets/SEE/City.cs", Description = "From a URL")]
        public void TestMentionedPath(string path)
        {
            Add("City", "Assets/SEE", "City.cs");
            Add("Other", "Assets/SEE", "BigCity.cs");

            Assert.That(Resolve(NodeReferenceKind.MentionedPath, path), Is.EqualTo(new[] { "City" }));
        }

        [Test]
        public void TestAmbiguousPath()
        {
            Add("A", "Assets/A/Util", "City.cs");
            Add("B", "Assets/B/Util", "City.cs");

            Assert.That(Resolve(NodeReferenceKind.MentionedPath, "Util/City.cs"), Is.Empty);
            Assert.That(Resolve(NodeReferenceKind.MentionedPath, "B/Util/City.cs"), Is.EqualTo(new[] { "B" }));
        }

        [Test]
        public void TestRepositoryPath()
        {
            Add("City", "SEE/Game", "City.cs");
            Add("Main", "", "Main.cs");

            Assert.That(Resolve(NodeReferenceKind.RepositoryPath, "Assets/SEE/Game/City.cs"), Is.EqualTo(new[] { "City" }));
            Assert.That(Resolve(NodeReferenceKind.RepositoryPath, "Main.cs"), Is.EqualTo(new[] { "Main" }));
            // These are complete and, hence, denote other files.
            Assert.That(Resolve(NodeReferenceKind.RepositoryPath, "Game/City.cs"), Is.Empty);
            Assert.That(Resolve(NodeReferenceKind.RepositoryPath, "Tools/Main.cs"), Is.Empty);
        }

        [Test]
        public void TestPathYieldsOutermostNodes()
        {
            Node first = Add("N.First", "src", "Two.cs");
            Add("N.First.M()", "src", "Two.cs", first);
            Add("N.Second", "src", "Two.cs");

            Assert.That(Resolve(NodeReferenceKind.MentionedPath, "src/Two.cs"), Is.EquivalentTo(new[] { "N.First", "N.Second" }));
        }

        [TestCase("N.M.List.Add")]
        [TestCase("List.Add")]
        [TestCase("List::Add")]
        [TestCase("List#Add")]
        public void TestQualifiedNameIncludesOverloads(string name)
        {
            Add("N.M.List`1");
            Add("N.M.List<T>.Add(T)");
            Add("N.M.List`1.Add(T,System.Collections.Generic.List<N.M.X>)");
            Add("N.M.MyList.Add(T)");

            Assert.That(Resolve(NodeReferenceKind.QualifiedName, name),
                        Is.EquivalentTo(new[] { "N.M.List<T>.Add(T)", "N.M.List`1.Add(T,System.Collections.Generic.List<N.M.X>)" }));
        }

        [Test]
        public void TestAmbiguousName()
        {
            Add("A.Node");
            Add("B.Node");

            Assert.That(Resolve(NodeReferenceKind.SimpleName, "Node"), Is.Empty);
            Assert.That(Resolve(NodeReferenceKind.QualifiedName, "B.Node"), Is.EqualTo(new[] { "B.Node" }));
        }

        [Test]
        public void TestTypeIsPreferredToConstructor()
        {
            Add("N.City");
            Add("N.City.City(int)");

            Assert.That(Resolve(NodeReferenceKind.SimpleName, "City"), Is.EqualTo(new[] { "N.City" }));
        }

        [Test]
        public void TestNamesAreCaseSensitive()
        {
            Add("N.City");

            Assert.That(Resolve(NodeReferenceKind.SimpleName, "city"), Is.Empty);
        }

        [Test]
        public void TestNamesIfIDsArePaths()
        {
            Node file = Add("src/City.cs", "src", "City.cs", sourceName: "City.cs");
            Node type = Add("src/City.cs#12", "src", "City.cs", file, "City");
            Add("src/City.cs#15", "src", "City.cs", type, "Load()");

            Assert.That(Resolve(NodeReferenceKind.QualifiedName, "City.Load"), Is.EqualTo(new[] { "src/City.cs#15" }));
        }
    }
}
