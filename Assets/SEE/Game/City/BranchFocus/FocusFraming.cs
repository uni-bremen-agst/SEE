using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// From where a camera must look so that something fits into the part of the screen
    /// that is not covered by a window.
    /// </summary>
    /// <remarks>
    /// Pure geometry without any effect on the scene, so that it can be tested on its own.
    /// Horizontal positions on the screen are given from -1 (left edge) to 1 (right edge).
    /// </remarks>
    internal static class FocusFraming
    {
        /// <summary>
        /// The least share of the width of the screen that is worth to be used beside a window.
        /// </summary>
        private const float minimalShare = 0.35f;

        /// <summary>
        /// The share of the free part of the screen that is filled by what is looked at.
        /// </summary>
        private const float fill = 0.8f;

        /// <summary>
        /// The least distance, so that a single small file is not shown alone, in world units.
        /// </summary>
        private const float minimalDistance = 0.6f;

        /// <summary>
        /// The part of the screen something is to be shown in; it has the full height.
        /// </summary>
        internal readonly struct Area
        {
            /// <summary>
            /// The horizontal position of its center on the screen.
            /// </summary>
            internal readonly float Center;

            /// <summary>
            /// Its share of the width of the screen, from 0 to 1.
            /// </summary>
            internal readonly float Share;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="center">The horizontal position of its center on the screen.</param>
            /// <param name="share">Its share of the width of the screen.</param>
            internal Area(float center, float share)
            {
                Center = center;
                Share = share;
            }

            /// <summary>
            /// The whole screen.
            /// </summary>
            internal static Area Screen => new(0, 1);
        }

        /// <summary>
        /// The larger part of the screen beside a window. The whole screen if there is no
        /// window or if it leaves too little space on either side.
        /// </summary>
        /// <param name="screenWidth">The width of the screen in pixels.</param>
        /// <param name="window">The left and right edge of the window in pixels; null if there is none.</param>
        /// <returns>The free part.</returns>
        internal static Area FreeArea(float screenWidth, (float Left, float Right)? window)
        {
            if (window == null || screenWidth <= 0)
            {
                return Area.Screen;
            }
            float left = Mathf.Clamp01(window.Value.Left / screenWidth);
            float right = Mathf.Clamp01(window.Value.Right / screenWidth);
            if (Mathf.Max(left, 1 - right) < minimalShare)
            {
                return Area.Screen;
            }
            return 1 - right >= left ? new Area(right, 1 - right) : new Area(left - 1, left);
        }

        /// <summary>
        /// How a camera has to look at something.
        /// </summary>
        internal readonly struct Shot
        {
            /// <summary>
            /// The distance to the point the camera is directed at.
            /// </summary>
            internal readonly float Distance;

            /// <summary>
            /// Where this point is to be on the screen, from -1 to 1 in both directions.
            /// </summary>
            internal readonly Vector2 ScreenPosition;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="distance">The distance to the point.</param>
            /// <param name="screenPosition">Where the point is to be on the screen.</param>
            internal Shot(float distance, Vector2 screenPosition)
            {
                Distance = distance;
                ScreenPosition = screenPosition;
            }
        }

        /// <summary>
        /// How a camera has to look at <paramref name="boxes"/> so that they fill
        /// <see cref="fill"/> of the width or the free height of <paramref name="area"/>, whichever
        /// is reached first, and are in the center of the free part.
        /// </summary>
        /// <param name="boxes">What is looked at; at least one.</param>
        /// <param name="pivot">The point the camera is directed at.</param>
        /// <param name="rotation">The rotation of the camera.</param>
        /// <param name="fieldOfView">The vertical field of view in degrees.</param>
        /// <param name="aspect">The width of the screen divided by its height.</param>
        /// <param name="area">The part of the screen.</param>
        /// <param name="top">The space at the upper edge to be left free for something else, in
        /// halves of the height of the screen.</param>
        /// <returns>The distance and the position on the screen.</returns>
        internal static Shot Fit(IReadOnlyList<Bounds> boxes, Vector3 pivot, Quaternion rotation, float fieldOfView,
                                 float aspect, Area area, float top = 0)
        {
            Quaternion toCamera = Quaternion.Inverse(rotation);
            List<Vector3> points = new(boxes.Count * 8);
            float tooNear = 0;
            foreach (Bounds box in boxes)
            {
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 signs = new((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                    Vector3 point = toCamera * (box.center + Vector3.Scale(box.extents, signs) - pivot);
                    points.Add(point);
                    tooNear = Mathf.Max(tooNear, -point.z);
                }
            }

            float halfHeight = Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad);
            Vector2 half = new(halfHeight * aspect, halfHeight);
            float height = 1 - top / 2;
            // The nearer the camera, the larger the boxes on the screen. So the distance is
            // enclosed first, then narrowed down.
            float far = tooNear + minimalDistance;
            while (Share(points, far, half, area, height).Share > fill)
            {
                far *= 2;
            }
            float near = tooNear;
            for (int i = 0; i < 20; i++)
            {
                float middle = (near + far) / 2;
                if (Share(points, middle, half, area, height).Share > fill)
                {
                    near = middle;
                }
                else
                {
                    far = middle;
                }
            }
            far = Mathf.Max(far, minimalDistance);
            return new Shot(far, new Vector2(area.Center, -top / 2) - Share(points, far, half, area, height).Center);
        }

        /// <summary>
        /// How large something is on the screen.
        /// </summary>
        /// <param name="points">Its corners relative to the point looked at, as seen by the camera.</param>
        /// <param name="distance">The distance of the camera to that point.</param>
        /// <param name="half">Half of the size of the view at a distance of 1.</param>
        /// <param name="area">The part of the screen it is to fit in.</param>
        /// <param name="height">The share of the height of the screen that is free.</param>
        /// <returns>The share of the width or height of <paramref name="area"/>, whichever is
        /// larger, and the center on the screen.</returns>
        private static (float Share, Vector2 Center) Share(List<Vector3> points, float distance, Vector2 half, Area area,
                                                            float height)
        {
            Vector2 min = Vector2.positiveInfinity;
            Vector2 max = Vector2.negativeInfinity;
            foreach (Vector3 point in points)
            {
                float depth = Mathf.Max(distance + point.z, 1e-4f);
                Vector2 onScreen = new(point.x / (depth * half.x), point.y / (depth * half.y));
                min = Vector2.Min(min, onScreen);
                max = Vector2.Max(max, onScreen);
            }
            Vector2 size = max - min;
            return (Mathf.Max(size.x / area.Share, size.y / height) / 2, (min + max) / 2);
        }

        /// <summary>
        /// A distance from which <paramref name="bounds"/> fits into <paramref name="area"/>
        /// from whatever direction it is looked at.
        /// </summary>
        /// <param name="bounds">What is looked at.</param>
        /// <param name="fieldOfView">The vertical field of view in degrees.</param>
        /// <param name="aspect">The width of the screen divided by its height.</param>
        /// <param name="area">The part of the screen.</param>
        /// <returns>The distance to its center.</returns>
        internal static float DistanceForAll(Bounds bounds, float fieldOfView, float aspect, Area area)
        {
            float halfHeight = Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad);
            float narrowest = Mathf.Min(halfHeight, halfHeight * aspect * area.Share);
            return bounds.extents.magnitude / Mathf.Sin(Mathf.Atan(narrowest));
        }
    }
}
