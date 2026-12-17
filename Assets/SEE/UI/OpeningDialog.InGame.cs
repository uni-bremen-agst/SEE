using Cysharp.Threading.Tasks;
using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using SEE.Audio;
using SEE.Controls.KeyActions;
using SEE.Controls.Players;
using SEE.Game;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// The start-scene controller lives on the persistent NetworkManager object and also
    /// owns the second, in-game instance of OpeningMenuView after startup completes.
    /// </summary>
    internal partial class OpeningDialog
    {
        /// <summary>The persistent controller that handles startup and in-game menu requests, or null if absent.</summary>
        internal static OpeningDialog Instance { get; private set; }

        /// <summary>Whether the existing settings shortcut requested the pause menu during this frame.</summary>
        private bool pauseRequested;

        /// <summary>Whether keyboard shortcuts were enabled at the beginning of this controller's update.</summary>
        private bool shortcutsWereEnabled;

        /// <summary>Whether the user cancelled the pending session change.</summary>
        private bool cancelSessionChange;

        /// <summary>Whether session cleanup has finished and the replacement connection is being prepared.</summary>
        private bool sessionConnectionStarted;

        /// <summary>Whether this controller owns saved player-input and cursor state.</summary>
        private bool inputCaptured;

        /// <summary>The last frame in which the pause menu opened or closed, or -1 before its first transition.</summary>
        private int menuTransitionFrame = -1;

        /// <summary>The cursor lock mode to restore when returning to gameplay.</summary>
        private CursorLockMode previousCursorLock;

        /// <summary>The cursor visibility to restore when returning to gameplay.</summary>
        private bool previousCursorVisible;

        /// <summary>The local movement component suspended by the pause menu, or null if none was found.</summary>
        private DesktopPlayerMovement suspendedMovement;

        /// <summary>Whether the suspended movement component was enabled before opening the menu.</summary>
        private bool movementWasEnabled;

        /// <summary>The temporary camera used while no gameplay scene is loaded, or null if none exists.</summary>
        private Camera transitionCamera;

        /// <summary>Routes the old settings shortcut to the same pause menu.</summary>
        /// <returns>True if a controller accepted the request; false if no controller exists.</returns>
        internal static bool RequestPauseMenu()
        {
            if (Instance == null)
            {
                return false;
            }
            Instance.pauseRequested = true;
            return true;
        }

        /// <summary>Remembers whether shortcuts were enabled before other menu interactions in this frame.</summary>
        private void Update()
        {
            shortcutsWereEnabled = SEEInput.KeyboardShortcutsEnabled;
        }

        /// <summary>Opens the desktop pause menu after existing menus and actions have handled their input.</summary>
        private void LateUpdate()
        {
            bool requested = pauseRequested || Keyboard.current?.escapeKey.wasPressedThisFrame == true;
            pauseRequested = false;
            if (!requested || starting || menuTransitionFrame == Time.frameCount
                || (menu != null && menu.IsVisible) || !shortcutsWereEnabled
                || SEEInput.GameplayInputBlocked
                || !SEEInput.KeyboardShortcutsEnabled || KeyBindings.EscapeConsumedFrame == Time.frameCount
                || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsConnectedClient
                || LocalPlayer.Instance == null || UserSetting.Instance.InputType != PlayerInputType.DesktopPlayer
                || PauseMenuGuard.IsAnotherMenuOpen())
            {
                return;
            }
            GameObject selection = EventSystem.current?.currentSelectedGameObject;
            if (selection != null && selection.TryGetComponent<TMPro.TMP_InputField>(out TMPro.TMP_InputField input) && input.isFocused)
            {
                return;
            }
            OpenPauseMenu();
        }

        /// <summary>Captures input and shows the shared pause view for the connected local desktop player.</summary>
        /// <remarks>A local player and user settings must exist before this method is called.</remarks>
        private void OpenPauseMenu()
        {
            previousCursorLock = Cursor.lockState;
            previousCursorVisible = Cursor.visible;
            inputCaptured = true;
            suspendedMovement = LocalPlayer.Instance.GetComponentInChildren<DesktopPlayerMovement>();
            movementWasEnabled = suspendedMovement != null && suspendedMovement.enabled;
            if (suspendedMovement != null)
            {
                suspendedMovement.enabled = false;
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (menu == null)
            {
                UserSetting settings = UserSetting.Instance;
                menu = gameObject.AddComponent<OpeningMenuView>();
                menu.Initialize(settings, settings.InputType, OpeningMenuConnection.FromSettings(settings),
                    RequestSessionChange, AudioManagerImpl.Instance(), CancelNetwork,
                    OpeningMenuMode.InGame, ResumeGameplay, OpenAdditionalSettings);
            }
            menuTransitionFrame = Time.frameCount;
            menu.OpenHome();
        }

        /// <summary>Hides the pause view and restores the player-input state captured when it opened.</summary>
        private void ResumeGameplay()
        {
            menu.SetVisible(false);
            menuTransitionFrame = Time.frameCount;
            RestorePlayerInput();
        }

        /// <summary>Releases gameplay input and restores captured movement and cursor state, if any.</summary>
        private void RestorePlayerInput()
        {
            if (!inputCaptured)
            {
                return;
            }
            SEEInput.GameplayInputBlocked = false;
            if (suspendedMovement != null)
            {
                suspendedMovement.enabled = movementWasEnabled;
            }
            Cursor.lockState = previousCursorLock;
            Cursor.visible = previousCursorVisible;
            inputCaptured = false;
        }

        /// <summary>Opens the existing runtime settings while retaining ownership of gameplay input.</summary>
        private void OpenAdditionalSettings()
        {
            SettingsMenu additional = FindAnyObjectByType<SettingsMenu>();
            if (additional != null)
            {
                menu.SetVisible(false);
                SEEInput.GameplayInputBlocked = true;
                additional.OpenFromPauseMenu(() => menu.OpenSettings());
            }
        }

        /// <summary>Validates the current connection draft and asks the user to confirm a session change.</summary>
        /// <param name="host">Whether the replacement session should be hosted locally.</param>
        private void RequestSessionChange(bool host)
        {
            if (starting || !menu.TryReadConnection(out _))
            {
                return;
            }
            menu.ConfirmSessionChange(host, () => StartNetwork(host));
        }

        /// <summary>Completes cleanup even if cancellation arrives while shutdown or unloading is pending.</summary>
        /// <param name="host">Whether to host the replacement session rather than join another host.</param>
        /// <param name="draft">The non-null, validated connection draft to apply after cleanup.</param>
        /// <returns>An enumerator waiting for shutdown, scene unloading and connection preparation.</returns>
        private IEnumerator PrepareSessionChange(bool host, OpeningMenuConnection draft)
        {
            UserSetting settings = UserSetting.Instance;
            PlayerInputType nextInput = menu.SelectedInputType;
            VoiceChatSystems nextVoice = menu.SelectedVoiceChat;
            List<Scene> oldScenes = new();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                oldScenes.Add(SceneManager.GetSceneAt(i));
            }
            bool shutdownFailed = false;
            try
            {
                VoiceChat.EndVoiceChat(settings.VoiceChat);
            }
            catch (Exception exception)
            {
                NetworkCallBack(false, exception.Message);
                yield break;
            }
            yield return settings.Network.StopSessionAsync().ToCoroutine(exception =>
            {
                shutdownFailed = true;
                NetworkCallBack(false, exception.Message);
            });
            if (shutdownFailed)
            {
                yield break;
            }

            // A neutral scene prevents previous in-scene objects/additive scenes from
            // being reused when joining another server running the same game scene.
            Scene transition = SceneManager.CreateScene($"SEE Session Transition {Time.frameCount}");
            SceneManager.SetActiveScene(transition);
            if (transitionCamera != null)
            {
                Destroyer.Destroy(transitionCamera.gameObject);
            }
            GameObject cameraObject = new("Session Transition Camera", typeof(Camera));
            cameraObject.transform.SetParent(transform, false);
            transitionCamera = cameraObject.GetComponent<Camera>();
            transitionCamera.clearFlags = CameraClearFlags.SolidColor;
            transitionCamera.backgroundColor = new Color(0.055f, 0.06f, 0.065f);
            transitionCamera.cullingMask = 0;
            foreach (Scene scene in oldScenes)
            {
                if (scene.IsValid() && scene.isLoaded)
                {
                    yield return SceneManager.UnloadSceneAsync(scene);
                }
            }
            if (cancelSessionChange)
            {
                NetworkCallBack(false, "Connection cancelled. The previous session has ended.");
                yield break;
            }

            try
            {
                draft.ApplyTo(settings, host);
                settings.VoiceChat = nextVoice;
                settings.InputType = nextInput;
            }
            catch (Exception exception)
            {
                NetworkCallBack(false, exception.Message);
                yield break;
            }
            SceneManager.sceneLoaded -= OnSessionSceneLoaded;
            SceneManager.sceneLoaded += OnSessionSceneLoaded;
            sessionConnectionStarted = true;
            yield return PrepareNetwork(host);
        }

        /// <summary>Releases the transition camera and starts voice chat when the gameplay scene loads.</summary>
        /// <param name="scene">The scene that has finished loading.</param>
        /// <param name="_">The unused scene-loading mode supplied by Unity.</param>
        private void OnSessionSceneLoaded(Scene scene, LoadSceneMode _)
        {
            if (scene.name != UserSetting.Instance.Network.GameScene)
            {
                return;
            }
            SceneManager.sceneLoaded -= OnSessionSceneLoaded;
            if (transitionCamera != null)
            {
                Destroyer.Destroy(transitionCamera.gameObject);
            }
            VoiceChat.StartVoiceChat(UserSetting.Instance.VoiceChat);
        }

        /// <summary>Waits for the replacement local player before restoring gameplay input.</summary>
        /// <returns>An enumerator waiting for player creation, cancellation or the readiness timeout.</returns>
        private IEnumerator FinishSessionChange()
        {
            float deadline = Time.realtimeSinceStartup + 30;
            while (starting && !cancelSessionChange && LocalPlayer.Instance == null
                && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            if (!starting || cancelSessionChange)
            {
                yield break;
            }
            starting = false;
            sessionConnectionStarted = false;
#if ENABLE_VR
            pendingXRManager = null;
#endif
            if (LocalPlayer.Instance == null)
            {
                menu.ShowConnection();
                menu.ShowError("The session started, but the local player is not ready. Retry hosting or joining.");
                yield break;
            }
            menu.SetVisible(false);
            menuTransitionFrame = Time.frameCount;
            RestorePlayerInput();
        }

        /// <summary>Detaches scene callbacks and releases captured input and pending XR resources.</summary>
        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSessionSceneLoaded;
            RestorePlayerInput();
            if (Instance == this)
            {
                Instance = null;
            }
#if ENABLE_VR
            ReleasePendingXR();
#endif
        }
    }
}
