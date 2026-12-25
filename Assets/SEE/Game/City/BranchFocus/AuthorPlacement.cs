using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Where the spheres of the authors are in the focus view: in rows behind the city, as seen
    /// from the camera, so that they never cover it.
    /// </summary>
    /// <remarks>
    /// Pure geometry without any effect on the scene, so that it can be tested on its own.
    ///
    /// The spheres follow the camera around the city. Their places are worked out for the
    /// distance of the camera at which the city has been framed. Zooming therefore does not move them.
    /// On the screen, every sphere keeps its horizontal place, so that no two of
    /// them change places, and is just above the city, whose height there changes steadily. All
    /// distances are shares of half of the height of the screen, unless stated otherwise.
    /// </remarks>
    internal sealed class AuthorPlacement
    {
        /// <summary>
        /// The most spheres in a row.
        /// </summary>
        internal const int MaximalPerRow = 8;

        /// <summary>
        /// The height of the space above the city taken by all spheres and their names.
        /// </summary>
        internal const float Band = 0.24f;

        /// <summary>
        /// The space between the city and the first row.
        /// </summary>
        private const float gap = 0.03f;

        /// <summary>
        /// The greatest radius of a sphere.
        /// </summary>
        private const float maximalRadius = 0.04f;

        /// <summary>
        /// The share of the free width the rows may take.
        /// </summary>
        private const float width = 0.84f;

        /// <summary>
        /// The greatest space between the centers of two spheres.
        /// </summary>
        private const float maximalSpacing = 0.55f;

        /// <summary>
        /// The corners of what must not be covered, relative to the point the camera is directed at.
        /// </summary>
        private readonly List<Vector3> corners = new();

        /// <summary>
        /// The horizontal places on the screen and the rows of the spheres.
        /// </summary>
        private readonly List<(float X, int Row)> places = new();

        /// <summary>
        /// The point the camera is directed at.
        /// </summary>
        private readonly Vector3 pivot;

        /// <summary>
        /// The distance of the camera.
        /// </summary>
        private readonly float distance;

        /// <summary>
        /// Half of the height of the view at a distance of 1.
        /// </summary>
        private readonly float halfHeight;

        /// <summary>
        /// The space between two rows.
        /// </summary>
        private readonly float rowHeight;

        /// <summary>
        /// The radius of every sphere, in world units.
        /// </summary>
        internal float Radius { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="count">The number of spheres.</param>
        /// <param name="boxes">What must not be covered; at least one.</param>
        /// <param name="pivot">The point the camera is directed at.</param>
        /// <param name="distance">The distance of the camera to it.</param>
        /// <param name="fieldOfView">The vertical field of view in degrees.</param>
        /// <param name="center">The horizontal center of the free part of the screen relative to
        /// <paramref name="pivot"/>.</param>
        /// <param name="freeWidth">Half of the width of the free part.</param>
        internal AuthorPlacement(int count, IReadOnlyList<Bounds> boxes, Vector3 pivot, float distance,
                                 float fieldOfView, float center, float freeWidth)
        {
            this.pivot = pivot;
            this.distance = distance;
            halfHeight = Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad);
            foreach (Bounds box in boxes)
            {
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 signs = new((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                    corners.Add(box.center + Vector3.Scale(box.extents, signs) - pivot);
                }
            }

            int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)MaximalPerRow));
            rowHeight = (Band - gap) / rows;
            float radius = Mathf.Min(maximalRadius, 0.35f * rowHeight);
            Radius = radius * halfHeight * distance;
            for (int i = 0; i < count; i++)
            {
                int row = i / MaximalPerRow;
                int inRow = Mathf.Min(MaximalPerRow, count - row * MaximalPerRow);
                float spacing = Mathf.Min(maximalSpacing, 2 * width * freeWidth / inRow);
                places.Add((center + (i % MaximalPerRow - (inRow - 1) / 2f) * spacing, row));
            }
        }

        /// <summary>
        /// The places of the spheres for a direction of the camera.
        /// </summary>
        /// <param name="rotation">The rotation of the camera, which is not tilted sideways.</param>
        /// <param name="positions">Receives the positions of the spheres in the world.</param>
        internal void Place(Quaternion rotation, List<Vector3> positions)
        {
            positions.Clear();
            Vector3 right = rotation * Vector3.right;
            Vector3 up = rotation * Vector3.up;
            Vector3 forward = rotation * Vector3.forward;
            // Away from the camera on the ground; defined also if it looks straight down.
            Vector3 back = Vector3.Cross(right, Vector3.up);

            float behind = float.NegativeInfinity;
            float bottom = float.PositiveInfinity;
            float skyline = float.NegativeInfinity;
            for (int i = 0; i < corners.Count; i++)
            {
                Vector3 corner = corners[i];
                behind = Mathf.Max(behind, Vector3.Dot(corner, back));
                bottom = Mathf.Min(bottom, corner.y);
                float depth = Mathf.Max(distance + Vector3.Dot(corner, forward), 0.1f * distance);
                skyline = Mathf.Max(skyline, Vector3.Dot(corner, up) / depth);
            }
            skyline /= halfHeight;

            Vector3 ground = (behind + 2 * Radius) * back + (bottom + Radius) * Vector3.up;
            for (int i = 0; i < places.Count; i++)
            {
                (float x, int row) = places[i];
                // The height at which the place is as far up the screen as wanted.
                float tangent = (skyline + gap + (row + 0.35f) * rowHeight) * halfHeight;
                float height = (tangent * (distance + Vector3.Dot(ground, forward)) - Vector3.Dot(ground, up))
                    / (up.y - tangent * forward.y);
                Vector3 position = ground + Mathf.Max(height, 0) * Vector3.up;
                float depth = distance + Vector3.Dot(position, forward);
                positions.Add(pivot + position + x * halfHeight * depth * right);
            }
        }
    }
}
