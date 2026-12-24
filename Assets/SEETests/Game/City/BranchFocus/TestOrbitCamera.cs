using NUnit.Framework;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests <see cref="OrbitCamera"/>.
    /// </summary>
    internal class TestOrbitCamera
    {
        /// <summary>
        /// The point the camera circles around.
        /// </summary>
        private static readonly Vector3 pivot = new(1, 0.9f, 2);

        /// <summary>
        /// The camera under test.
        /// </summary>
        private OrbitCamera orbit;

        /// <summary>
        /// Lets the camera look at <see cref="pivot"/> from a distance of 2.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            orbit = new OrbitCamera(30, 40) { MaximalDistance = 4 };
            orbit.LookAt(pivot, 2, Vector2.zero, glide: false);
        }

        /// <summary>
        /// A small movement of the mouse is a click and does not rotate the camera; a
        /// larger one rotates it without a jump and is no click.
        /// </summary>
        [Test]
        public void SmallMovementIsClick()
        {
            orbit.Press(new Vector2(100, 100), 5);
            orbit.Move(new Vector2(103, 102));
            Assert.That(orbit.Yaw, Is.EqualTo(30));
            Assert.That(orbit.Release(), Is.True);

            orbit.Press(new Vector2(100, 100), 5);
            orbit.Move(new Vector2(110, 100));
            Assert.That(orbit.IsDragged, Is.True);
            Assert.That(orbit.Yaw, Is.EqualTo(30));
            orbit.Move(new Vector2(130, 100));
            Assert.That(orbit.Yaw, Is.GreaterThan(30));
            // Back at the start, it is still no click.
            orbit.Move(new Vector2(100, 100));
            Assert.That(orbit.Release(), Is.False);
            Assert.That(orbit.Release(), Is.False);
        }

        /// <summary>
        /// The camera never gets below the point it looks at, and can look from straight above.
        /// </summary>
        [Test]
        public void StaysAboveThePlate()
        {
            orbit.Press(Vector2.zero, 5);
            orbit.Move(new Vector2(0, 10));
            orbit.Move(new Vector2(0, 5000));
            Assert.That(orbit.Pitch, Is.EqualTo(OrbitCamera.MinimalPitch));
            Assert.That(orbit.Pose.position.y, Is.GreaterThan(pivot.y));
            orbit.Move(new Vector2(0, -5000));
            Assert.That(orbit.Pitch, Is.EqualTo(OrbitCamera.MaximalPitch));
            Assert.That(orbit.Pose.position.y, Is.EqualTo(pivot.y + 2).Within(1e-4f));
        }

        /// <summary>
        /// The wheel changes the distance within its limits.
        /// </summary>
        [Test]
        public void ZoomIsLimited()
        {
            orbit.Zoom(1);
            Assert.That(orbit.Distance, Is.LessThan(2));
            for (int i = 0; i < 100; i++)
            {
                orbit.Zoom(1);
            }
            Assert.That(orbit.Distance, Is.EqualTo(OrbitCamera.MinimalDistance));
            for (int i = 0; i < 100; i++)
            {
                orbit.Zoom(-1);
            }
            Assert.That(orbit.Distance, Is.EqualTo(4));
        }

        /// <summary>
        /// The movement to another point is gradual and ends exactly there.
        /// </summary>
        [Test]
        public void GlidesToAnotherPoint()
        {
            Vector3 other = pivot + Vector3.right;
            orbit.LookAt(other, 3, new Vector2(0.4f, 0.1f), glide: true);
            Assert.That(orbit.Distance, Is.EqualTo(2));
            orbit.Advance(0.5f);
            Assert.That(orbit.Distance, Is.EqualTo(2.5f).Within(1e-4f));
            orbit.Advance(0.6f);
            Assert.That(orbit.Distance, Is.EqualTo(3));

            Pose pose = orbit.Pose;
            Vector3 local = Quaternion.Inverse(pose.rotation) * (other - pose.position);
            Assert.That(local.z, Is.EqualTo(3).Within(1e-4f));
            Assert.That(local.y, Is.EqualTo(0).Within(1e-4f));
            Assert.That(local.x, Is.EqualTo(0).Within(1e-4f));
            Assert.That(orbit.ScreenPosition, Is.EqualTo(new Vector2(0.4f, 0.1f)));
        }
    }
}
