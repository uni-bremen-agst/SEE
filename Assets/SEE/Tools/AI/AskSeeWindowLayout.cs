using UnityEngine;

namespace SEE.Tools.AI
{
    /// <summary>
    /// The size calculations of the <see cref="AskSeeWindow"/>: where its resize grip is, how
    /// dragging the grip changes its size, and how it is kept on the screen. They are kept apart
    /// from the drawing, so they can be tested without Unity's GUI.
    ///
    /// All positions and sizes are in GUI coordinates, i.e., in pixels with the origin in the
    /// top-left corner of the screen.
    /// </summary>
    internal static class AskSeeWindowLayout
    {
        /// <summary>
        /// The smallest size of the window. It still shows the question field, the row of
        /// buttons, the status line and a few lines of the answers.
        /// </summary>
        internal static readonly Vector2 MinimumSize = new(520, 300);

        /// <summary>The size of the window when it is opened for the first time.</summary>
        internal static readonly Vector2 DefaultSize = new(620, 420);

        /// <summary>Width and height of the resize grip in the bottom-right corner, in pixels.</summary>
        internal const float GripSize = 16;

        /// <summary>
        /// The resize grip in the bottom-right corner of a window of the given size, relative
        /// to the window's top-left corner.
        /// </summary>
        /// <param name="windowSize">The size of the window.</param>
        /// <returns>The area of the grip.</returns>
        internal static Rect GripRect(Vector2 windowSize) =>
            new(windowSize.x - GripSize, windowSize.y - GripSize, GripSize, GripSize);

        /// <summary>
        /// The size of the window while its grip is dragged. The window grows and shrinks with
        /// the mouse, but not below <see cref="MinimumSize"/> and not beyond the right or bottom
        /// edge of the screen.
        /// </summary>
        /// <param name="windowPosition">The window's top-left corner.</param>
        /// <param name="mouse">The mouse position, relative to the window's top-left corner.</param>
        /// <param name="grabOffset">The window's size minus the mouse position, both taken when
        /// the drag started; it keeps the grip at the same place under the mouse.</param>
        /// <param name="screenSize">The size of the screen.</param>
        /// <returns>The new size of the window.</returns>
        internal static Vector2 Resize(Vector2 windowPosition, Vector2 mouse, Vector2 grabOffset, Vector2 screenSize)
        {
            Vector2 requested = mouse + grabOffset;
            Vector2 available = screenSize - windowPosition;
            return new(Clamp(requested.x, MinimumSize.x, available.x),
                       Clamp(requested.y, MinimumSize.y, available.y));

            // The minimum wins over the space to the right of or below the window; the window
            // is then moved back onto the screen by KeepOnScreen.
            static float Clamp(float value, float minimum, float maximum) =>
                Mathf.Max(Mathf.Min(value, maximum), minimum);
        }

        /// <summary>
        /// Moves and, if needed, shrinks <paramref name="window"/> so that it is completely on
        /// the screen. The window is not made smaller than <see cref="MinimumSize"/>, unless
        /// the screen itself is smaller.
        /// </summary>
        /// <param name="window">The window's position and size.</param>
        /// <param name="screenSize">The size of the screen.</param>
        /// <returns>The window's position and size on the screen.</returns>
        internal static Rect KeepOnScreen(Rect window, Vector2 screenSize)
        {
            float width = Mathf.Min(Mathf.Max(window.width, MinimumSize.x), screenSize.x);
            float height = Mathf.Min(Mathf.Max(window.height, MinimumSize.y), screenSize.y);
            float x = Mathf.Clamp(window.x, 0, screenSize.x - width);
            float y = Mathf.Clamp(window.y, 0, screenSize.y - height);
            return new(x, y, width, height);
        }
    }
}
