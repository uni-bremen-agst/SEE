using System;
using UnityEngine;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Applies menu display requests together within a frame and migrates older display settings.
    /// Unity persists the applied window settings and manages subsequent native window changes.
    /// </summary>
    internal static class OpeningMenuDisplaySettings
    {
        /// <summary>
        /// The legacy PlayerPrefs key for the requested display width.
        /// </summary>
        internal const string WidthKey = "SEE.DisplayWidth";

        /// <summary>
        /// The legacy PlayerPrefs key for the requested display height.
        /// </summary>
        internal const string HeightKey = "SEE.DisplayHeight";

        /// <summary>
        /// The legacy PlayerPrefs key for the requested fullscreen mode.
        /// </summary>
        internal const string ModeKey = "SEE.DisplayMode";

        /// <summary>
        /// The frame in which Unity received the last display request.
        /// </summary>
        private static int requestFrame = -1;

        /// <summary>
        /// The size requested for the end of the current frame.
        /// </summary>
        private static Vector2Int requestedResolution;

        /// <summary>
        /// The mode requested for the end of the current frame.
        /// </summary>
        private static FullScreenMode requestedMode;

        /// <summary>
        /// The pending or current display dimensions.
        /// </summary>
        internal static Vector2Int Resolution => requestFrame == Time.frameCount
            ? requestedResolution : new(Screen.width, Screen.height);

        /// <summary>
        /// The pending or current fullscreen mode.
        /// </summary>
        internal static FullScreenMode Mode => requestFrame == Time.frameCount ? requestedMode : Screen.fullScreenMode;

        /// <summary>Whether Unity implements this window mode on the current desktop platform.</summary>
        /// <param name="mode">The candidate window mode.</param>
        /// <returns>False for platform-specific modes unavailable on this system.</returns>
        internal static bool Supports(FullScreenMode mode) => mode switch
        {
            FullScreenMode.ExclusiveFullScreen => Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor,
            FullScreenMode.MaximizedWindow => Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor
                or RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor,
            _ => true
        };

        /// <summary>Applies a mode together with the requested size, without reading Unity's stale frame state.</summary>
        /// <param name="mode">The requested display mode.</param>
        internal static void SetMode(FullScreenMode mode)
        {
            Apply(Resolution, mode);
        }

        /// <summary>Applies a size while retaining the pending or current fullscreen mode.</summary>
        /// <param name="resolution">The requested positive pixel dimensions.</param>
        internal static void SetResolution(Vector2Int resolution)
        {
            Apply(resolution, Mode);
        }

        /// <summary>Applies a display request using Unity's end-of-frame resolution change.</summary>
        /// <param name="resolution">The requested positive pixel dimensions.</param>
        /// <param name="mode">The requested display mode.</param>
        private static void Apply(Vector2Int resolution, FullScreenMode mode)
        {
            requestedResolution = resolution;
            requestedMode = mode;
            requestFrame = Time.frameCount;
            Screen.SetResolution(resolution.x, resolution.y, mode);
        }

        /// <summary>
        /// Applies any legacy display preferences once and leaves persistence to Unity.
        /// </summary>
        internal static void Restore()
        {
            if (PlayerPrefs.HasKey(WidthKey) || PlayerPrefs.HasKey(HeightKey) || PlayerPrefs.HasKey(ModeKey))
            {
                int width = PlayerPrefs.GetInt(WidthKey, Screen.width);
                int height = PlayerPrefs.GetInt(HeightKey, Screen.height);
                Vector2Int resolution = width > 0 && height > 0 ? new(width, height) : new(Screen.width, Screen.height);
                FullScreenMode mode = (FullScreenMode)PlayerPrefs.GetInt(ModeKey, (int)Screen.fullScreenMode);
                if (!Enum.IsDefined(typeof(FullScreenMode), mode) || !Supports(mode))
                {
                    mode = Screen.fullScreenMode;
                }

                Apply(resolution, mode);
                PlayerPrefs.DeleteKey(WidthKey);
                PlayerPrefs.DeleteKey(HeightKey);
                PlayerPrefs.DeleteKey(ModeKey);
            }
        }
    }
}
