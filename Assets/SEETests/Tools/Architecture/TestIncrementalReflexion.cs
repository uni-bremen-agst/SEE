using System;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using MoreLinq;
using UnityEngine;
using SEE.Graphs;
using SEE.Graphs.Events;
using SEE.Graphs.Reflexion;

namespace SEE.Tools.Architecture
{
    /// <summary>
    /// Tests for the incremental reflexion analysis.
    ///
    /// These test cases follows the scenarios described in the paper
    /// "Incremental Reflexion Analysis", Rainer Koschke, Journal on Software Maintenance
    /// and Evolution, 2011, DOI 10.1002 / smr.542 in Figure 8.
    /// </summary>
    internal class TestIncrementalReflexion : TestReflexionAnalysis
    {
        /// <summary>
        /// The implementation nodes in the implementation graph: i[j] where 1 <= j <= 17.
        ///
        /// Note: i[0] does not exist.
        /// </summary>
        private Dictionary<int, Node> i;

        /// <summary>
        /// The implementation edges in the implementation graph: (x, y) for an edge from ix to iy.
        /// </summary>
        private Dictionary<(int, int), Edge> ie;

        /// <summary>
        /// The architecture nodes in the architecture graph: a[j] where 1 <= j <= 8.
        ///
        /// Note: a[0] does not exist.
        /// </summary>
        private Dictionary<int, Node> a;

        /// <summary>
        /// The architecture edges in the architecture graph: (x, y) for an edge from ax to ay.
        /// </summary>
        private Dictionary<(int, int), Edge> ae;

        /// <summary>
        /// Sets up all three graphs (implementation, architecture,
        /// mapping) and registers itself at the reflexion analysis
        /// to obtain the results via the callback Update(ChangeEvent).
        /// Does not really run the analysis, however.
        /// </summary>
        [SetUp]
        protected override void Setup()
        {
            base.Setup();
            AddImplementation();
            AddArchitecture();
            SetupReflexion();
        }

        private void SetupReflexion()
        {
            graph.Subscribe(this);
            // An initial run is necessary to set up the necessary data structures.
            graph.RunAnalysis();
        }

        [TearDown]
        protected override void Teardown()
        {
            base.Teardown();
            i = null;
            a = null;
        }

        /// <summary>
        /// Saves iml, arch, and mapping to separate GXL files. Useful for debugging.
        /// </summary>
        protected void SaveGraphs()
        {
            (Graph implementation, Graph architecture, Graph mapping) = graph.Disassemble();
            Save(implementation, architecture, mapping);
        }

        private Edge AddToGraph(string edgeType, Node from, Node to)
        {
            return NewEdge(from, to, edgeType);
        }

        /// <summary>
        /// Creates an architecture as follows:
        ///
        /// Node hierarchy (child => parent):
        ///   a1 => a8
        ///   a2 => a8
        ///   a3
        ///   a4
        ///   a5 => a7
        ///   a6 => a7
        ///   a7
        ///   a8
        /// Dependency edges (n1 depends on n2: n1 -> n2):
        ///   a3 -> a7
        ///   a1 -> a3
        ///   a8 -> a8
        ///   a2 -> a4
        /// </summary>
        /// <returns></returns>
        private void AddArchitecture()
        {
            a = new Dictionary<int, Node>();
            for (int j = 1; j <= 9; j++)
            {
                a[j] = NewNode(true, "a" + j, "Component");
            }

            a[7].AddChild(a[6]);
            a[7].AddChild(a[5]);

            a[8].AddChild(a[1]);
            a[8].AddChild(a[2]);

            (int, int)[] edgesFromTo =
            {
                (3, 7), (1, 3), (8, 8), (2, 4)
            };
            ae = CreateEdgesDictionary(edgesFromTo, a);
        }

        /// <summary>
        /// Returns a new dictionary mapping from (source id, target id) to a newly created edge which maps from
        /// <paramref name="nodes"/>[source id] to <paramref name="nodes"/>[target id].
        /// </summary>
        private Dictionary<(int, int), Edge> CreateEdgesDictionary(IEnumerable<(int, int)> edges,
                                                                   IDictionary<int, Node> nodes)
        {
            return edges.ToDictionary(x => x, x => AddToGraph(call, nodes[x.Item1], nodes[x.Item2]));
        }

        /// <summary>
        /// Creates an implementation as follows:
        ///
        /// Node hierarchy (child => parent):
        ///   i1
        ///   i2  => i1
        ///   i3  => i2
        ///   i4  => i3
        ///   i5  => i3
        ///   i6  => i3
        ///   i7  => i2
        ///   i8  => i7
        ///   i9  => i7
        ///   i10 => i7
        ///   i11 => i1
        ///   i12 => i11
        ///   i13 => i11
        ///   i14
        ///   i15
        ///   i16
        ///   i17
        ///
        /// Dependency edges (n1 depends on n2: n1 -> n2):
        ///   1: i3 -> i15
        ///   2: i4 -> i16
        ///   3: i5 -> i17
        ///   4: i8 -> i6
        ///   5: i9 -> i8
        ///   6: i9 -> i10
        ///   7: i12 -> i10
        ///   8: i12 -> i9
        ///   9: i14 -> i13
        /// </summary>
        private void AddImplementation()
        {
            i = new Dictionary<int, Node>();
            for (int j = 1; j <= 17; j++)
            {
                i[j] = NewNode(false, "i" + j);
            }

            i[1].AddChild(i[2]);
            i[1].AddChild(i[11]);

            i[2].AddChild(i[3]);
            i[2].AddChild(i[7]);

            i[3].AddChild(i[4]);
            i[3].AddChild(i[5]);
            i[3].AddChild(i[6]);

            i[7].AddChild(i[8]);
            i[7].AddChild(i[9]);
            i[7].AddChild(i[10]);

            i[11].AddChild(i[12]);
            i[11].AddChild(i[13]);

            (int, int)[] edgesFromTo =
            {
                (3, 15), (4, 16), (5, 17), (8, 6), (9, 8), (9, 10), (12, 10), (12, 9), (14, 13)
            };
            ie = CreateEdgesDictionary(edgesFromTo, i);
        }

        //--------------------
        // Incremental mapping
        //--------------------

        private void AssertMapped(Node implNode, Node archNode)
        {
            Assert.That(changes.OfType<EdgeEvent>()
                               .Count(x => x.Change == ChangeType.Addition
                                           && x.Affected == ReflexionSubgraphs.Mapping
                                           && x.Edge.Source.ID == implNode.ID
                                           && x.Edge.Target.ID == archNode.ID),
                        Is.GreaterThanOrEqualTo(1),
                        $"There is no mapping edge from {implNode.ID} to {archNode.ID}.");
        }

        private void AssertUnmapped(Node implNode, Node archNode)
        {
            Assert.That(changes.OfType<EdgeEvent>()
                               .Count(x => x.Change == ChangeType.Removal
                                           && x.Affected == ReflexionSubgraphs.Mapping
                                           && x.Edge.Source.ID == implNode.ID
                                           && x.Edge.Target.ID == archNode.ID),
                        Is.GreaterThanOrEqualTo(1),
                        $"The mapping edge from {implNode.ID} to {archNode.ID} was not removed.");
        }

        /// <summary>
        /// Mapping i1 -> a1 and i2 -> a1.
        /// Expected result: a propagated edge from a1 to a1 that is implicitly allowed.
        /// </summary>
        [Test]
        public void TestMappingToSameComponentA()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("DUMMYBASEPATH");
            SetupReflexion();
            ResetEvents();

            Node a1 = NewNode(true, "a1", "Component");
            Node a2 = NewNode(true, "a2", "Component");

            Node i1 = NewNode(false, "i1", "Routine");
            Node i2 = NewNode(false, "i2", "Routine");
            Edge e = NewEdge(i1, i2, call);

            // i1 -> a1
            graph.AddMapsToEdge(i1, a1);
            AssertMapped(i1, a1);
            ResetEvents();

            // i2 -> a1
            graph.AddMapsToEdge(i2, a1);
            AssertMapped(i2, a1);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ignorePropagated: true);
            Assert.That(IsPropagated(a1, a1, call), Is.True,
                        $"Edge {a1.ID} -> {a1.ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsImplicitlyAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state ImplicitlyAllowed.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);
            ResetEvents();
        }

        /// <summary>
        /// Mapping i2 -> a1 and i1 -> a1 (analogous to TestMappingToSameComponentA, but
        /// the order of the mapping is swapped).
        /// Expected result: a propagated edge from a1 to a1 that is implicitly allowed.
        /// </summary>
        [Test]
        public void TestMappingToSameComponentB()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("DUMMYBASEPATH");
            SetupReflexion();
            ResetEvents();

            Node a1 = NewNode(true, "a1", "Component");
            Node a2 = NewNode(true, "a2", "Component");

            Node i1 = NewNode(false, "i1", "Routine");
            Node i2 = NewNode(false, "i2", "Routine");
            Edge e = NewEdge(i1, i2, call);

            // i2 -> a1
            graph.AddMapsToEdge(i2, a1);
            AssertMapped(i2, a1);
            ResetEvents();

            // i1 -> a1
            graph.AddMapsToEdge(i1, a1);
            AssertMapped(i1, a1);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ignorePropagated: false);
            Assert.That(IsPropagated(a1, a1, call), Is.True,
                        $"Edge {a1.ID} -> {a1.ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsImplicitlyAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state ImplicitlyAllowed.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);
            ResetEvents();
        }

        [Test]
        public void TestRemapping()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("DUMMYBASEPATH");
            SetupReflexion();
            ResetEvents();

            Node a1 = NewNode(true, "a1", "Component");
            Node a2 = NewNode(true, "a2", "Component");

            Node i1 = NewNode(false, "i1", "Routine");
            Node i2 = NewNode(false, "i2", "Routine");
            Edge e = NewEdge(i1, i2, call);

            // i1 -> a1
            graph.AddMapsToEdge(i1, a1);
            AssertMapped(i1, a1);
            ResetEvents();

            // i2 -> a2
            graph.AddMapsToEdge(i2, a2);
            AssertMapped(i2, a2);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ignorePropagated: false);
            Assert.That(IsPropagated(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsDivergent(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Divergent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);
            ResetEvents();

            // unmap i1
            graph.RemoveFromMapping(i1);
            AssertUnmapped(i1, a1);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Removal, ignorePropagated: false);
            Assert.That(IsUnpropagated(a1, a2, call), Is.True,
                        $"Propagated edge {a1.ID} -> {a2.ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsUnmapped(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Unmapped.");
            ResetEvents();

            // i1 -> a2
            graph.AddMapsToEdge(i1, a2);
            AssertMapped(i1, a2);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ignorePropagated: false);
            Assert.That(IsPropagated(a2, a2, call), Is.True,
                        $"Edge {a2.ID} -> {a2.ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsImplicitlyAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state ImplicitlyAllowed.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);
        }

        /// <summary>
        /// Adds an implementation edge i1 -> i2 where at least one of i1 and i2 is not mapped.
        /// Expected result: the edge is unmapped, observers are informed exactly once about this
        /// state change, and nothing is propagated to the architecture.
        /// </summary>
        /// <param name="mapSource">Whether i1 is mapped.</param>
        /// <param name="mapTarget">Whether i2 is mapped.</param>
        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TestAddUnmappedImplementationEdge(bool mapSource, bool mapTarget)
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("DUMMYBASEPATH");
            SetupReflexion();

            Node a1 = NewNode(true, "a1", "Component");
            Node i1 = NewNode(false, "i1", "Routine");
            Node i2 = NewNode(false, "i2", "Routine");
            if (mapSource)
            {
                graph.AddMapsToEdge(i1, a1);
            }
            if (mapTarget)
            {
                graph.AddMapsToEdge(i2, a1);
            }
            ResetEvents();

            Edge edge = NewEdge(i1, i2, call);

            Assert.That(edge.State(), Is.EqualTo(State.Unmapped));
            AssertSingleEdgeChange(edge, State.Undefined, State.Unmapped);
            // Includes propagated edges, that is, there must not be any.
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ignorePropagated: false);
            Assert.That(changes.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// Adds an architecture edge a1 -> a2 not covered by any implementation edge.
        /// Expected result: the edge is absent and observers are informed exactly once about this
        /// state change. The old state is Specified and not Undefined. Observers must not rely on
        /// Undefined to detect newly added architecture edges.
        /// </summary>
        [Test]
        public void TestAddAbsentArchitectureEdge()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("DUMMYBASEPATH");
            SetupReflexion();

            Node a1 = NewNode(true, "a1", "Component");
            Node a2 = NewNode(true, "a2", "Component");
            ResetEvents();

            Edge edge = NewEdge(a1, a2, call);

            Assert.That(edge.State(), Is.EqualTo(State.Absent));
            AssertSingleEdgeChange(edge, State.Specified, State.Absent);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            Assert.That(changes.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// Asserts that there is exactly one <see cref="EdgeChange"/> and that it reports that
        /// <paramref name="edge"/> changed from <paramref name="oldState"/> to <paramref name="newState"/>.
        /// </summary>
        /// <param name="edge">The edge expected to have changed.</param>
        /// <param name="oldState">The expected old state.</param>
        /// <param name="newState">The expected new state.</param>
        private void AssertSingleEdgeChange(Edge edge, State oldState, State newState)
        {
            AssertEventCountEquals<EdgeChange>(1);
            EdgeChange edgeChange = changes.OfType<EdgeChange>().Single();
            Assert.That(edgeChange.Edge, Is.SameAs(edge));
            Assert.That(edgeChange.OldState, Is.EqualTo(oldState));
            Assert.That(edgeChange.NewState, Is.EqualTo(newState));
        }

        [Test]
        public void TestSimpleImplEdgeChange()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("");
            SetupReflexion();
            ResetEvents();

            // Example taken from Figure 4 of "Incremental Reflexion Analysis" (Koschke, 2011)
            Node a_1 = NewNode(true, "a'1");
            Node a_2 = NewNode(true, "a'2");
            Node a1 = NewNode(true, "a1");
            Node a2 = NewNode(true, "a2");
            Node i_1 = NewNode(false, "i'1");
            Node i_2 = NewNode(false, "i'2");
            Node i1 = NewNode(false, "i1");
            Node i2 = NewNode(false, "i2");
            a_1.AddChild(a1);
            a_2.AddChild(a2);

            // We will now incrementally add the edges, starting with the architecture (creating an absence).
            Edge ea12 = AddToGraph(call, a_1, a_2);
            ResetEvents();
            SetupReflexion();
            Assert.That(IsAbsent(a_1, a_2, call), Is.True,
                        $"Edge {a_1.ID} -> {a_2.ID} must have changed to state Absent.");

            ResetEvents();
            graph.AddMapsToEdge(i_1, a1);
            graph.AddMapsToEdge(i_2, a2);
            graph.AddMapsToEdge(i1, a1);
            graph.AddMapsToEdge(i2, a2);

            // Test addition

            ResetEvents();
            graph.AddEdge(i1, i2, call);
            Assert.That(IsConvergent(a_1, a_2, call), Is.True,
                        $"Edge {a_1.ID} -> {a_2.ID} must have changed to state Convergent.");
            Assert.That(IsPropagated(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have been propagated to the architecture.");
            Assert.That(IsAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Allowed.");

            ResetEvents();
            graph.AddEdge(i_1, i_2, call);
            Assert.That(IsNotContained(a_1, a_2, call), Is.True,
                        $"Edge {a_1.ID} -> {a_2.ID} must not have changed its state.");
            Assert.That(IsNotContained(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must not have changed its state.");
            Assert.That(IsAllowed(i_1, i_2, call), Is.True,
                        $"Edge {i_1.ID} -> {i_2.ID} must have changed to state Allowed.");

            // Test deletion

            ResetEvents();
            graph.RemoveFromImplementation(i_1, i_2, call);
            Assert.That(IsNotContained(a_1, a_2, call), Is.True,
                        $"Edge {a_1.ID} -> {a_2.ID} must not have changed its state.");
            Assert.That(IsNotContained(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must not have changed its state.");

            ResetEvents();
            graph.RemoveFromImplementation(i1, i2, call);
            Assert.That(IsAbsent(a_1, a_2, call), Is.True,
                        $"Edge {a_1.ID} -> {a_2.ID} must have changed to state Absent.");
            Assert.That(IsUnpropagated(a1, a2, call), Is.True,
                        $"Propagated edge {a1.ID} -> {a2.ID} must have been removed from the architecture.");
        }

        [Test]
        public void TestSimpleIncrementalArchEdgeChange()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("");
            SetupReflexion();

            // Example taken from Figure 7 of "Incremental Reflexion Analysis" (Koschke, 2011).
            // We start by checking the "right side" scenario of the figure.
            Node a_1 = NewNode(true, "a'1");
            Node a_2 = NewNode(true, "a'2");
            Node a1 = NewNode(true, "a1");
            Node a2 = NewNode(true, "a2");
            Node i1 = NewNode(false, "i1");
            Node i2 = NewNode(false, "i2");
            a1.AddChild(a_1);
            a2.AddChild(a_2);

            // We expect an absence before and after the mapping, because no implementation dependency exists.
            Edge ea12 = AddToGraph(call, a1, a2);
            ResetEvents();
            SetupReflexion();
            graph.AddMapsToEdge(i1, a_1);
            graph.AddMapsToEdge(i2, a_2);
            Assert.That(IsAbsent(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have changed to state Absent.");
            AssertEventCountEquals<EdgeChange>(1);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ReflexionSubgraphs.Mapping);
            Assert.That(changes.Count, Is.EqualTo(3));

            ResetEvents();
            graph.RemoveEdge(ea12);
            AssertEventCountEquals<EdgeChange>(0); // no matching propagated edge exists
            Assert.That(changes.Count, Is.EqualTo(1));
            Assert.That(changes.OfType<EdgeEvent>()
                               .Single(x => x.Change == ChangeType.Removal
                                            && x.Affected == ReflexionSubgraphs.Architecture)
                               .Edge,
                        Is.EqualTo(ea12));

            // We will now check the "left side" scenario of the figure.
            // We will restore the "left side" state by using the incremental operations.
            ResetEvents();
            graph.AddEdge(a1, a2, call);
            Assert.That(IsAbsent(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have changed to state Absent.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(changes.OfType<EdgeEvent>()
                               .Count(x => x.Change == ChangeType.Addition
                                           && x.Affected == ReflexionSubgraphs.Architecture),
                        Is.EqualTo(1));
            Assert.That(changes.Count, Is.EqualTo(2));

            ResetEvents();
            graph.AddEdge(i1, i2, call);
            Assert.That(IsConvergent(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have changed to state Convergent.");
            Assert.That(IsAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Allowed.");
            AssertEventCountEquals<EdgeChange>(2);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ignorePropagated: false);
            Assert.That(changes.Count, Is.EqualTo(4));

            // Now we can check what happens once we remove ea12 (an allowed edge should become divergent).
            ResetEvents();
            graph.RemoveFromArchitecture(a1, a2, call);
            Assert.That(IsDivergent(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Divergent.");
            AssertEventCountEquals<EdgeChange>(1);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture);
            Assert.That(changes.Count, Is.EqualTo(2));

            // And one last time, we add it back to check the `Add` operation.
            ResetEvents();
            graph.AddEdge(a1, a2, call);
            Assert.That(IsConvergent(a1, a2, call), Is.True,
                        $"Edge {a1.ID} -> {a2.ID} must have changed to state Convergent.");
            Assert.That(IsAllowed(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Allowed.");
            AssertEventCountEquals<EdgeChange>(2);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            Assert.That(changes.Count, Is.EqualTo(3));
        }

        [Test]
        public void TestIncrementalImplHierarchyChange()
        {
            // We set up the reflexion graph as described in Figure 9 of the paper.
            MapIncrementally();
            ResetEvents();
            graph.Unparent(i[7]);
            Assert.That(changes.OfType<HierarchyEvent>()
                               .Count(x => x.Child == i[7]
                                           && x.Parent == i[2]
                                           && x.Change == ChangeType.Removal
                                           && x.Affected == ReflexionSubgraphs.Implementation),
                        Is.EqualTo(1));
            Assert.That(IsUnpropagated(a[9], a[2], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[2].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[9], a[9], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[9].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[1], a[9], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[9].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[9], a[3], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[3].ID} must have been removed from the architecture.");
            Assert.That(IsUnmapped(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Unmapped.");
            Assert.That(changes.Count, Is.EqualTo(9));

            // Now, we add the relationship back.
            ResetEvents();
            graph.AddChildInImplementation(i[7], i[2]);
            Assert.That(changes.OfType<HierarchyEvent>()
                               .Count(x => x.Child == i[7]
                                           && x.Parent == i[2]
                                           && x.Change == ChangeType.Addition
                                           && x.Affected == ReflexionSubgraphs.Implementation),
                        Is.EqualTo(1));
            Assert.That(IsPropagated(a[9], a[2], call), Is.True,
                        $"Edge {a[9].ID} -> {a[2].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[9], a[9], call), Is.True,
                        $"Edge {a[9].ID} -> {a[9].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[9], call), Is.True,
                        $"Edge {a[1].ID} -> {a[9].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[9], a[3], call), Is.True,
                        $"Edge {a[9].ID} -> {a[3].ID} must have been propagated to the architecture.");
            Assert.That(IsDivergent(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Divergent.");
            Assert.That(IsDivergent(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Divergent.");
            Assert.That(IsDivergent(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Divergent.");
            Assert.That(IsImplicitlyAllowed(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state ImplicitlyAllowed.");
            Assert.That(changes.Count, Is.EqualTo(9));
            Assert.That(() => graph.AddChildInImplementation(i[7], i[2]), Throws.TypeOf<NotAnOrphanException>());
            Assert.That(() => graph.AddChildInImplementation(i[2], i[7]), Throws.TypeOf<CyclicHierarchyException>());
        }

        [Test]
        public void TestIncrementalArchHierarchyChange()
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("");
            SetupReflexion();

            // Example taken from Figure 10 of "Incremental Reflexion Analysis" (Koschke, 2011).
            // We set up nodes first:
            Node a1 = NewNode(true, "a1");
            Node a2 = NewNode(true, "a2");
            Node a3 = NewNode(true, "a3");
            Node a_1 = NewNode(true, "a'1");
            Node a_2 = NewNode(true, "a'2");
            Node a_3 = NewNode(true, "a'3");
            Node a_4 = NewNode(true, "a'4");
            Node i1 = NewNode(false, "i1");
            Node i2 = NewNode(false, "i2");
            Node i3 = NewNode(false, "i3");
            Node i4 = NewNode(false, "i4");

            // Then we add the hierarchy:
            a1.AddChild(a_1);
            a2.AddChild(a_2);
            a3.AddChild(a_3);
            a3.AddChild(a_4);

            // Now we setup references:
            AddToGraph(call, a2, a1);
            AddToGraph(call, a2, a3);
            AddToGraph(call, i1, i2);
            AddToGraph(call, i2, i3);
            AddToGraph(call, i2, i4);

            // And finally, we setup the mapping:
            AddToGraph(ReflexionGraph.MapsToType, i1, a_1);
            AddToGraph(ReflexionGraph.MapsToType, i2, a_2);
            AddToGraph(ReflexionGraph.MapsToType, i3, a_3);
            AddToGraph(ReflexionGraph.MapsToType, i4, a_4);

            ResetEvents();
            graph.RunAnalysis();
            Assert.That(IsAbsent(a2, a1, call), Is.True,
                        $"Edge {a2.ID} -> {a1.ID} must have changed to state Absent.");
            Assert.That(IsConvergent(a2, a3, call), Is.True,
                        $"Edge {a2.ID} -> {a3.ID} must have changed to state Convergent.");
            Assert.That(IsDivergent(i1, i2, call), Is.True,
                        $"Edge {i1.ID} -> {i2.ID} must have changed to state Divergent.");
            Assert.That(IsAllowed(i2, i3, call), Is.True,
                        $"Edge {i2.ID} -> {i3.ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i2, i4, call), Is.True,
                        $"Edge {i2.ID} -> {i4.ID} must have changed to state Allowed.");
            AssertEventCountEquals<EdgeChange>(5);
            AssertEventCountEquals<EdgeEvent>(3, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(4, ChangeType.Addition, ReflexionSubgraphs.Mapping);
            AssertEventCountEquals<EdgeEvent>(3, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            Assert.That(changes.Count, Is.EqualTo(15));

            // Now we start testing what we actually want to check: Incremental changes to the arch hierarchy.
            ResetEvents();
            graph.Unparent(a_2);
            Assert.That(IsAbsent(a2, a3, call), Is.True,
                        $"Edge {a2.ID} -> {a3.ID} must have changed to state Absent.");
            Assert.That(IsDivergent(i2, i3, call), Is.True,
                        $"Edge {i2.ID} -> {i3.ID} must have changed to state Divergent.");
            Assert.That(IsDivergent(i2, i4, call), Is.True,
                        $"Edge {i2.ID} -> {i4.ID} must have changed to state Divergent.");
            AssertEventCountEquals<HierarchyEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            Assert.That(changes.Count, Is.EqualTo(4));

            // Quick diversion: Adding an edge from a'2 to a'3 should work, but then adding a'2 as a child to a2 should
            // result in a redundant specified edge.
            ResetEvents();
            graph.AddEdge(a_2, a_3, call);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            Assert.That(() => graph.AddChildInArchitecture(a_2, a2), Throws.TypeOf<RedundantSpecifiedEdgeException>());
            ResetEvents();
            graph.RemoveFromArchitecture(a_2, a_3, call);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture);

            ResetEvents();
            graph.AddChildInArchitecture(a_2, a2);
            Assert.That(IsConvergent(a2, a3, call), Is.True,
                        $"Edge {a2.ID} -> {a3.ID} must have changed to state Convergent.");
            Assert.That(IsAllowed(i2, i3, call), Is.True,
                        $"Edge {i2.ID} -> {i3.ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i2, i4, call), Is.True,
                        $"Edge {i2.ID} -> {i4.ID} must have changed to state Allowed.");
            AssertEventCountEquals<HierarchyEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            Assert.That(changes.Count, Is.EqualTo(4));

            // Now we test some additional error cases.
            Assert.That(() => graph.AddChildInArchitecture(a_2, a2), Throws.TypeOf<NotAnOrphanException>());
            Assert.That(() => graph.AddChildInArchitecture(a2, a_2), Throws.TypeOf<CyclicHierarchyException>());
            Assert.That(() => graph.AddChildInArchitecture(a2, i2), Throws.TypeOf<NotInSubgraphException>());
            Assert.That(() => graph.AddEdge(a_2, a_3, call), Throws.TypeOf<RedundantSpecifiedEdgeException>());
        }

        /// <summary>
        /// Sets up the reflexion graph's mapping as in Figure 8 of "Incremental Reflexion Analysis" (Koschke, 2011).
        /// </summary>
        public void MapIncrementally()
        {
            ResetEvents();
            graph.AddMapsToEdge(i[17], a[6]);
            AssertEventCountEquals<EdgeChange>(0);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping);
            AssertMapped(i[17], a[6]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[16], a[6]);
            AssertEventCountEquals<EdgeChange>(0);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            AssertMapped(i[16], a[6]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[3], a[3]);
            AssertEventCountEquals<EdgeChange>(3);
            Assert.That(IsConvergent(a[3], a[7], call), Is.True,
                        $"Edge {a[3].ID} -> {a[7].ID} must have changed to state Convergent.");
            Assert.That(IsAllowed(i[5], i[17], call), Is.True,
                        $"Edge {i[5].ID} -> {i[17].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[4], i[16], call), Is.True,
                        $"Edge {i[4].ID} -> {i[16].ID} must have changed to state Allowed.");
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[3], a[6], call), Is.True,
                        $"Edge {a[3].ID} -> {a[6].ID} must have been propagated to the architecture.");
            AssertMapped(i[3], a[3]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[15], a[5]);
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsAllowed(i[3], i[15], call), Is.True,
                        $"Edge {i[3].ID} -> {i[15].ID} must have changed to state Allowed.");
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[3], a[5], call), Is.True,
                        $"Edge {a[3].ID} -> {a[5].ID} must have been propagated to the architecture.");
            AssertMapped(i[15], a[5]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[1], a[1]);
            AssertMapped(i[1], a[1]);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[1], call), Is.True,
                        $"Edge {a[1].ID} -> {a[1].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(7);
            Assert.That(IsAllowed(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[12], i[10], call), Is.True,
                        $"Edge {i[12].ID} -> {i[10].ID} must have changed to state Allowed.");
            Assert.That(IsConvergent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Convergent.");
            Assert.That(IsConvergent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Convergent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[14], a[4]);
            AssertMapped(i[14], a[4]);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[4], a[1], call), Is.True,
                        $"Edge {a[4].ID} -> {a[1].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsDivergent(i[14], i[13], call), Is.True,
                        $"Edge {i[14].ID} -> {i[13].ID} must have changed to state Divergent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);

            ResetEvents();
            graph.AddMapsToEdge(i[2], a[9]);
            AssertMapped(i[2], a[9]);
            AssertEventCountEquals<EdgeEvent>(3, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[9], a[3], call), Is.True,
                        $"Edge {a[9].ID} -> {a[3].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[9], call), Is.True,
                        $"Edge {a[1].ID} -> {a[9].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[9], a[9], call), Is.True,
                        $"Edge {a[9].ID} -> {a[9].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Removal, ignorePropagated: false);
            Assert.That(IsUnpropagated(a[1], a[3], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[3].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[1], a[1], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[1].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(7);
            Assert.That(IsDivergent(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Divergent.");
            Assert.That(IsDivergent(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Divergent.");
            Assert.That(IsDivergent(i[12], i[10], call), Is.True,
                        $"Edge {i[12].ID} -> {i[10].ID} must have changed to state Divergent.");
            Assert.That(IsImplicitlyAllowed(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state ImplicitlyAllowed.");
            Assert.That(IsImplicitlyAllowed(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state ImplicitlyAllowed.");
            Assert.That(IsAbsent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Absent.");

            ResetEvents();
            graph.AddMapsToEdge(i[10], a[2]);
            AssertMapped(i[10], a[2]);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Addition, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[1], a[2], call), Is.True,
                        $"Edge {a[1].ID} -> {a[2].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[9], a[2], call), Is.True,
                        $"Edge {a[9].ID} -> {a[2].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeChange>(3);
            Assert.That(IsAllowed(i[12], i[10], call), Is.True,
                        $"Edge {i[12].ID} -> {i[10].ID} must have changed to state Allowed.");
            Assert.That(IsDivergent(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Divergent.");
            Assert.That(IsConvergent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Convergent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ignorePropagated: false);
        }

        [Test]
        public void TestIncrementalMapping()
        {
            //--------------------
            // initial state
            //--------------------
            Assert.That(IsAbsent(a[3], a[7], call), Is.True,
                        $"Edge {a[3].ID} -> {a[7].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[2], a[4], call), Is.True,
                        $"Edge {a[2].ID} -> {a[4].ID} must have changed to state Absent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Mapping);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Implementation);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Implementation);

            MapIncrementally();

            //----------------------
            // incremental unmapping
            //----------------------
            ResetEvents();
            graph.RemoveFromMapping(i[10]);
            AssertUnmapped(i[10], a[2]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsUnpropagated(a[1], a[2], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[2].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[9], a[2], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[2].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(3);
            Assert.That(IsAbsent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Absent.");

            ResetEvents();
            graph.RemoveFromMapping(i[2]);
            AssertUnmapped(i[2], a[9]);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsPropagated(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[1], call), Is.True,
                        $"Edge {a[1].ID} -> {a[1].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<EdgeEvent>(3, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            Assert.That(IsUnpropagated(a[9], a[3], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[3].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[1], a[9], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[9].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[9], a[9], call), Is.True,
                        $"Propagated edge {a[9].ID} -> {a[9].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(7);
            Assert.That(IsConvergent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Convergent.");
            Assert.That(IsConvergent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Convergent.");
            Assert.That(IsAllowed(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Allowed.");
            Assert.That(IsAllowed(i[12], i[10], call), Is.True,
                        $"Edge {i[12].ID} -> {i[10].ID} must have changed to state Allowed.");

            ResetEvents();
            graph.RemoveFromMapping(i[14]);
            AssertUnmapped(i[14], a[4]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsUnpropagated(a[4], a[1], call), Is.True,
                        $"Propagated edge {a[4].ID} -> {a[1].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsUnmapped(i[14], i[13], call), Is.True,
                        $"Edge {i[14].ID} -> {i[13].ID} must have changed to state Unmapped.");

            ResetEvents();
            graph.RemoveFromMapping(i[1]);
            AssertUnmapped(i[1], a[1]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(2, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Mapping, ignorePropagated: true);
            Assert.That(IsUnpropagated(a[1], a[3], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[3].ID} must have been removed from the architecture.");
            Assert.That(IsUnpropagated(a[1], a[1], call), Is.True,
                        $"Propagated edge {a[1].ID} -> {a[1].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(7);
            Assert.That(IsAbsent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Absent.");
            Assert.That(IsUnmapped(i[8], i[6], call), Is.True,
                        $"Edge {i[8].ID} -> {i[6].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[9], i[8], call), Is.True,
                        $"Edge {i[9].ID} -> {i[8].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[9], i[10], call), Is.True,
                        $"Edge {i[9].ID} -> {i[10].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[12], i[9], call), Is.True,
                        $"Edge {i[12].ID} -> {i[9].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[12], i[10], call), Is.True,
                        $"Edge {i[12].ID} -> {i[10].ID} must have changed to state Unmapped.");

            ResetEvents();
            graph.RemoveFromMapping(i[15]);
            AssertUnmapped(i[15], a[5]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ignorePropagated: true);
            Assert.That(IsUnpropagated(a[3], a[5], call), Is.True,
                        $"Propagated edge {a[3].ID} -> {a[5].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(1);
            Assert.That(IsUnmapped(i[3], i[15], call), Is.True,
                        $"Edge {i[3].ID} -> {i[15].ID} must have changed to state Unmapped.");

            ResetEvents();
            graph.RemoveFromMapping(i[3]);
            AssertUnmapped(i[3], a[3]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ignorePropagated: true);
            Assert.That(IsUnpropagated(a[3], a[6], call), Is.True,
                        $"Propagated edge {a[3].ID} -> {a[6].ID} must have been removed from the architecture.");
            AssertEventCountEquals<EdgeChange>(3);
            Assert.That(IsAbsent(a[3], a[7], call), Is.True,
                        $"Edge {a[3].ID} -> {a[7].ID} must have changed to state Absent.");
            Assert.That(IsUnmapped(i[4], i[16], call), Is.True,
                        $"Edge {i[4].ID} -> {i[16].ID} must have changed to state Unmapped.");
            Assert.That(IsUnmapped(i[5], i[17], call), Is.True,
                        $"Edge {i[5].ID} -> {i[17].ID} must have changed to state Unmapped.");

            ResetEvents();
            graph.RemoveFromMapping(i[16]);
            AssertUnmapped(i[16], a[6]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ignorePropagated: true);
            AssertEventCountEquals<EdgeChange>(0);

            ResetEvents();
            graph.RemoveFromMapping(i[17]);
            AssertUnmapped(i[17], a[6]);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ignorePropagated: true);
            AssertEventCountEquals<EdgeChange>(0);
        }

        [Test]
        public void TestIncrementalImplRefChange()
        {
            //--------------------
            // initial state
            //--------------------

            Assert.That(IsAbsent(a[3], a[7], call), Is.True,
                        $"Edge {a[3].ID} -> {a[7].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Absent.");
            Assert.That(IsAbsent(a[2], a[4], call), Is.True,
                        $"Edge {a[2].ID} -> {a[4].ID} must have changed to state Absent.");
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Mapping);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Addition, ReflexionSubgraphs.Implementation);
            AssertEventCountEquals<EdgeEvent>(0, ChangeType.Removal, ReflexionSubgraphs.Implementation);

            ResetEvents();
            graph.RemoveFromImplementation(ie[(14, 13)]);
            AssertEventCountEquals<EdgeEvent>(1, ChangeType.Removal, ReflexionSubgraphs.Implementation);
            Assert.That(changes.Count, Is.EqualTo(1));
        }

        private static IEnumerable<IList<int>> BigIncrementalOrderings()
        {
            IEnumerable<IList<int>> orderings = new[]
            {
                new List<int> { 0, 1, 2, 3, 4, 5, 6 },
                new List<int> { 0, 2, 1, 3, 5, 4, 6 },
                new List<int> { 3, 4, 5, 0, 1, 2, 6 },
                new List<int> { 3, 5, 4, 0, 2, 1, 6 },
                new List<int> { 3, 0, 4, 5, 2, 1, 6 },
            };

            // If 0 and 3 are at the start, the rest can be in any order. Thus, we generate all permutations.
            return orderings.Concat(new[] { 1, 2, 4, 5, 6 }.Permutations().Select(x => new[] { 0, 3 }.Concat(x).ToList()));
        }


        [Test]
        [TestCaseSource(nameof(BigIncrementalOrderings))]
        public void TestBigIncremental(IList<int> order)
        {
            // We want to start with fresh empty graphs (Setup creates filled ones)
            graph = new ReflexionGraph("");
            SetupReflexion();

            // Now we recreate Figure 3 from the paper, but we do it fully incrementally.
            // We want to verify that the order of operations here does not matter, so we'll try multiple
            // orderings. The test is parameterized over the order of the operations for this purpose.

            List<Action> incrementalMethods = new List<Action>
            {
                AddArchNodes, // 0
                AddArchHierarchy, // 1, depends on 0
                AddArchEdges, // 2, depends on 0
                AddImplNodes, // 3
                AddImplHierarchy, // 4, depends on 3
                AddImplEdges, // 5, depends on 3
                AddMapping // 6, depends on 0 and 3
            };
            foreach (int o in order)
            {
                incrementalMethods[o]();
            }

            // Verifying that everything went as it should:
            Debug.Log($"Tested Order: {string.Join(",", order)}\n");
            AssertMapped(i[17], a[6]);
            AssertMapped(i[16], a[6]);
            AssertMapped(i[3], a[3]);
            AssertMapped(i[15], a[5]);
            AssertMapped(i[1], a[1]);
            AssertMapped(i[14], a[4]);
            // Only in Figure 8: AssertMapped(i[2], a[9]);
            AssertMapped(i[10], a[2]);
            Assert.That(IsConvergent(a[3], a[7], call), Is.True,
                        $"Edge {a[3].ID} -> {a[7].ID} must have changed to state Convergent.");
            Assert.That(IsConvergent(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have changed to state Convergent.");
            Assert.That(IsConvergent(a[8], a[8], call), Is.True,
                        $"Edge {a[8].ID} -> {a[8].ID} must have changed to state Convergent.");
            Assert.That(IsAbsent(a[2], a[4], call), Is.True,
                        $"Edge {a[2].ID} -> {a[4].ID} must have changed to state Absent.");
            Assert.That(IsDivergent(i[14], i[13], call), Is.True,
                        $"Edge {i[14].ID} -> {i[13].ID} must have changed to state Divergent.");
            Assert.That(IsPropagated(a[3], a[5], call), Is.True,
                        $"Edge {a[3].ID} -> {a[5].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[3], a[6], call), Is.True,
                        $"Edge {a[3].ID} -> {a[6].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[3], call), Is.True,
                        $"Edge {a[1].ID} -> {a[3].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[1], call), Is.True,
                        $"Edge {a[1].ID} -> {a[1].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[1], a[2], call), Is.True,
                        $"Edge {a[1].ID} -> {a[2].ID} must have been propagated to the architecture.");
            Assert.That(IsPropagated(a[4], a[1], call), Is.True,
                        $"Edge {a[4].ID} -> {a[1].ID} must have been propagated to the architecture.");
            AssertEventCountEquals<HierarchyEvent>(4, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            AssertEventCountEquals<HierarchyEvent>(12, ChangeType.Addition, ReflexionSubgraphs.Implementation);
            AssertEventCountEquals<NodeEvent>(9, ChangeType.Addition, ReflexionSubgraphs.Architecture);
            AssertEventCountEquals<NodeEvent>(17, ChangeType.Addition, ReflexionSubgraphs.Implementation);
            // Technically 7 propagated edges, but it's actually 6 where one has a counter of 2.
            // (Plus 4 other added architecture edges.)
            AssertEventCountEquals<EdgeEvent>(10, ChangeType.Addition, ReflexionSubgraphs.Architecture, ignorePropagated: false);
            AssertEventCountEquals<EdgeEvent>(9, ChangeType.Addition, ReflexionSubgraphs.Implementation);
        }

        #region Recreating Figure 3

        private void AddMapping()
        {
            graph.AddMapsToEdge(i[17], a[6]);
            graph.AddMapsToEdge(i[16], a[6]);
            graph.AddMapsToEdge(i[3], a[3]);
            graph.AddMapsToEdge(i[15], a[5]);
            graph.AddMapsToEdge(i[1], a[1]);
            graph.AddMapsToEdge(i[14], a[4]);
            // Only in Figure 8: reflexion.Add(i[2], a[9]);
            graph.AddMapsToEdge(i[10], a[2]);
        }

        private void AddImplEdges()
        {
            (int, int)[] implEdgesFromTo =
            {
                (3, 15), (4, 16), (5, 17), (8, 6), (9, 8), (9, 10), (12, 10), (12, 9), (14, 13)
            };
            ie = implEdgesFromTo.ToDictionary(x => x, x => graph.AddToImplementation(i[x.Item1], i[x.Item2], call));
        }

        private void AddImplHierarchy()
        {
            graph.AddChildInImplementation(i[2], i[1]);
            graph.AddChildInImplementation(i[11], i[1]);

            graph.AddChildInImplementation(i[3], i[2]);
            graph.AddChildInImplementation(i[7], i[2]);

            graph.AddChildInImplementation(i[4], i[3]);
            graph.AddChildInImplementation(i[5], i[3]);
            graph.AddChildInImplementation(i[6], i[3]);

            graph.AddChildInImplementation(i[8], i[7]);
            graph.AddChildInImplementation(i[9], i[7]);
            graph.AddChildInImplementation(i[10], i[7]);

            graph.AddChildInImplementation(i[12], i[11]);
            graph.AddChildInImplementation(i[13], i[11]);
        }

        private void AddImplNodes()
        {
            i = new Dictionary<int, Node>();
            for (int j = 1; j <= 17; j++)
            {
                i[j] = new Node
                {
                    ID = "i" + j,
                    SourceName = "i" + j,
                    Type = "Component"
                };
                graph.AddToImplementation(i[j]);
            }
        }

        private void AddArchEdges()
        {
            (int, int)[] archEdgesFromTo =
            {
                (3, 7), (1, 3), (8, 8), (2, 4)
            };
            ae = archEdgesFromTo.ToDictionary(x => x, x => graph.AddToArchitecture(a[x.Item1], a[x.Item2], call));
        }

        private void AddArchHierarchy()
        {
            graph.AddChildInArchitecture(a[6], a[7]);
            graph.AddChildInArchitecture(a[5], a[7]);
            graph.AddChildInArchitecture(a[1], a[8]);
            graph.AddChildInArchitecture(a[2], a[8]);
        }

        private void AddArchNodes()
        {
            a = new Dictionary<int, Node>();
            for (int j = 1; j <= 9; j++)
            {
                a[j] = new Node
                {
                    ID = "a" + j,
                    SourceName = "a" + j,
                    Type = "Component"
                };
                graph.AddToArchitecture(a[j]);
            }
        }

        #endregion
    }

    // TODO: Test redundant specified edge in Add and AddChildInArchitecture (incoming and outgoing!)
    // TODO: More complex UnparentInArchitecture tests, with IncomingCross and Inner
    // TODO: Test {AddTo,DeleteFrom}{Architecture,Implementation}(Node)
    // TODO: Test Delete(Edge)
    // TODO: Check error cases
}
