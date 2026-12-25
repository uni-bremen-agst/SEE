using NUnit.Framework;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests <see cref="AuthorPlacement"/> together with <see cref="FocusFraming"/>, as they are
    /// used by <see cref="BranchFocus"/>.
    /// </summary>
    internal class TestAuthorPlacement
    {
        /// <summary>
        /// The vertical field of view of the camera in degrees.
        /// </summary>
        private const float fieldOfView = 38;

        /// <summary>
        /// The width of the screen divided by its height.
        /// </summary>
        private const float aspect = 16f / 9;

        /// <summary>
        /// The files looked at.
        /// </summary>
        private static readonly Bounds[] boxes =
        {
            new(new Vector3(-1, 1.1f, -12.5f), new Vector3(0.1f, 0.2f, 0.1f)),
            new(new Vector3(1.1f, 1.3f, -12.1f), new Vector3(0.2f, 0.6f, 0.2f)),
            new(new Vector3(0.3f, 1.05f, -11.3f), new Vector3(0.1f, 0.1f, 0.1f))
        };

        /// <summary>
        /// The point looked at.
        /// </summary>
        private static readonly Vector3 pivot = new(0, 1.2f, -12);

        /// <summary>
        /// On entering, the spheres are beside the window and on the screen, and the city still
        /// takes at least 65 percent of the free part of the screen.
        /// </summary>
        /// <param name="count">The number of authors.</param>
        [Test]
        public void EverythingFitsOnEntering([Values(1, 2, 6, 30)] int count)
        {
            FocusFraming.Area area = FocusFraming.FreeArea(1000, (0, 330));
            for (int yaw = 0; yaw < 360; yaw += 15)
            {
                OrbitCamera orbit = new(yaw, 40);
                FocusFraming.Shot shot = FocusFraming.Fit(boxes, pivot, orbit.Rotation, fieldOfView, aspect, area, AuthorPlacement.Band);
                orbit.LookAt(pivot, shot.Distance, shot.ScreenPosition, glide: false);
                Vector2 min = Vector2.positiveInfinity;
                Vector2 max = Vector2.negativeInfinity;
                foreach (Vector2 corner in Corners(orbit))
                {
                    min = Vector2.Min(min, corner);
                    max = Vector2.Max(max, corner);
                }
                Assert.That(Mathf.Max((max.x - min.x) / area.Share, max.y - min.y) / 2, Is.GreaterThan(0.65f));

                AuthorPlacement placement = Placement(count, shot, area);
                List<Vector3> positions = new();
                placement.Place(orbit.Rotation, positions);
                Assert.That(positions.Count, Is.EqualTo(count));
                foreach (Vector3 position in positions)
                {
                    Vector2 onScreen = OnScreen(orbit, position);
                    float radius = Radius(orbit, placement, position);
                    Assert.That(onScreen.x - radius, Is.GreaterThan(area.Center - area.Share));
                    Assert.That(onScreen.x + radius, Is.LessThan(1));
                    Assert.That(onScreen.y + radius, Is.LessThan(1));
                    Assert.That(onScreen.y - radius, Is.GreaterThan(max.y));
                }
            }
        }

        /// <summary>
        /// While the camera circles around the city, the spheres move steadily, are never in front
        /// of the city, and no two change places.
        /// </summary>
        /// <param name="count">The number of authors.</param>
        /// <param name="pitch">The angle by which the camera looks down.</param>
        [Test]
        public void SpheresFollowSteadily([Values(2, 5, 30)] int count, [Values(5, 40, 80, 90)] float pitch)
        {
            FocusFraming.Area area = FocusFraming.FreeArea(1000, (0, 330));
            FocusFraming.Shot shot = FocusFraming.Fit(boxes, pivot, new OrbitCamera(0, 40).Rotation, fieldOfView, aspect, area,
                                                      AuthorPlacement.Band);
            AuthorPlacement placement = Placement(count, shot, area);
            List<Vector3> before = new();
            List<Vector3> positions = new();
            for (int step = 0; step <= 720; step++)
            {
                OrbitCamera orbit = new(step / 2f, pitch);
                orbit.LookAt(pivot, shot.Distance, shot.ScreenPosition, glide: false);
                placement.Place(orbit.Rotation, positions);
                float top = float.NegativeInfinity;
                foreach (Vector2 corner in Corners(orbit))
                {
                    top = Mathf.Max(top, corner.y);
                }
                for (int i = 0; i < count; i++)
                {
                    Vector2 onScreen = OnScreen(orbit, positions[i]);
                    Assert.That(onScreen.y - Radius(orbit, placement, positions[i]), Is.GreaterThan(top - 1e-3f));
                    // Half a degree moves nothing by more than a few hundredths of the distance.
                    Assert.That(step == 0 ? 0 : Vector3.Distance(positions[i], before[i]), Is.LessThan(0.05f * shot.Distance));
                    if (i % AuthorPlacement.MaximalPerRow > 0)
                    {
                        float space = onScreen.x - OnScreen(orbit, positions[i - 1]).x;
                        Assert.That(space, Is.GreaterThan(2 * Radius(orbit, placement, positions[i]) / aspect));
                    }
                }
                before = new List<Vector3>(positions);
            }
        }

        /// <summary>
        /// The places of the spheres, as <see cref="BranchFocus"/> asks for them.
        /// </summary>
        /// <param name="count">The number of spheres.</param>
        /// <param name="shot">How the camera looks at the city.</param>
        /// <param name="area">The free part of the screen.</param>
        /// <returns>The places.</returns>
        private static AuthorPlacement Placement(int count, FocusFraming.Shot shot, FocusFraming.Area area)
        {
            return new AuthorPlacement(count, boxes, pivot, shot.Distance, fieldOfView,
                                       (area.Center - shot.ScreenPosition.x) * aspect, area.Share * aspect);
        }

        /// <summary>
        /// The radius of a sphere on the screen, in halves of its height.
        /// </summary>
        /// <param name="orbit">The camera.</param>
        /// <param name="placement">The places.</param>
        /// <param name="position">The position of the sphere.</param>
        /// <returns>The radius.</returns>
        private static float Radius(OrbitCamera orbit, AuthorPlacement placement, Vector3 position)
        {
            Vector3 local = Quaternion.Inverse(orbit.Pose.rotation) * (position - orbit.Pose.position);
            return placement.Radius / (local.z * Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad));
        }

        /// <summary>
        /// Where the corners of all <see cref="boxes"/> are on the screen.
        /// </summary>
        /// <param name="orbit">The camera.</param>
        /// <returns>The positions from -1 to 1 in both directions.</returns>
        private static IEnumerable<Vector2> Corners(OrbitCamera orbit)
        {
            foreach (Bounds box in boxes)
            {
                for (int i = 0; i < 8; i++)
                {
                    Vector3 signs = new((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
                    yield return OnScreen(orbit, box.center + Vector3.Scale(box.extents, signs));
                }
            }
        }

        /// <summary>
        /// Where a point is seen on the screen.
        /// </summary>
        /// <param name="orbit">The camera.</param>
        /// <param name="point">The point.</param>
        /// <returns>The position, from -1 to 1 in both directions if it is on the screen.</returns>
        private static Vector2 OnScreen(OrbitCamera orbit, Vector3 point)
        {
            Vector3 local = Quaternion.Inverse(orbit.Pose.rotation) * (point - orbit.Pose.position);
            float halfHeight = local.z * Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad);
            return new Vector2(local.x / (halfHeight * aspect), local.y / halfHeight) + orbit.ScreenPosition;
        }
    }
}
