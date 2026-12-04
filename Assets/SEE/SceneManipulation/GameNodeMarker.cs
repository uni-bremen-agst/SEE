using System;
using SEE.Extensions;
using SEE.Factories;
using SEE.Game;
using SEE.Utils;
using UnityEngine;

namespace SEE.SceneManipulation
{
    /// <summary>
    /// Marks game nodes by a sphere above their roof and removes such marks again.
    /// This is the shared implementation for the local <see cref="Controls.ReversibleActions.MarkAction"/>
    /// and the remote <see cref="Net.Actions.GraphElement.MarkNetAction"/>.
    /// <para>
    /// The sphere is an immediate child of the marked game node. Like other decorations
    /// of a game node (e.g., antennas), it is tagged by <see cref="Tags.Decoration"/>
    /// and recognized by its name <see cref="sphereName"/>.
    /// </para>
    /// </summary>
    public static class GameNodeMarker
    {
        /// <summary>
        /// The name of the sphere marking a game node.
        /// </summary>
        private const string sphereName = "Marking Sphere";

        /// <summary>
        /// The color of the sphere marking a game node.
        /// </summary>
        private static readonly Color sphereColor = Color.cyan;

        /// <summary>
        /// Returns true if <paramref name="gameNode"/> is currently marked.
        /// </summary>
        /// <param name="gameNode">The game node to be checked.</param>
        /// <returns>True if <paramref name="gameNode"/> is marked.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameNode"/> is null.</exception>
        public static bool IsMarked(GameObject gameNode)
        {
            return FindSphere(gameNode) != null;
        }

        /// <summary>
        /// Marks <paramref name="gameNode"/> if <paramref name="mark"/> is true; otherwise
        /// removes its mark. Nothing happens if <paramref name="gameNode"/> is already in
        /// the requested state.
        /// </summary>
        /// <param name="gameNode">The game node to be marked or unmarked.</param>
        /// <param name="mark">Whether <paramref name="gameNode"/> should be marked.</param>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameNode"/> is null.</exception>
        public static void SetMarked(GameObject gameNode, bool mark)
        {
            if (mark)
            {
                Mark(gameNode);
            }
            else
            {
                Unmark(gameNode);
            }
        }

        /// <summary>
        /// Puts a sphere above <paramref name="gameNode"/> unless it is already marked.
        /// <para>
        /// The diameter of the sphere is the minimum of the world-space width (x axis)
        /// and depth (z axis) of <paramref name="gameNode"/>. The sphere is centered above
        /// the x/z center of <paramref name="gameNode"/> and its bottom touches the roof of
        /// <paramref name="gameNode"/>, where the roof includes any decoration (e.g., an antenna)
        /// and any descendant, but not the spheres of marked descendants.
        /// </para>
        /// </summary>
        /// <param name="gameNode">The game node to be marked.</param>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameNode"/> is null.</exception>
        public static void Mark(GameObject gameNode)
        {
            if (IsMarked(gameNode))
            {
                return;
            }

            // The geometry must be determined before the sphere becomes a child of gameNode.
            gameNode.WorldSpaceSize(out Vector3 size, out Vector3 center);
            float diameter = Mathf.Min(size.x, size.z);
            float roof = gameNode.GetMaxY(child => !IsSphere(child));

            GameObject sphere = NewSphere();
            sphere.transform.SetParent(gameNode.transform);
            // The sphere must stay round even if gameNode or one of its ancestors
            // is scaled non-uniformly.
            sphere.SetAbsoluteScale(Vector3.one * diameter, animate: false);
            sphere.transform.position = new Vector3(center.x, roof + diameter / 2, center.z);
            // The sphere is to be culled at the same area as the code city it belongs to.
            Portal.InheritPortal(from: gameNode, to: sphere);
        }

        /// <summary>
        /// Removes the sphere marking <paramref name="gameNode"/> if there is one.
        /// </summary>
        /// <param name="gameNode">The game node whose mark is to be removed.</param>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameNode"/> is null.</exception>
        public static void Unmark(GameObject gameNode)
        {
            Transform sphere = FindSphere(gameNode);
            if (sphere == null)
            {
                return;
            }
            // Destroyer.Destroy takes effect only at the end of the current frame.
            // Detaching the sphere first makes sure that gameNode counts as unmarked
            // immediately, for instance, if it is marked again within the same frame.
            sphere.SetParent(null);
            Material material = sphere.GetComponent<Renderer>().sharedMaterial;
            Destroyer.Destroy(sphere.gameObject);
            // The material was created for this sphere only.
            Destroyer.Destroy(material);
        }

        /// <summary>
        /// Returns the sphere marking <paramref name="gameNode"/> or null if it is not marked.
        /// </summary>
        /// <param name="gameNode">The game node whose sphere is requested.</param>
        /// <returns>The sphere marking <paramref name="gameNode"/> or null.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameNode"/> is null.</exception>
        private static Transform FindSphere(GameObject gameNode)
        {
            if (gameNode == null)
            {
                throw new ArgumentNullException(nameof(gameNode));
            }
            foreach (Transform child in gameNode.transform)
            {
                if (IsSphere(child))
                {
                    return child;
                }
            }
            return null;
        }

        /// <summary>
        /// Returns true if <paramref name="transform"/> is a sphere marking a game node.
        /// </summary>
        /// <param name="transform">The transform to be checked.</param>
        /// <returns>True if <paramref name="transform"/> is a marking sphere.</returns>
        private static bool IsSphere(Transform transform)
        {
            return transform.name == sphereName && transform.CompareTag(Tags.Decoration);
        }

        /// <summary>
        /// Creates a new marking sphere with its own material. The sphere has no collider,
        /// because it is a mere decoration that must not intercept the selection of nodes.
        /// </summary>
        /// <returns>A new marking sphere.</returns>
        private static GameObject NewSphere()
        {
            GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = sphereName;
            sphere.tag = Tags.Decoration;
            sphere.Destroy<Collider>();
            sphere.GetComponent<Renderer>().sharedMaterial
                = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, sphereColor);
            return sphere;
        }
    }
}
