
using UnityEngine;

namespace SEE.UI.Window
{
    /// <summary>
    /// Provides a minimal window for PlayMode tests of WindowSpace.
    /// Unlike regular SEE windows, this component does not instantiate
    /// the BaseWindow prefab or initialize unrelated game systems.
    /// It cannot be shared with other players.
    /// </summary>
    public sealed class WindowSpaceTestWindow : BaseWindow
    {
        /// <summary>
        /// Creates only the RectTransform needed by DynamicPanels.
        /// </summary>
        protected override void StartDesktop()
        {
            Window = new GameObject(
                Title ?? "WindowSpace Test Window",
                typeof(RectTransform));

            Window.transform.SetParent(Canvas.transform, false);
        }

        /// <summary>
        /// Rebuilds the window layout.
        /// The minimal test window does not require layout updates.
        /// </summary>
        public override void RebuildLayout()
        {
        }
    }
}
