using System.Collections;
using System.Collections.Generic;
using HighlightPlus;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.Components.GameEdges;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.CityRendering;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.UI;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Tests of <see cref="AgentCityEffects"/> in a small code city: a root node with two
    /// children A and B and one drawn edge from A to B. The edge is hidden at the start,
    /// as SEE hides edges when they are shown only on hover.
    /// </summary>
    internal class TestAgentCityEffects : TestUI
    {
        /// <summary>
        /// Duration of the city's animations in seconds. It must be greater than zero,
        /// because hiding an edge on reset is animated, and the effects must also work
        /// while that animation is still running.
        /// </summary>
        private const float animationSeconds = 0.3f;

        /// <summary>
        /// How long the tests wait for the animations to end, in seconds.
        /// </summary>
        private const float settleSeconds = 4 * animationSeconds;

        /// <summary>
        /// Below this value of <see cref="SEESpline.VisibleSegmentEnd"/>, the edge counts as hidden.
        /// </summary>
        private const float hiddenThreshold = 0.01f;

        /// <summary>
        /// Below this value of <see cref="HighlightEffect.glow"/>, an element counts as not
        /// glowing; above 1 minus this value, as fully glowing.
        /// </summary>
        private const float glowThreshold = 0.01f;

        /// <summary>
        /// The glow color SEE has given an element before the effects. It differs from SEE's
        /// default yellow and from the colors of <see cref="AgentCityEffects"/>, so a test
        /// can tell whether the color was restored.
        /// </summary>
        private static readonly Color seeGlowColor = Color.red;

        /// <summary>
        /// At most this many frames are waited for the city to create the edge meshes.
        /// </summary>
        private const int maxSetupFrames = 100;

        /// <summary>
        /// Game objects created by a test, destroyed during teardown.
        /// </summary>
        private readonly List<GameObject> createdObjects = new();

        /// <summary>
        /// The effects under test; not the instance created when the game starts, so the
        /// test's settings do not change it.
        /// </summary>
        private AgentCityEffects effects;

        /// <summary>
        /// Source of the edge; the node whose neighbors are shown.
        /// </summary>
        private GameObject sourceNode;

        /// <summary>
        /// Target of the edge; the neighbor shown by <see cref="AgentCityEffects.ShowNeighbors"/>.
        /// </summary>
        private GameObject targetNode;

        /// <summary>
        /// The spline of the game edge from A to B.
        /// </summary>
        private SEESpline edgeSpline;

        /// <summary>
        /// Builds the code city and the effects. The edge is hidden afterwards.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnitySetUp]
        public IEnumerator SetUpCity()
        {
            const string nodeType = "Class";
            const string edgeType = "Call";

            GameObject cityObject = new("Test City") { tag = Tags.CodeCity };
            createdObjects.Add(cityObject);
            SEECity city = cityObject.AddComponent<SEECity>();

            VisualNodeAttributes visualNodeAttributes = new();
            visualNodeAttributes.ColorProperty.TypeColor = Color.magenta;
            city.NodeTypes[nodeType] = visualNodeAttributes;

            city.BaseAnimationDuration = animationSeconds;
            // Edges are shown only on hover and are built up, so the city hides the edge
            // once its mesh is created.
            city.EdgeLayoutSettings.ShowEdges = ShowEdgeStrategy.OnHoverOnly;
            city.EdgeLayoutSettings.AnimationKind = EdgeAnimationKind.Buildup;
            // Let SEECity.Start run while the city is still empty; it logs only a warning then.
            yield return null;

            Graph graph = new("", "TestGraph");
            Node root = NewNode(graph, "Root", Graph.RootType);
            Node source = NewNode(graph, "Source", nodeType);
            Node target = NewNode(graph, "Target", nodeType);
            root.AddChild(source);
            root.AddChild(target);
            Edge edge = graph.AddEdge(source, target, edgeType);
            graph.FinalizeNodeHierarchy();

            GraphRenderer renderer = new(city, graph);

            // Draw the root node at the origin and the children to the left and right of it, so the edge is visible.
            GameObject rootNode = DrawNode(renderer, root, cityObject.transform, Vector3.zero, new Vector3(1f, 0.0001f, 1f));
            Assert.That(rootNode, Is.Not.Null);
            sourceNode = DrawNode(renderer, source, rootNode.transform, new Vector3(-0.25f, 0, 0), new Vector3(0.25f, 0.25f, 0.25f));
            targetNode = DrawNode(renderer, target, rootNode.transform, new Vector3(0.25f, 0, 0), new Vector3(0.25f, 0.25f, 0.25f));

            // Draw the edge from source to target, and remember its spline for later assertions.
            GameObject edgeObject = renderer.DrawEdge(edge, sourceNode, targetNode);
            createdObjects.Add(edgeObject);
            edgeSpline = edgeObject.GetComponent<SEESpline>();
            Assert.That(edgeSpline, Is.Not.Null);

            Portal.SetInfinitePortal(rootNode);
            city.ConvertEdgeLinesToMeshes(graph);
            // The city shows or hides its edges once all edge meshes are created, which takes
            // some frames. Wait until then, so the city does not change the edge during a test.
            // This handler is called after the city's own handler.
            bool edgesDone = false;
            cityObject.GetComponent<EdgeMeshScheduler>().OnInitialEdgesDone += () => edgesDone = true;
            for (int frame = 0; !edgesDone && frame < maxSetupFrames; frame++)
            {
                yield return null;
            }
            Assert.That(edgesDone, Is.True, "The edge meshes must be created.");
            Assert.That(edgeSpline.VisibleSegmentEnd, Is.LessThan(hiddenThreshold), "Edge must be hidden at the start.");

            GameObject effectsObject = new("Agent Effects Under Test");
            createdObjects.Add(effectsObject);
            effects = effectsObject.AddComponent<AgentCityEffects>();
            effects.MoveCameraOnFocus = false;
            effects.AnimationFactor = 1;
            yield return null;
        }

        /// <summary>
        /// Pauses the execution. Can be used for debugging.
        /// </summary>
        /// <returns></returns>
        private IEnumerator Pause()
        {
            Debug.Log("The editor is paused so the scene can be inspected. Press Play (or Step via Ctrl+Alt+P: "
                + "advances one frame at a time, so you can watch an animation frame by frame) to continue the test.\n");
            // Pauses the Editor so the scene can be inspected; press Play (or Step) to continue.
            Debug.Break();
            yield return null;
        }

        /// <summary>
        /// Resets the effects and destroys the city, also after a failed assertion.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTearDown]
        public IEnumerator TearDownCity()
        {
            if (effects != null)
            {
                effects.ResetEffects();
            }
            for (int i = createdObjects.Count - 1; i >= 0; i--)
            {
                GameObject createdObject = createdObjects[i];
                if (createdObject != null)
                {
                    if (createdObject.IsNode() || createdObject.IsEdge())
                    {
                        GraphElementIDMap.Remove(createdObject);
                    }
                    Object.Destroy(createdObject);
                }
            }
            createdObjects.Clear();
            effects = null;
            sourceNode = null;
            targetNode = null;
            edgeSpline = null;
            yield return null;
        }

        /// <summary>
        /// Showing the neighbors once draws the hidden edge, and resetting hides it again.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetHidesEdgeRevealedOnce()
        {
            Assert.That(effects.ShowNeighbors(sourceNode.name).CallSucceeded, Is.True);
            yield return new WaitForSeconds(settleSeconds);
            Assert.That(edgeSpline.VisibleSegmentEnd, Is.GreaterThan(1 - hiddenThreshold), "ShowNeighbors must draw the edge.");

            effects.ResetEffects();
            yield return new WaitForSeconds(settleSeconds);

            //yield return Pause();

            Assert.That(edgeSpline.VisibleSegmentEnd, Is.LessThan(hiddenThreshold),
                        "The edge was hidden before the effect, so reset must hide it again.");
        }

        /// <summary>
        /// Showing the neighbors of the same node twice in a row draws the hidden edge, and
        /// resetting must still hide it again. The second call resets the first effect, which
        /// starts hiding the edge with an animation; the edge must not count as visible
        /// before the effects just because that animation has not finished yet.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetHidesEdgeRevealedTwice()
        {
            Assert.That(effects.ShowNeighbors(sourceNode.name).CallSucceeded, Is.True);
            yield return new WaitForSeconds(settleSeconds);
            Assert.That(effects.ShowNeighbors(sourceNode.name).CallSucceeded, Is.True);
            yield return new WaitForSeconds(settleSeconds);
            Assert.That(edgeSpline.VisibleSegmentEnd, Is.GreaterThan(1 - hiddenThreshold), "ShowNeighbors must draw the edge.");

            effects.ResetEffects();
            yield return new WaitForSeconds(settleSeconds);

            Assert.That(edgeSpline.VisibleSegmentEnd, Is.LessThan(hiddenThreshold),
                        "The edge was hidden before the effects, so reset must hide it again.");
        }

        /// <summary>
        /// The node whose neighbors are shown already glows in SEE's own color before the
        /// effect (e.g. because the user selected it). Resetting must leave it glowing in
        /// that color, not turn its glow off or make it yellow.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetKeepsGlowOfShownNode()
        {
            yield return ResetKeepsGlow(sourceNode, () => effects.ShowNeighbors(sourceNode.name));
        }

        /// <summary>
        /// A neighbor already glows in SEE's own color before its neighborhood is shown.
        /// Resetting must leave it glowing in that color.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetKeepsGlowOfNeighbor()
        {
            yield return ResetKeepsGlow(targetNode, () => effects.ShowNeighbors(sourceNode.name));
        }

        /// <summary>
        /// A node highlighted together with others already glows in SEE's own color before.
        /// Resetting must leave it glowing in that color.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetKeepsGlowOfHighlightedNode()
        {
            yield return ResetKeepsGlow(sourceNode, () => effects.Highlight(new[] { sourceNode.name, targetNode.name }));
        }

        /// <summary>
        /// An edge is shown and glows in SEE's own color before the effect (e.g. because
        /// the user selected one of its nodes). Resetting must leave it glowing in that color.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetKeepsGlowOfEdge()
        {
            edgeSpline.gameObject.EdgeOperator().Construct(0);
            yield return ResetKeepsGlow(edgeSpline.gameObject, () => effects.ShowNeighbors(sourceNode.name));
        }

        /// <summary>
        /// A node that does not glow before the effect must not glow after resetting, and
        /// keep its glow color. This guards against keeping every glow on.
        /// </summary>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResetRemovesGlowAddedByEffect()
        {
            HighlightEffect highlight = sourceNode.NodeOperator().GetComponent<HighlightEffect>();
            Assert.That(highlight, Is.Not.Null);
            Assert.That(highlight.glow, Is.LessThan(glowThreshold), "The node must not glow before the effect.");
            Color colorBefore = highlight.glowHQColor;

            Assert.That(effects.ShowNeighbors(sourceNode.name).CallSucceeded, Is.True);
            yield return new WaitForSeconds(settleSeconds);
            Assert.That(highlight.glow, Is.GreaterThan(1 - glowThreshold), "ShowNeighbors must make the node glow.");

            effects.ResetEffects();
            yield return new WaitForSeconds(settleSeconds);

            Assert.That(highlight.glow, Is.LessThan(glowThreshold), "The node did not glow before the effect.");
            Assert.That(highlight.glowHQColor, Is.EqualTo(colorBefore), "The glow color must be restored.");
        }

        /// <summary>
        /// Makes <paramref name="element"/> glow in <see cref="seeGlowColor"/> the way SEE
        /// does, runs <paramref name="effect"/> and resets it. Asserts that the effect changed
        /// the glow color and that the reset restores the glow and its color.
        /// </summary>
        /// <param name="element">The game node or edge that glows before the effect.</param>
        /// <param name="effect">Runs the effect; it must affect <paramref name="element"/>.</param>
        /// <returns>Enumerator for the Unity Test Runner.</returns>
        private IEnumerator ResetKeepsGlow(GameObject element, System.Func<AgentCityEffects.EffectResult> effect)
        {
            element.Operator().GlowIn(0);
            HighlightEffect highlight = element.GetComponent<HighlightEffect>();
            Assert.That(highlight, Is.Not.Null);
            highlight.SetGlowColor(seeGlowColor);
            Assert.That(highlight.glow, Is.GreaterThan(1 - glowThreshold), "The element must glow before the effect.");

            Assert.That(effect().CallSucceeded, Is.True);
            yield return new WaitForSeconds(settleSeconds);
            Assert.That(highlight.glowHQColor, Is.Not.EqualTo(seeGlowColor), "The effect must change the glow color.");

            effects.ResetEffects();
            yield return new WaitForSeconds(settleSeconds);

            Assert.That(highlight.glow, Is.GreaterThan(1 - glowThreshold), "The element glowed before the effect, so it must glow after reset.");
            Assert.That(highlight.glowHQColor, Is.EqualTo(seeGlowColor), "The glow color SEE had set must be restored.");
        }

        /// <summary>
        /// Adds a new node to <paramref name="graph"/>.
        /// </summary>
        /// <param name="graph">The graph to add the node to.</param>
        /// <param name="id">ID of the node, also used as its source name.</param>
        /// <param name="type">Type of the node.</param>
        /// <returns>The new node.</returns>
        private static Node NewNode(Graph graph, string id, string type)
        {
            Node node = new() { ID = id, SourceName = id, Type = type };
            graph.AddNode(node);
            return node;
        }

        /// <summary>
        /// Draws <paramref name="node"/> as a child of <paramref name="parent"/> at
        /// <paramref name="position"/> and remembers it for teardown. The new game
        /// node will be put onto roof of <paramref name="parent"/>.
        /// </summary>
        /// <param name="renderer">The renderer of the test city.</param>
        /// <param name="node">The node to draw.</param>
        /// <param name="parent">The parent of the new game node.</param>
        /// <param name="position">World position of the new game node. The y coordinate will be ignored.</param>
        /// <param name="worldScale">The scale of the new game node in world space.</param>
        /// <returns>The new game node.</returns>
        private GameObject DrawNode(GraphRenderer renderer, Node node, Transform parent, Vector3 position, Vector3 worldScale)
        {
            GameObject gameNode = renderer.DrawNode(node);
            createdObjects.Add(gameNode);
            gameNode.transform.localScale = worldScale;
            // Put the new node onto the roof of the parent node, so it is not hidden by the parent.
            position.y = parent.position.y + parent.lossyScale.y / 2.0f + worldScale.y / 2.0f + 0.001f; // Avoid z-fighting with the parent node.
            gameNode.transform.position = position;
            gameNode.transform.SetParent(parent);
            return gameNode;
        }
    }
}
