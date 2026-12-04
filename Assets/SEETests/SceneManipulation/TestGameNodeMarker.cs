using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SEE.Game;
using UnityEngine;

namespace SEE.SceneManipulation
{
    /// <summary>
    /// Tests for <see cref="GameNodeMarker"/>.
    /// </summary>
    internal class TestGameNodeMarker
    {
        /// <summary>
        /// Tolerance for comparing floating-point coordinates.
        /// </summary>
        private const float tolerance = 0.0001f;

        /// <summary>
        /// The game objects created by a test, destroyed in <see cref="TearDown"/>.
        /// </summary>
        private readonly List<GameObject> created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in created)
            {
                if (gameObject != null)
                {
                    Object.DestroyImmediate(gameObject);
                }
            }
            created.Clear();
        }

        [Test]
        public void TestMarkAndUnmark()
        {
            GameObject node = NewBlock(Vector3.zero, Vector3.one);

            Assert.That(GameNodeMarker.IsMarked(node), Is.False);
            GameNodeMarker.Mark(node);
            Assert.That(GameNodeMarker.IsMarked(node), Is.True);
            GameNodeMarker.Unmark(node);
            Assert.That(GameNodeMarker.IsMarked(node), Is.False);
            Assert.That(node.transform.childCount, Is.EqualTo(0));
        }

        [Test]
        public void TestSetMarkedIsIdempotent()
        {
            GameObject node = NewBlock(Vector3.zero, Vector3.one);

            GameNodeMarker.SetMarked(node, true);
            GameNodeMarker.SetMarked(node, true);
            Assert.That(node.transform.childCount, Is.EqualTo(1));

            GameNodeMarker.SetMarked(node, false);
            GameNodeMarker.SetMarked(node, false);
            Assert.That(GameNodeMarker.IsMarked(node), Is.False);
        }

        [Test]
        public void TestSphereSizeAndPosition()
        {
            // Width 4, height 2, depth 3: the diameter must be 3 (the minimum of width and depth).
            GameObject node = NewBlock(new Vector3(1, 1, 1), new Vector3(4, 2, 3));

            GameNodeMarker.Mark(node);

            Transform sphere = Sphere(node);
            AssertNearlyEqual(sphere.lossyScale, new Vector3(3, 3, 3));
            // Roof at y = 1 + 2/2 = 2; the sphere's center is one radius (1.5) above it.
            AssertNearlyEqual(sphere.position, new Vector3(1, 3.5f, 1));
        }

        [Test]
        public void TestSphereStaysRoundUnderNonUniformParent()
        {
            GameObject city = NewBlock(Vector3.zero, new Vector3(2, 1, 0.5f));
            GameObject node = NewBlock(new Vector3(0, 1, 0), new Vector3(1, 1, 1));
            node.transform.SetParent(city.transform, worldPositionStays: true);
            Physics.SyncTransforms();

            GameNodeMarker.Mark(node);

            AssertNearlyEqual(Sphere(node).lossyScale, Vector3.one);
        }

        [Test]
        public void TestInnerNodeSphereIsAboveChildrenButIgnoresTheirSpheres()
        {
            GameObject parent = NewBlock(Vector3.zero, new Vector3(4, 1, 4));
            // The child stands on the parent: its roof is at y = 0.5 + 2 = 2.5.
            GameObject child = NewBlock(new Vector3(0, 1.5f, 0), new Vector3(1, 2, 1));
            child.transform.SetParent(parent.transform, worldPositionStays: true);
            Physics.SyncTransforms();

            GameNodeMarker.Mark(child);
            GameNodeMarker.Mark(parent);

            // The parent's sphere (diameter 4) must touch the child's roof, not the child's sphere.
            AssertNearlyEqual(Sphere(parent).position, new Vector3(0, 2.5f + 2, 0));
        }

        /// <summary>
        /// Creates a cube with the given world-space <paramref name="position"/> and
        /// <paramref name="scale"/>, standing in for a game node.
        /// </summary>
        /// <param name="position">World-space center of the cube.</param>
        /// <param name="scale">World-space size of the cube.</param>
        /// <returns>The new cube.</returns>
        private GameObject NewBlock(Vector3 position, Vector3 scale)
        {
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.transform.position = position;
            block.transform.localScale = scale;
            created.Add(block);
            Physics.SyncTransforms();
            return block;
        }

        /// <summary>
        /// Returns the marking sphere of <paramref name="node"/>.
        /// </summary>
        /// <param name="node">A marked node.</param>
        /// <returns>The marking sphere.</returns>
        private static Transform Sphere(GameObject node)
        {
            return node.transform.Cast<Transform>().Single(child => child.CompareTag(Tags.Decoration));
        }

        /// <summary>
        /// Asserts that <paramref name="actual"/> equals <paramref name="expected"/> within <see cref="tolerance"/>.
        /// </summary>
        /// <param name="actual">The actual vector.</param>
        /// <param name="expected">The expected vector.</param>
        private static void AssertNearlyEqual(Vector3 actual, Vector3 expected)
        {
            Assert.That(actual.x, Is.EqualTo(expected.x).Within(tolerance), "x");
            Assert.That(actual.y, Is.EqualTo(expected.y).Within(tolerance), "y");
            Assert.That(actual.z, Is.EqualTo(expected.z).Within(tolerance), "z");
        }
    }
}
