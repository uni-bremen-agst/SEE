using NUnit.Framework;
using SEE.Graphs.GraphSearch;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.Graphs
{
    /// <summary>In-memory tests for the graph-only Ask SEE query service.</summary>
    internal class TestNodeQueryService
    {
        private static Graph Fixture()
        {
            Graph graph = new();
            graph.AddNode(new Node { ID = "svc-b", Type = "Method", SourceName = "Process" });
            graph.AddNode(new Node { ID = "svc-a", Type = "Method", SourceName = "Process",
                                     Directory = @"src\api", Filename = "A.cs" });
            graph.AddNode(new Node { ID = "other", Type = "Class", SourceName = "Processor" });
            graph.AddNode(new Node { ID = "missing", Type = "File", Filename = "Missing.cs" });
            return graph;
        }

        private static NodeQueryService Service(Graph graph)
        {
            return new NodeQueryService(graph, "city-demo", "project-r1", node => node.ID);
        }

        [Test]
        public void MatchesNamesAndTypesOrdinally()
        {
            NodeQueryService service = Service(Fixture());
            Assert.That(service.FindNodes("Process").Items.Count, Is.EqualTo(3));
            Assert.That(service.FindNodes("process").Items, Is.Empty);
            Assert.That(service.FindNodes("svc-a").Items, Is.Empty);
            Assert.That(service.FindNodes("Process", types: new[] { "Class" }).Items.Single().Name,
                        Is.EqualTo("Processor"));
            Assert.That(service.FindNodes("Process", types: new[] { "Unknown" }).Items, Is.Empty);
            Assert.That(Service(new Graph()).FindNodes("Process").Items, Is.Empty);
        }

        [Test]
        public void PagesKeepTheirSnapshot()
        {
            Graph graph = Fixture();
            NodeQueryService.Page first = Service(graph).FindNodes("Process", exact: true, limit: 1);
            Assert.That(first.Items.Single().Key.NodeId, Is.EqualTo("svc-a"));
            graph.Nodes().Single(node => node.ID == "svc-b").SourceName = "Changed";
            NodeQueryService.Page second = first.Next();
            Assert.That(second.Items.Single().Key.NodeId, Is.EqualTo("svc-b"));
            Assert.That(second.Items.Single().Name, Is.EqualTo("Process"));
            Assert.That(second.Next, Is.Null);
            Assert.That(first.Next().Items, Is.EqualTo(second.Items));
            Assert.That(Service(graph).FindNodes("Process", exact: true).Items.Count, Is.EqualTo(1));
        }

        [Test]
        public void PathsAreOptionalAndSeparateFromNames()
        {
            Graph graph = Fixture();
            Node node = graph.Nodes().Single(n => n.ID == "svc-a");
            Dictionary<string, string> before = new(node.StringAttributes);
            NodeQueryService service = Service(graph);
            Assert.That(service.FindNodes("A.cs").Items, Is.Empty);
            Assert.That(service.FindNodes(@"src\api\A.cs", exact: true, bySourcePath: true)
                               .Items.Single().SourcePath, Is.EqualTo("src/api/A.cs"));
            Assert.That(service.FindNodes("Missing", bySourcePath: true).Items.Single().Name, Is.Empty);
            Assert.That(service.FindNodes("Process", exact: true).Items.Last().SourcePath, Is.Null);
            Assert.That(node.StringAttributes, Is.EquivalentTo(before));
        }

        [TestCase("../private")]
        [TestCase("/absolute")]
        [TestCase(@"C:\local")]
        public void ExcludesUnusablePaths(string directory)
        {
            Graph graph = new();
            graph.AddNode(new Node { ID = "a", Type = "File", Directory = directory, Filename = "A.cs" });
            Assert.That(Service(graph).FindNodes("A.cs", bySourcePath: true).Items, Is.Empty);
        }

        [Test]
        public void PersistentKeySurvivesReloadAndDistinguishesProjectsAndRevisions()
        {
            (string, string, string) Resolve(string city, string revision, string runtimeId)
            {
                Graph graph = new();
                graph.AddNode(new Node { ID = runtimeId, SourceName = "Process", Type = "Method" });
                NodeQueryService service = new(graph, city, revision, _ => "svc-a");
                return service.FindNodes("Process").Items.Single().Key;
            }

            (string, string, string) key = Resolve("city-a", "r1", "temporary-1");
            Assert.That(key, Is.EqualTo(("city-a", "r1", "svc-a")));
            Assert.That(Resolve("city-a", "r1", "temporary-2"), Is.EqualTo(key));
            Assert.That(Resolve("city-b", "r1", "temporary-1"), Is.Not.EqualTo(key));
            Assert.That(Resolve("city-a", "r2", "temporary-1"), Is.Not.EqualTo(key));
        }

        [Test]
        public void RejectsUnverifiedAndAmbiguousMappings()
        {
            Graph graph = Fixture();
            Assert.Throws<ArgumentException>(() => new NodeQueryService(graph, "city", "r", _ => null));
            Assert.Throws<ArgumentException>(() => new NodeQueryService(graph, "city", "r", _ => "same"));
            Assert.Throws<ArgumentException>(() => new NodeQueryService(graph, "", "r", n => n.ID));
            Assert.Throws<ArgumentException>(() => new NodeQueryService(graph, "city", "", n => n.ID));
        }

        [Test]
        public void EnforcesBounds()
        {
            NodeQueryService service = Service(Fixture());
            Assert.Throws<ArgumentException>(() => service.FindNodes(""));
            Assert.Throws<ArgumentException>(() => service.FindNodes(new string('a', 257)));
            Assert.Throws<ArgumentOutOfRangeException>(() => service.FindNodes("a", limit: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => service.FindNodes("a", limit: 101));
            Assert.Throws<ArgumentException>(() => service.FindNodes("a", types: new[] { "A", "A" }));
            Assert.Throws<ArgumentException>(() => service.FindNodes("a", types: new[] { "" }));
            IEnumerable<string> tooManyTypes = Enumerable.Range(1, 21).Select(i => "Type" + i);
            Assert.Throws<ArgumentException>(() => service.FindNodes("a", types: tooManyTypes));
            string boundary = string.Concat(Enumerable.Repeat("\U0001F600", 256));
            Assert.That(service.FindNodes(boundary, limit: 100).Items, Is.Empty);
            Assert.Throws<ArgumentException>(() => service.FindNodes(boundary + "x"));
        }

        [Test]
        public void LargeGraphHasNoGapsOrDuplicates()
        {
            Graph graph = new();
            for (int i = 1000; i >= 0; i--)
            {
                graph.AddNode(new Node { ID = i.ToString("D4"), Type = "Method", SourceName = "Process" });
            }
            NodeQueryService.Page page = Service(graph).FindNodes("Process");
            int expected = 0;
            while (page != null)
            {
                Assert.That(page.Items.Count, Is.EqualTo(Math.Min(50, 1001 - expected)));
                foreach (NodeQueryService.Hit hit in page.Items)
                {
                    Assert.That(hit.Key.NodeId, Is.EqualTo(expected.ToString("D4")));
                    expected++;
                }
                page = page.Next?.Invoke();
            }
            Assert.That(expected, Is.EqualTo(1001));
        }
    }
}
