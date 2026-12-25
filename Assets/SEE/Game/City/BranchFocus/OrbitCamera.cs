using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// A camera that circles around a point: how the mouse moves it, how far it may go
    /// and where it is.
    /// </summary>
    /// <remarks>
    /// Pure logic without any effect on the scene, so that it can be tested on its own.
    /// The camera always looks down onto the point by at least <see cref="MinimalPitch"/>.
    /// It is therefore above the ground as long as the point is not beneath it.
    /// </remarks>
    internal sealed class OrbitCamera
    {
        /// <summary>
        /// The least angle by which the camera looks down, in degrees.
        /// </summary>
        internal const float MinimalPitch = 5;

        /// <summary>
        /// The greatest angle by which the camera looks down, in degrees: from straight above.
        /// </summary>
        internal const float MaximalPitch = 90;

        /// <summary>
        /// The least distance to the point, in world units.
        /// </summary>
        internal const float MinimalDistance = 0.2f;

        /// <summary>
        /// The rotation per pixel the mouse is dragged, in degrees.
        /// </summary>
        private const float degreesPerPixel = 0.25f;

        /// <summary>
        /// The change of the logarithm of the distance per unit of the mouse wheel.
        /// </summary>
        private const float zoomPerUnit = 0.12f;

        /// <summary>
        /// The most units of the mouse wheel taken into account per frame.
        /// </summary>
        private const float maximalUnits = 3;

        /// <summary>
        /// The duration of the movement to another point, in seconds.
        /// </summary>
        private const float glideDuration = 1;

        /// <summary>
        /// The point the camera circles around.
        /// </summary>
        private Vector3 pivot;

        /// <summary>
        /// The position of <see cref="pivot"/> on the screen, from -1 to 1 in both directions.
        /// To be reached by shifting the projection: looking past the city would distort it.
        /// </summary>
        internal Vector2 ScreenPosition { get; private set; }

        /// <summary>
        /// Where the movement to another point started.
        /// </summary>
        private (Vector3 Pivot, float Distance, Vector2 ScreenPosition) glideStart;

        /// <summary>
        /// Where the movement to another point ends.
        /// </summary>
        private (Vector3 Pivot, float Distance, Vector2 ScreenPosition) glideEnd;

        /// <summary>
        /// The time since the movement to another point has started; null if there is none.
        /// </summary>
        private float? glideTime;

        /// <summary>
        /// Whether the camera is moving to another point on its own.
        /// </summary>
        internal bool IsGliding => glideTime != null;

        /// <summary>
        /// Where the mouse was pressed or, once it is dragged, was in the last frame;
        /// null if it is not pressed.
        /// </summary>
        private Vector2? mouse;

        /// <summary>
        /// How far the mouse must be moved to be dragged, in pixels.
        /// </summary>
        private float threshold;

        /// <summary>
        /// The rotation around the vertical axis, in degrees.
        /// </summary>
        internal float Yaw { get; private set; }

        /// <summary>
        /// The angle by which the camera looks down, in degrees.
        /// </summary>
        internal float Pitch { get; private set; }

        /// <summary>
        /// The rotation of the camera.
        /// </summary>
        internal Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0);

        /// <summary>
        /// The distance to the point the camera circles around, in world units.
        /// </summary>
        internal float Distance { get; private set; }

        /// <summary>
        /// The greatest distance the user can zoom out to, in world units.
        /// </summary>
        internal float MaximalDistance { get; set; } = float.PositiveInfinity;

        /// <summary>
        /// Whether the mouse is being dragged.
        /// </summary>
        internal bool IsDragged { get; private set; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="yaw">The rotation around the vertical axis, in degrees.</param>
        /// <param name="pitch">The angle by which the camera looks down, in degrees.</param>
        internal OrbitCamera(float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = Mathf.Clamp(pitch, MinimalPitch, MaximalPitch);
        }

        /// <summary>
        /// Circles around <paramref name="newPivot"/> from now on.
        /// </summary>
        /// <param name="newPivot">The point.</param>
        /// <param name="distance">The distance to it.</param>
        /// <param name="newScreenPosition">The position of the point on the
        /// screen, from -1 to 1 in both directions.</param>
        /// <param name="glide">Whether to move there gradually rather than at once.</param>
        internal void LookAt(Vector3 newPivot, float distance, Vector2 newScreenPosition, bool glide)
        {
            distance = Mathf.Max(distance, MinimalDistance);
            if (glide)
            {
                glideStart = (pivot, Distance, ScreenPosition);
                glideEnd = (newPivot, distance, newScreenPosition);
                glideTime = 0;
            }
            else
            {
                pivot = newPivot;
                Distance = distance;
                ScreenPosition = newScreenPosition;
                glideTime = null;
            }
        }

        /// <summary>
        /// Lets time pass.
        /// </summary>
        /// <param name="time">The time passed, in seconds.</param>
        internal void Advance(float time)
        {
            if (glideTime == null)
            {
                return;
            }
            glideTime += time;
            float share = Mathf.SmoothStep(0, 1, glideTime.Value / glideDuration);
            pivot = Vector3.Lerp(glideStart.Pivot, glideEnd.Pivot, share);
            Distance = Mathf.Lerp(glideStart.Distance, glideEnd.Distance, share);
            ScreenPosition = Vector2.Lerp(glideStart.ScreenPosition, glideEnd.ScreenPosition, share);
            if (glideTime >= glideDuration)
            {
                glideTime = null;
            }
        }

        /// <summary>
        /// The mouse was pressed.
        /// </summary>
        /// <param name="position">The position of the mouse in pixels.</param>
        /// <param name="dragThreshold">How far it must be moved to be dragged, in pixels.</param>
        internal void Press(Vector2 position, float dragThreshold)
        {
            mouse = position;
            threshold = dragThreshold;
            IsDragged = false;
        }

        /// <summary>
        /// The mouse, which may be pressed, is at <paramref name="position"/>. Rotates the
        /// camera if it is dragged.
        /// </summary>
        /// <param name="position">The position of the mouse in pixels.</param>
        internal void Move(Vector2 position)
        {
            if (mouse == null)
            {
                return;
            }
            Vector2 way = position - mouse.Value;
            if (!IsDragged)
            {
                if (way.magnitude < threshold)
                {
                    return;
                }
                // The way up to here does not count, so that the camera does not jump.
                IsDragged = true;
                way = Vector2.zero;
            }
            mouse = position;
            Yaw = Mathf.Repeat(Yaw + way.x * degreesPerPixel, 360);
            Pitch = Mathf.Clamp(Pitch - way.y * degreesPerPixel, MinimalPitch, MaximalPitch);
        }

        /// <summary>
        /// The mouse was released.
        /// </summary>
        /// <returns>True if this was a click, that is, if it was pressed, but not dragged.</returns>
        internal bool Release()
        {
            bool wasClick = mouse != null && !IsDragged;
            mouse = null;
            IsDragged = false;
            return wasClick;
        }

        /// <summary>
        /// The mouse wheel was turned.
        /// </summary>
        /// <param name="units">By how much; positive values lead nearer.</param>
        internal void Zoom(float units)
        {
            if (units == 0)
            {
                return;
            }
            if (glideTime != null)
            {
                // The user takes over the distance; the rest of the movement goes on at once.
                (pivot, _, ScreenPosition) = glideEnd;
                glideTime = null;
            }
            float factor = Mathf.Exp(-Mathf.Clamp(units, -maximalUnits, maximalUnits) * zoomPerUnit);
            Distance = Mathf.Clamp(Distance * factor, MinimalDistance, Mathf.Max(MaximalDistance, MinimalDistance));
        }

        /// <summary>
        /// Where the camera is.
        /// </summary>
        internal Pose Pose => new(pivot - Rotation * new Vector3(0, 0, Distance), Rotation);
    }
}
