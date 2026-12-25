using SEE.Extensions;
using SEE.Factories;
using UnityEngine;

namespace SEE.Game.City
{
    /// <summary>
    /// A line of the branch view of a <see cref="BranchCity"/> from the sphere of an
    /// author of the selected branch to a file they changed there, shown all the
    /// time and following both ends as they move.
    /// </summary>
    /// <remarks>
    /// It stands in for an <see cref="Components.GameNodes.BranchCity.AuthorEdge"/>,
    /// whose visibility the hovering decides: it belongs to <see cref="BranchView"/>
    /// alone, which creates and destroys it, so that no other mechanism shows or
    /// hides it.
    /// </remarks>
    internal sealed class BranchViewEdge : MonoBehaviour
    {
        /// <summary>
        /// The sphere of the author.
        /// </summary>
        internal Transform Sphere { get; private set; }

        /// <summary>
        /// The game node of the file.
        /// </summary>
        private GameObject file;

        /// <summary>
        /// The line drawn.
        /// </summary>
        internal LineRenderer Line { get; private set; }

        /// <summary>
        /// Draws the line from <paramref name="sphere"/> to the roof of <paramref name="file"/>.
        /// </summary>
        /// <param name="sphere">The sphere of the author.</param>
        /// <param name="file">The game node of the file.</param>
        /// <param name="width">The width of the line.</param>
        /// <param name="material">The material of the line.</param>
        internal void Draw(Transform sphere, GameObject file, float width, Material material)
        {
            Sphere = sphere;
            this.file = file;
            Line = LineFactory.Draw(gameObject, sphere.position, file.GetRoofCenter(), width, material);
        }

        /// <summary>
        /// Follows both ends in every frame.
        /// </summary>
        private void Update() => Follow();

        /// <summary>
        /// Moves the line to both ends; hides it if either is gone.
        /// </summary>
        internal void Follow()
        {
            if (Line == null)
            {
                return;
            }
            if (Sphere == null || file == null)
            {
                Line.enabled = false;
                return;
            }
            Line.SetPosition(0, Sphere.position);
            Line.SetPosition(1, file.GetRoofCenter());
        }
    }
}
