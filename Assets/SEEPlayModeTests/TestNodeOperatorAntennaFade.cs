using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using NUnit.Framework;
using SEE.Factories;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Game.Operator
{
    /// <summary>
    /// Tests that the antenna of a game node fades along with the game node
    /// (see <see cref="NodeOperator.AntennaRenderers"/> and <see cref="NodeOperator.FadeAntenna"/>).
    /// </summary>
    internal class TestNodeOperatorAntennaFade
    {
        /// <summary>
        /// Color of the first antenna segment.
        /// </summary>
        private static readonly Color firstSegmentColor = new(0.9f, 0.1f, 0.2f, 1f);

        /// <summary>
        /// Color of the second antenna segment.
        /// </summary>
        private static readonly Color secondSegmentColor = new(0.1f, 0.6f, 0.3f, 1f);

        /// <summary>
        /// Tolerance for comparing color channels.
        /// </summary>
        private const float tolerance = 0.001f;

        /// <summary>
        /// Game objects created by a test and destroyed during teardown.
        /// </summary>
        private readonly List<GameObject> createdObjects = new();

        /// <summary>
        /// Original value of <see cref="DOTween.defaultAutoPlay"/>.
        /// </summary>
        private AutoPlay previousAutoPlay;

        /// <summary>
        /// Initializes DOTween such that tweens run only when they are played explicitly,
        /// as in <see cref="NodeOperator"/>.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            DOTween.Init();
            previousAutoPlay = DOTween.defaultAutoPlay;
            DOTween.defaultAutoPlay = AutoPlay.None;
        }

        /// <summary>
        /// Kills all tweens and destroys all game objects created by a test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            DOTween.KillAll();
            foreach (GameObject gameObject in createdObjects.Where(gameObject => gameObject != null))
            {
                Object.Destroy(gameObject);
            }
            createdObjects.Clear();
            DOTween.defaultAutoPlay = previousAutoPlay;
        }

        /// <summary>
        /// All segments of the antenna of a game node are found, but not the game node itself.
        /// </summary>
        [Test]
        public void TestAntennaRenderersFindsAllSegments()
        {
            GameObject gameNode = NewGameNode("Node");
            List<Renderer> segments = AddAntenna(gameNode, firstSegmentColor, secondSegmentColor);

            List<Renderer> found = NodeOperator.AntennaRenderers(gameNode).ToList();

            Assert.That(found, Is.EquivalentTo(segments));
            Assert.That(found, Does.Not.Contain(gameNode.GetComponent<Renderer>()));
        }

        /// <summary>
        /// The antenna of a nested game node and other decorations (e.g., markers)
        /// are not part of the antenna of the parent game node.
        /// </summary>
        [Test]
        public void TestAntennaRenderersExcludesChildNodesAndOtherDecorations()
        {
            GameObject parent = NewGameNode("Parent");
            List<Renderer> parentSegments = AddAntenna(parent, firstSegmentColor);

            GameObject child = NewGameNode("Child");
            child.transform.SetParent(parent.transform);
            List<Renderer> childSegments = AddAntenna(child, secondSegmentColor);

            GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = "CHANGED_NODE";
            marker.tag = Tags.Decoration;
            marker.transform.SetParent(parent.transform);

            List<Renderer> found = NodeOperator.AntennaRenderers(parent).ToList();

            Assert.That(found, Is.EquivalentTo(parentSegments));
            Assert.That(found.Intersect(childSegments), Is.Empty);
            Assert.That(found, Does.Not.Contain(marker.GetComponent<Renderer>()));
            Assert.That(NodeOperator.AntennaRenderers(child).ToList(), Is.EquivalentTo(childSegments));
        }

        /// <summary>
        /// A game node without an antenna yields no renderers and no tweens.
        /// </summary>
        [Test]
        public void TestNoAntenna()
        {
            GameObject gameNode = NewGameNode("Node");

            Assert.That(NodeOperator.AntennaRenderers(gameNode), Is.Empty);
            Assert.That(NodeOperator.FadeAntenna(gameNode, 0.2f, 0), Is.Empty);
        }

        /// <summary>
        /// Fading changes only the alpha value of the antenna segments; their colors are kept.
        /// Fading back to 1 restores full opacity.
        /// </summary>
        [Test]
        public void TestFadeKeepsColorsAndRestoresAlpha()
        {
            GameObject gameNode = NewGameNode("Node");
            List<Renderer> segments = AddAntenna(gameNode, firstSegmentColor, secondSegmentColor);

            Complete(NodeOperator.FadeAntenna(gameNode, 0.2f, 1f));
            AssertColor(segments[0], firstSegmentColor, 0.2f);
            AssertColor(segments[1], secondSegmentColor, 0.2f);

            Complete(NodeOperator.FadeAntenna(gameNode, 1f, 1f));
            AssertColor(segments[0], firstSegmentColor, 1f);
            AssertColor(segments[1], secondSegmentColor, 1f);
        }

        /// <summary>
        /// Fading the antenna of one game node does not change a material that is shared
        /// with the antenna of another game node.
        /// </summary>
        [Test]
        public void TestFadeDoesNotChangeSharedMaterial()
        {
            Material shared = NewMaterial(firstSegmentColor);

            GameObject dimmed = NewGameNode("Dimmed");
            Renderer dimmedSegment = AddAntenna(dimmed, firstSegmentColor)[0];
            dimmedSegment.sharedMaterial = shared;

            GameObject kept = NewGameNode("Kept");
            Renderer keptSegment = AddAntenna(kept, firstSegmentColor)[0];
            keptSegment.sharedMaterial = shared;

            Complete(NodeOperator.FadeAntenna(dimmed, 0.2f, 1f));

            AssertColor(dimmedSegment, firstSegmentColor, 0.2f);
            Assert.That(shared.color.a, Is.EqualTo(1f).Within(tolerance));
            Assert.That(keptSegment.sharedMaterial.color.a, Is.EqualTo(1f).Within(tolerance));
        }

        /// <summary>
        /// Interrupting a running fade by a reset (as <see cref="NodeOperator"/> does when a
        /// new color animation starts) leaves the antenna fully opaque, not partially faded.
        /// </summary>
        /// <returns>Waits for the animations.</returns>
        [UnityTest]
        public IEnumerator TestResetInterruptingFade()
        {
            GameObject gameNode = NewGameNode("Node");
            List<Renderer> segments = AddAntenna(gameNode, firstSegmentColor, secondSegmentColor);

            List<Tween> dimming = NodeOperator.FadeAntenna(gameNode, 0.2f, 1f).ToList();
            yield return null;
            yield return null;

            // A new animation of the same operation kills the running tweens first.
            dimming.ForEach(tween => tween.Kill());
            NodeOperator.FadeAntenna(gameNode, 1f, 0.1f);

            yield return new WaitForSeconds(0.3f);

            AssertColor(segments[0], firstSegmentColor, 1f);
            AssertColor(segments[1], secondSegmentColor, 1f);
        }

        #region Helpers

        /// <summary>
        /// Creates a new game node (a cube tagged <see cref="Tags.Node"/>).
        /// </summary>
        /// <param name="name">Name of the game node.</param>
        /// <returns>The new game node.</returns>
        private GameObject NewGameNode(string name)
        {
            GameObject gameNode = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gameNode.name = name;
            gameNode.tag = Tags.Node;
            createdObjects.Add(gameNode);
            return gameNode;
        }

        /// <summary>
        /// Adds an antenna to <paramref name="gameNode"/> with the same structure that
        /// <see cref="AntennaFactory.AddAntenna"/> creates: an empty game object
        /// tagged <see cref="Tags.Decoration"/> holding one cylinder per segment.
        /// </summary>
        /// <param name="gameNode">The game node to be decorated.</param>
        /// <param name="colors">The colors of the segments, one per segment.</param>
        /// <returns>The renderers of the new segments.</returns>
        private List<Renderer> AddAntenna(GameObject gameNode, params Color[] colors)
        {
            GameObject antenna = new(AntennaFactory.AntennaGameObjectName)
            {
                tag = Tags.Decoration
            };
            antenna.transform.SetParent(gameNode.transform);

            List<Renderer> result = new();
            foreach (Color color in colors)
            {
                GameObject segment = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                segment.tag = Tags.Decoration;
                segment.transform.SetParent(antenna.transform);
                Renderer renderer = segment.GetComponent<Renderer>();
                renderer.sharedMaterial = NewMaterial(color);
                result.Add(renderer);
            }
            return result;
        }

        /// <summary>
        /// Returns a new material of the kind used for antenna segments.
        /// </summary>
        /// <param name="color">The color of the material.</param>
        /// <returns>The new material.</returns>
        private static Material NewMaterial(Color color)
        {
            return MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, color);
        }

        /// <summary>
        /// Completes all <paramref name="tweens"/> immediately.
        /// </summary>
        /// <param name="tweens">The tweens to complete.</param>
        private static void Complete(IEnumerable<Tween> tweens)
        {
            foreach (Tween tween in tweens)
            {
                tween.Complete();
            }
        }

        /// <summary>
        /// Asserts that the material of <paramref name="segment"/> has the red, green and blue
        /// values of <paramref name="expectedColor"/> and the <paramref name="expectedAlpha"/>.
        /// </summary>
        /// <param name="segment">The antenna segment to check.</param>
        /// <param name="expectedColor">The expected color; its alpha is ignored.</param>
        /// <param name="expectedAlpha">The expected alpha value.</param>
        private static void AssertColor(Renderer segment, Color expectedColor, float expectedAlpha)
        {
            Color actual = segment.material.color;
            Assert.That(actual.r, Is.EqualTo(expectedColor.r).Within(tolerance), "red");
            Assert.That(actual.g, Is.EqualTo(expectedColor.g).Within(tolerance), "green");
            Assert.That(actual.b, Is.EqualTo(expectedColor.b).Within(tolerance), "blue");
            Assert.That(actual.a, Is.EqualTo(expectedAlpha).Within(tolerance), "alpha");
        }

        #endregion
    }
}
