using SEE.Extensions;
using SEE.Tools.MeetingSecretary;
using SEE.Utils;
using TMPro;
using UnityEngine;

namespace SEE.UI
{
    /// <summary>
    /// A persistent UI overlay that displays status indicators, text labels, and tooltips
    /// for any system or component. Designed to remain visible independently of other
    /// UI elements, providing real-time feedback to the user.
    /// </summary>
    /// <remarks>This component is attached to a player via DesktopPlayer.prefab./></remarks>
    public class UIOverlay : PlatformDependentComponent
    {
        /// <summary>
        /// Prefab for the <see cref="UIOverlay"/>.
        /// </summary>
        private const string uiOverlayPrefab = UIPrefabFolder + "UIOverlay";

        /// <summary>
        /// The game object instantiated for the <see cref="uiOverlayPrefab"/>.
        /// </summary>
        private GameObject overlayGameObject;

        /// <summary>
        /// Color used for active states indicators.
        /// </summary>
        private static readonly Color activeColor = Color.green;

        /// <summary>
        /// Color used for inactive states indicators.
        /// </summary>
        private static readonly Color inactiveColor = Color.grey;

        /// <summary>
        /// Color used for the indicator of a system that is starting.
        /// </summary>
        private static readonly Color startingColor = Color.yellow;

        /// <summary>
        /// Represents a generic UI status element consisting of:
        /// - a container GameObject controlling visibility,
        /// - a text label used as an indicator, and
        /// - an optional tooltip.
        ///
        /// This struct provides utility logic to update the visual state
        /// of the indicator and to synchronize the tooltip message accordingly.
        /// It is intended for lightweight status representations in persistent UI overlays.
        /// </summary>
        private struct StatusIndicator
        {
            /// <summary>
            /// The GameObject that contains all UI elements belonging to this status indicator.
            /// Toggling its active state controls the overall visibility of the indicator.
            /// </summary>
            public GameObject Container;

            /// <summary>
            /// The visual text element representing the status. The text's color indicates
            /// whether the associated system is active or inactive.
            /// </summary>
            public TextMeshProUGUI Text;

            /// <summary>
            /// Optional tooltip shown when the user hovers over the indicator.
            /// The tooltip text is automatically updated to reflect the current state.
            /// </summary>
            public UIHoverTooltip Tooltip;

            /// <summary>
            /// Display label used to construct the tooltip message.
            /// For example: "Body Animator", "LiveKit", or any other system name.
            /// </summary>
            public string Label;

            /// <summary>
            /// Updates the text color and tooltip message of the status indicator.
            /// </summary>
            /// <param name="active">If true, sets the indicator to the active state; otherwise to inactive.</param>
            /// <param name="activeColor">The color used when the indicator is active.</param>
            /// <param name="inactiveColor">The color used when the indicator is inactive.</param>
            public readonly void SetActive(bool active, Color activeColor, Color inactiveColor)
            {
                if (Text != null)
                {
                    Text.color = active ? activeColor : inactiveColor;
                }
                if (Tooltip != null)
                {
                    Tooltip.Message = $"{Label} {(active ? "active" : "inactive")}";
                }
            }

            /// <summary>
            /// Shows or hides the entire status indicator.
            /// This affects the container root object and therefore all of its child UI elements.
            /// </summary>
            /// <param name="visible">True to make the indicator visible, false to hide it.</param>
            public readonly void ShowContainer(bool visible)
            {
                if (Container != null)
                {
                    Container.SetActive(visible);
                }
            }
        }

        #region Webcam Overlay Fields
        /// <summary>
        /// Status indicator for the BodyAnimator.
        /// </summary>
        private static StatusIndicator bodyAnimator;

        /// <summary>
        /// Status indicator for the LiveKit video system.
        /// </summary>
        private static StatusIndicator livekitVideo;

        /// <summary>
        /// Status indicator for the LiveKit audio system.
        /// </summary>
        private static StatusIndicator livekitAudio;

        /// <summary>
        /// The main webcam status icon. Its color reflects whether the webcam is active.
        /// </summary>
        private static TextMeshProUGUI webcamStatus;

        /// <summary>
        /// A slash overlay drawn across the webcam icon. Enabled when the webcam is inactive;
        /// hidden when the webcam is active.
        /// </summary>
        private static GameObject webcamSlashOverlay;
        #endregion

        /// <summary>
        /// Initializes the UI overlay for desktop platforms.
        /// Instantiates the overlay prefab, attaches it to the main canvas,
        /// and registers all status indicators and tooltip components used by the overlay.
        /// </summary>
        protected override void StartDesktop()
        {
            overlayGameObject = PrefabInstantiator.InstantiatePrefab(uiOverlayPrefab, Canvas.transform, false);
            RegisterWebcamOverlay(overlayGameObject);
            RegisterTranscriptionOverlay(overlayGameObject);
        }

        #region Webcam Overlay Methods
        /// <summary>
        /// Locates and initializes all UI elements inside the WebcamUIOverlay section of the prefab.
        /// This includes the webcam indicator, its slash overlay, and the BodyAnimator and Livekit
        /// status blocks including their tooltips.
        ///
        /// After initialization, all indicators are set to their inactive visual state.
        /// </summary>
        /// <param name="overlayGameObject">The object from which to retrieve the WebcamUIOverlay
        /// descendant.</param>
        private static void RegisterWebcamOverlay(GameObject overlayGameObject)
        {
            GameObject webcamOverlay = overlayGameObject.FindDescendant("WebcamUIOverlay");

            webcamStatus = webcamOverlay.FindDescendant("WebcamStatus").GetComponent<TextMeshProUGUI>();
            webcamSlashOverlay = webcamOverlay.FindDescendant("WebcamStatusSlash");

            GameObject bodyAnimatorObj = webcamOverlay.FindDescendant("BodyAnimatorStatus");
            bodyAnimator = new StatusIndicator
            {
                Container = bodyAnimatorObj,
                Text = bodyAnimatorObj.GetComponent<TextMeshProUGUI>(),
                Tooltip = bodyAnimatorObj.GetComponent<UIHoverTooltip>(),
                Label = "Body Animator"
            };

            GameObject livekitObj = webcamOverlay.FindDescendant("LiveKitStatus");
            livekitVideo = new StatusIndicator
            {
                Container = livekitObj,
                Text = livekitObj.GetComponent<TextMeshProUGUI>(),
                Tooltip = livekitObj.GetComponent<UIHoverTooltip>(),
                Label = "LiveKit"
            };

            GameObject livekitAudioObj = webcamOverlay.FindDescendant("LiveKitMicrophoneStatus");
            livekitAudio = new StatusIndicator
            {
                Container = livekitAudioObj,
                Text = livekitAudioObj.GetComponent<TextMeshProUGUI>(),
                Tooltip = livekitAudioObj.GetComponent<UIHoverTooltip>(),
                Label = "Livekit Audio"
            };

            webcamSlashOverlay.GetComponent<TextMeshProUGUI>().color = inactiveColor;
            DeactivateWebcam();
            SetBodyAnimatorActive(false);
            SetLiveKitActive(false);
            SetLiveKitAudioActive(false);
        }

        /// <summary>
        /// Sets the webcam indicator to its inactive state.
        /// Hides the related system indicators, since they are only relevant
        /// when the webcam is enabled.
        /// </summary>
        public static void DeactivateWebcam()
        {
            webcamStatus.color = inactiveColor;
            webcamSlashOverlay.SetActive(true);
            bodyAnimator.ShowContainer(false);
            livekitVideo.ShowContainer(false);
        }

        /// <summary>
        /// Sets the webcam indicator to its active state.
        /// Shows the related system indicators so that their status can be displayed.
        /// </summary>
        public static void ActivateWebcam()
        {
            webcamStatus.color = activeColor;
            webcamSlashOverlay.SetActive(false);
            bodyAnimator.ShowContainer(true);
            livekitVideo.ShowContainer(true);
        }

        /// <summary>
        /// Updates the BodyAnimator status indicator and ensures its container is visible.
        /// </summary>
        private static void SetBodyAnimatorActive(bool active)
        {
            bodyAnimator.SetActive(active, activeColor, inactiveColor);
        }

        /// <summary>
        /// Updates the LiveKit status indicator and ensures its container is visible.
        /// </summary>
        private static void SetLiveKitActive(bool active)
        {
            livekitVideo.SetActive(active, activeColor, inactiveColor);
        }

        /// <summary>
        /// Toggles the BodyAnimator status indicator.
        /// If the indicator is currently active, it will be set to inactive, and vice versa.
        /// The text color and tooltip message are updated accordingly.
        /// </summary>
        public static void ToggleBodyAnimator()
        {
            bool isActive = bodyAnimator.Text.color == activeColor;
            bodyAnimator.SetActive(!isActive, activeColor, inactiveColor);
        }

        /// <summary>
        /// Toggles the LiveKit status indicator.
        /// If the indicator is currently active, it will be set to inactive, and vice versa.
        /// The text color and tooltip message are updated accordingly.
        /// </summary>
        public static void ToggleLiveKit()
        {
            bool isActive = livekitVideo.Text.color == activeColor;
            livekitVideo.SetActive(!isActive, activeColor, inactiveColor);
        }

        /// <summary>
        /// Sets the LiveKit microphone indicator to the given publishing state.
        /// </summary>
        /// <param name="active">Whether microphone audio is being published.</param>
        public static void SetLiveKitAudioActive(bool active)
        {
            livekitAudio.SetActive(active, activeColor, inactiveColor);
        }
        #endregion

        #region Transcription Overlay
        /// <summary>
        /// The name of the game object in the prefab showing the state of the transcription.
        /// </summary>
        private const string transcriptionStatusName = "TranscriptionStatus";

        /// <summary>
        /// The icon whose color shows the state of the transcription;
        /// null if there is no overlay.
        /// </summary>
        private static TextMeshProUGUI transcriptionStatus;

        /// <summary>
        /// The tooltip of <see cref="transcriptionStatus"/>; may be null.
        /// </summary>
        private static UIHoverTooltip transcriptionTooltip;

        /// <summary>
        /// Locates the indicator of the transcription in the prefab and
        /// sets it to <see cref="TranscriptionState.Off"/>.
        /// </summary>
        /// <param name="overlayGameObject">The object from which to retrieve the indicator.</param>
        private static void RegisterTranscriptionOverlay(GameObject overlayGameObject)
        {
            GameObject status = overlayGameObject.FindDescendant(transcriptionStatusName);
            if (status == null)
            {
                Debug.LogWarning($"The UI overlay has no game object named {transcriptionStatusName}. "
                                 + "The state of the transcription will not be shown.\n");
                return;
            }
            transcriptionStatus = status.GetComponent<TextMeshProUGUI>();
            transcriptionTooltip = status.GetComponent<UIHoverTooltip>();
            SetTranscriptionState(TranscriptionState.Off);
        }

        /// <summary>
        /// Shows <paramref name="state"/> as the state of the transcription: grey if it is
        /// off or a start was given up, yellow while it is starting, and green if it is on.
        /// </summary>
        /// <param name="state">The state of the transcription of the local player's voice.</param>
        public static void SetTranscriptionState(TranscriptionState state)
        {
            // There is no indicator before the overlay is created, after
            // it was destroyed, and on platforms other than the desktop.
            if (transcriptionStatus == null)
            {
                return;
            }

            Color color;
            string message;
            switch (state)
            {
                case TranscriptionState.Starting:
                    color = startingColor;
                    message = "Transcription starting";
                    break;
                case TranscriptionState.On:
                    color = activeColor;
                    message = "Transcription on";
                    break;
                case TranscriptionState.Stopping:
                    // Nothing is transcribed anymore; only the loading of the model must end.
                    color = inactiveColor;
                    message = "Transcription off (canceling the start)";
                    break;
                default:
                    color = inactiveColor;
                    message = "Transcription off";
                    break;
            }

            transcriptionStatus.color = color;
            if (transcriptionTooltip != null)
            {
                transcriptionTooltip.Message = message;
            }
        }
        #endregion
    }
}
