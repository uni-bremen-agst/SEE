using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// A rounded panel or border tessellated in canvas coordinates without a raster sprite.
    /// </summary>
    internal sealed class OpeningMenuPanelGraphic : Image
    {
        /// <summary>
        /// Width of the outline; zero fills the complete rectangle.
        /// </summary>
        internal float BorderWidth;

        /// <summary>
        /// Builds smooth contours with a one-screen-pixel alpha fringe.
        /// </summary>
        /// <param name="mesh">The destination UI mesh.</param>
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect bounds = GetPixelAdjustedRect();
            float radius = Mathf.Min(7, Mathf.Min(bounds.width, bounds.height) * 0.5f);
            float feather = 1 / Mathf.Max(0.1f, canvas == null ? 1 : canvas.scaleFactor);
            AddContour(mesh, bounds, radius, 0, 0);
            AddContour(mesh, bounds, radius, feather, 1);
            JoinContours(mesh, 0, 52);
            if (BorderWidth > 0)
            {
                AddContour(mesh, bounds, radius, BorderWidth, 1);
                AddContour(mesh, bounds, radius, BorderWidth + feather, 0);
                JoinContours(mesh, 52, 104);
                JoinContours(mesh, 104, 156);
            }
            else
            {
                int center = mesh.currentVertCount;
                mesh.AddVert(bounds.center, color, Vector2.zero);
                for (int i = 0; i < 52; i++)
                {
                    mesh.AddTriangle(center, 52 + i, 52 + (i + 1) % 52);
                }
            }
        }

        /// <summary>
        /// Appends a rounded rectangle contour with thirteen vertices per corner.
        /// </summary>
        /// <param name="mesh">The destination mesh.</param>
        /// <param name="bounds">The outside bounds.</param>
        /// <param name="radius">The outside corner radius.</param>
        /// <param name="inset">Distance from the outside edge.</param>
        /// <param name="opacity">The contour opacity multiplier.</param>
        private void AddContour(VertexHelper mesh, Rect bounds, float radius, float inset, float opacity)
        {
            float innerRadius = Mathf.Max(0, radius - inset);
            Color tint = color;
            tint.a *= opacity;
            for (int corner = 0; corner < 4; corner++)
            {
                Vector2 center = new(corner == 0 || corner == 3 ? bounds.xMax - radius : bounds.xMin + radius,
                                     corner < 2 ? bounds.yMax - radius : bounds.yMin + radius);
                for (int segment = 0; segment <= 12; segment++)
                {
                    float angle = (corner * 90f + segment * 7.5f) * Mathf.Deg2Rad;
                    Vector2 point = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * innerRadius;
                    mesh.AddVert(point, tint, Vector2.zero);
                }
            }
        }

        /// <summary>
        /// Connects two adjacent contours with a closed quad strip.
        /// </summary>
        /// <param name="mesh">The destination mesh.</param>
        /// <param name="outer">The first vertex of the outside contour.</param>
        /// <param name="inner">The first vertex of the inside contour.</param>
        private static void JoinContours(VertexHelper mesh, int outer, int inner)
        {
            for (int i = 0; i < 52; i++)
            {
                int next = (i + 1) % 52;
                mesh.AddTriangle(outer + i, outer + next, inner + i);
                mesh.AddTriangle(inner + i, outer + next, inner + next);
            }
        }
    }
}
