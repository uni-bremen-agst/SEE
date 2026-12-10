using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Draws a smooth capsule or circle for the opening-menu volume controls.
    /// </summary>
    internal sealed class OpeningMenuSliderGraphic : Image
    {
        /// <summary>
        /// Number of tessellation steps in each rounded corner.
        /// </summary>
        private const int cornerSegments = 16;

        /// <summary>
        /// Draws a solid contour with a one-screen-pixel transparent fringe.
        /// </summary>
        /// <param name="mesh">The destination UI mesh.</param>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect bounds = GetPixelAdjustedRect();
            if (bounds.width <= 0 || bounds.height <= 0)
            {
                return;
            }
            float radius = Mathf.Min(bounds.width, bounds.height) * 0.5f;
            float feather = Mathf.Min(radius, 1 / Mathf.Max(0.1f, canvas == null ? 1 : canvas.scaleFactor));
            const int contourSize = 4 * (cornerSegments + 1);
            mesh.AddVert(bounds.center, color, Vector2.zero);
            AddContour(mesh, bounds, radius, feather, color);
            Color transparent = color;
            transparent.a = 0;
            AddContour(mesh, bounds, radius, 0, transparent);
            for (int i = 0; i < contourSize; i++)
            {
                int next = (i + 1) % contourSize;
                mesh.AddTriangle(0, 1 + i, 1 + next);
                mesh.AddTriangle(1 + i, 1 + contourSize + i, 1 + next);
                mesh.AddTriangle(1 + next, 1 + contourSize + i, 1 + contourSize + next);
            }
        }

        /// <summary>
        /// Appends a capsule contour inset from its outside bounds.
        /// </summary>
        /// <param name="mesh">The destination mesh.</param>
        /// <param name="bounds">The outside bounds of the capsule.</param>
        /// <param name="radius">The outside corner radius.</param>
        /// <param name="inset">Distance from the outside edge.</param>
        /// <param name="tint">The color applied to this contour.</param>
        private static void AddContour(VertexHelper mesh, Rect bounds, float radius, float inset, Color tint)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                Vector2 center = new(corner == 0 || corner == 3 ? bounds.xMax - radius : bounds.xMin + radius,
                                     corner < 2 ? bounds.yMax - radius : bounds.yMin + radius);
                for (int segment = 0; segment <= cornerSegments; segment++)
                {
                    float angle = (corner * 90f + segment * 90f / cornerSegments) * Mathf.Deg2Rad;
                    Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (radius - inset);
                    mesh.AddVert(point, tint, Vector2.zero);
                }
            }
        }
    }
}
