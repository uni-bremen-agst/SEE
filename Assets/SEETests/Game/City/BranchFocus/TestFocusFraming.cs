using NUnit.Framework;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests <see cref="FocusFraming"/>.
    /// </summary>
    internal class TestFocusFraming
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
        /// The larger side of the window is used, and the whole screen if there is too little space.
        /// </summary>
        [Test]
        public void FreeAreaIsBesideTheWindow()
        {
            AssertArea(FocusFraming.FreeArea(1000, null), 0, 1);
            AssertArea(FocusFraming.FreeArea(1000, (0, 400)), 0.4f, 0.6f);
            AssertArea(FocusFraming.FreeArea(1000, (600, 1100)), -0.4f, 0.6f);
            AssertArea(FocusFraming.FreeArea(1000, (200, 800)), 0, 1);
        }

        /// <summary>
        /// Whatever is looked at fills about 80 percent of the free part of the screen, in whose
        /// center it is, and is not looked at from too near.
        /// </summary>
        /// <param name="windowEdge">The right edge of a window at the left of a screen 1000 pixels wide.</param>
        [Test]
        public void FillsTheFreeArea([Values(0, 300, 470)] float windowEdge)
        {
            Bounds[] boxes =
            {
                new(new Vector3(-1.7f, 1.1f, -12.6f), new Vector3(1.2f, 0.4f, 0.7f)),
                new(new Vector3(-0.4f, 1, -12), new Vector3(0.1f, 0.1f, 0.1f))
            };
            Vector3 pivot = new(-1.6f, 1, -12.5f);
            FocusFraming.Area area = FocusFraming.FreeArea(1000, (0, windowEdge));
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                for (int pitch = 5; pitch <= 90; pitch += 17)
                {
                    OrbitCamera orbit = new(yaw, pitch);
                    FocusFraming.Shot shot = FocusFraming.Fit(boxes, pivot, orbit.Rotation, fieldOfView, aspect, area);
                    orbit.LookAt(pivot, shot.Distance, shot.ScreenPosition, glide: false);
                    Vector2 min = Vector2.positiveInfinity;
                    Vector2 max = Vector2.negativeInfinity;
                    for (int corner = 0; corner < 16; corner++)
                    {
                        Vector2 point = OnScreen(orbit.Pose, Corner(boxes[corner / 8], corner % 8)) + orbit.ScreenPosition;
                        min = Vector2.Min(min, point);
                        max = Vector2.Max(max, point);
                    }
                    Assert.That(Mathf.Max((max.x - min.x) / area.Share, max.y - min.y) / 2, Is.EqualTo(0.8f).Within(0.01f));
                    Assert.That((min.x + max.x) / 2, Is.EqualTo(area.Center).Within(1e-3f));
                    Assert.That((min.y + max.y) / 2, Is.EqualTo(0).Within(1e-3f));
                }
            }

            Bounds[] tiny = { new(pivot, 0.01f * Vector3.one) };
            Assert.That(FocusFraming.Fit(tiny, pivot, Quaternion.identity, fieldOfView, aspect, area).Distance,
                        Is.GreaterThan(0.5f));
        }

        /// <summary>
        /// From the distance for all directions, everything is within the free part of the screen
        /// from each of them.
        /// </summary>
        [Test]
        public void FitsFromAllDirections()
        {
            Bounds bounds = new(Vector3.zero, new Vector3(2.7f, 1.6f, 2.7f));
            FocusFraming.Area area = FocusFraming.FreeArea(1000, (0, 300));
            float distance = FocusFraming.DistanceForAll(bounds, fieldOfView, aspect, area);
            for (int yaw = 0; yaw < 360; yaw += 30)
            {
                for (int pitch = 5; pitch <= 90; pitch += 17)
                {
                    OrbitCamera orbit = new(yaw, pitch);
                    orbit.LookAt(bounds.center, distance, new Vector2(area.Center, 0), glide: false);
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector2 point = OnScreen(orbit.Pose, Corner(bounds, corner)) + orbit.ScreenPosition;
                        Assert.That(Mathf.Abs(point.x - area.Center), Is.LessThanOrEqualTo(area.Share + 1e-3f));
                        Assert.That(Mathf.Abs(point.y), Is.LessThanOrEqualTo(1 + 1e-3f));
                    }
                }
            }
        }

        /// <summary>
        /// Where a point is seen on the screen.
        /// </summary>
        /// <param name="pose">The position and rotation of the camera.</param>
        /// <param name="point">The point.</param>
        /// <returns>The position, from -1 to 1 in both directions if it is on the screen.</returns>
        private static Vector2 OnScreen(Pose pose, Vector3 point)
        {
            Vector3 local = Quaternion.Inverse(pose.rotation) * (point - pose.position);
            float halfHeight = local.z * Mathf.Tan(0.5f * fieldOfView * Mathf.Deg2Rad);
            return new Vector2(local.x / (halfHeight * aspect), local.y / halfHeight);
        }

        /// <summary>
        /// A corner of a box.
        /// </summary>
        /// <param name="bounds">The box.</param>
        /// <param name="index">The number of the corner, from 0 to 7.</param>
        /// <returns>The corner.</returns>
        private static Vector3 Corner(Bounds bounds, int index)
        {
            Vector3 signs = new((index & 1) * 2 - 1, (index & 2) - 1, (index & 4) / 2 - 1);
            return bounds.center + Vector3.Scale(bounds.extents, signs);
        }

        /// <summary>
        /// Checks a part of the screen.
        /// </summary>
        /// <param name="area">The part.</param>
        /// <param name="center">Its expected center.</param>
        /// <param name="share">Its expected share of the width.</param>
        private static void AssertArea(FocusFraming.Area area, float center, float share)
        {
            Assert.That(area.Center, Is.EqualTo(center).Within(1e-5f));
            Assert.That(area.Share, Is.EqualTo(share).Within(1e-5f));
        }
    }
}
