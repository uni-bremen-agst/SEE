using Michsky.MUIP;
using System;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using SEE.Game;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>The context in which the shared menu is displayed.</summary>
    internal enum OpeningMenuMode
    {
        /// <summary>The startup menu displayed before connecting to a session.</summary>
        StartMenu,

        /// <summary>The pause menu displayed over an existing or transitioning gameplay session.</summary>
        InGame
    }

    /// <summary>In-game navigation for the same view used by the start screen.</summary>
    internal partial class OpeningMenuView
    {
        /// <summary>The context selected when this view was initialized.</summary>
        internal OpeningMenuMode Mode { get; private set; }

        /// <summary>Whether this view was initialized as an in-game pause menu.</summary>
        private bool IsInGame => Mode == OpeningMenuMode.InGame;

        /// <summary>The optional callback that restores gameplay after the menu requests Resume.</summary>
        private Action resumeRequested;

        /// <summary>The optional callback that opens the existing runtime settings.</summary>
        private Action additionalSettingsRequested;

        /// <summary>The callback invoked after confirming the currently proposed session change, or null.</summary>
        private Action confirmedSessionChange;

        /// <summary>The input mode selected for the next session without changing the active player.</summary>
        private PlayerInputType pendingInputType;

        /// <summary>The confirmation screen for session changes, or null in startup mode.</summary>
        private RectTransform sessionConfirmation;

        /// <summary>The warning describing the proposed session change, or null in startup mode.</summary>
        private TextMeshProUGUI sessionWarning;

        /// <summary>The Resume button, or null in startup mode.</summary>
        private ButtonManager resumeButton;

        /// <summary>The frame when the view last opened, or -1 before its first opening.</summary>
        private int openedFrame = -1;

        /// <summary>Whether this view currently receives input.</summary>
        internal bool IsVisible => canvas != null && canvas.gameObject.activeInHierarchy;

        /// <summary>The voice provider selected for the next session.</summary>
        internal VoiceChatSystems SelectedVoiceChat => selectedVoiceChat;

        /// <summary>Shows the pause menu without applying the connection draft.</summary>
        internal void OpenHome()
        {
            openedFrame = Time.frameCount;
            SelectedInputType = userSettings.InputType;
            RefreshConnection(OpeningMenuConnection.FromSettings(userSettings));
            ShowHome();
            SetVisible(true);
        }

        /// <summary>Returns from the legacy runtime options to the shared settings page.</summary>
        internal void OpenSettings()
        {
            openedFrame = Time.frameCount;
            ShowSettings(0);
            SetVisible(true);
        }

        /// <summary>Requests gameplay resumption if a connected local player exists and settings can be saved.</summary>
        private void RequestResume()
        {
            if (IsInGame && CanResume && SaveSettings())
            {
                resumeRequested?.Invoke();
            }
        }

        /// <summary>Whether a connected local player is available for gameplay resumption.</summary>
        private static bool CanResume => NetworkManager.Singleton != null
            && NetworkManager.Singleton.IsConnectedClient && LocalPlayer.Instance != null;

        /// <summary>Updates the Resume button's availability to reflect the current connection.</summary>
        private void RefreshResumeButton()
        {
            if (resumeButton != null)
            {
                resumeButton.Interactable(CanResume);
            }
        }

        /// <summary>Builds the confirmation screen and additional-settings action for an in-game view.</summary>
        /// <param name="parent">The non-null menu canvas transform that will contain the confirmation screen.</param>
        private void BuildSessionConfirmation(Transform parent)
        {
            if (!IsInGame)
            {
                return;
            }
            sessionConfirmation = Screen("SessionConfirmation", parent);
            RectTransform panel = Rect("Panel", sessionConfirmation, 0, 100, 1600, 600);
            Image(panel, panelColor);
            Label(panel, "Switch session?", 64, 40, 1472, 80, 48, FontStyles.Bold);
            sessionWarning = Label(panel, "", 64, 160, 1472, 240, 32);
            sessionWarning.textWrappingMode = TextWrappingModes.Normal;
            Button(panel, "CancelSessionChangeButton", "Cancel", 64, 450, 470, 82, ShowConnection);
            Button(panel, "ConfirmSessionChangeButton", "Continue", 1066, 450, 470, 82,
                   () => confirmedSessionChange?.Invoke(), true);

            if (additionalSettingsRequested != null)
            {
                Button(settings, "AdditionalSettingsButton", "Additional in-game settings", 1050, 810, 550, 72,
                       () => additionalSettingsRequested.Invoke());
            }
        }

        /// <summary>Confirms a destructive session change while leaving the current session intact.</summary>
        /// <param name="hosting">Whether the proposed replacement session will be hosted locally.</param>
        /// <param name="onConfirmed">The callback invoked by Continue, or null if no action is required.</param>
        /// <remarks>This view must be initialized in in-game mode before requesting confirmation.</remarks>
        internal void ConfirmSessionChange(bool hosting, Action onConfirmed)
        {
            confirmedSessionChange = onConfirmed;
            string hostWarning = NetworkManager.Singleton != null && NetworkManager.Singleton.IsHost
                ? " All connected clients will also be disconnected." : string.Empty;
            sessionWarning.text = (hosting ? "Start a new hosted session?" : "Join another session?")
                + "\n\nYour current connection will end. The current session state will not be transferred."
                + hostWarning;
            Show(sessionConfirmation);
        }

        /// <summary>Recreates a temporary input module if the player's EventSystem was unloaded.</summary>
        private void EnsureMenuEventSystem()
        {
            if (menuEventSystem != null && EventSystem.current != null
                && EventSystem.current.gameObject != menuEventSystem)
            {
                Destroyer.Destroy(menuEventSystem);
                menuEventSystem = null;
            }
            if (EventSystem.current == null)
            {
                if (menuEventSystem == null)
                {
                    menuEventSystem = new("Menu EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                    menuEventSystem.transform.SetParent(transform, false);
                }
                menuEventSystem.SetActive(true);
            }
        }
    }
}
