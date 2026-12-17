using System;
using System.Collections;
using System.IO;
using Unity.Netcode;
using UnityEngine;
#if ENABLE_VR
using UnityEngine.XR.Management;
#endif
using SEE.Audio;
using SEE.UI.Notification;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Connects the shared startup and pause menus to SEE's network and user-settings services.
    /// </summary>
    /// <remarks>
    /// Attached to the persistent NetworkManager object in SEEStart. Creates the startup view and
    /// the in-game pause view as desktop interfaces, including when preparing a subsequent VR session.
    /// It runs after <see cref="UserSetting"/> so the draft includes environment and command-line overrides.
    /// </remarks>
    [DefaultExecutionOrder(1)]
    internal partial class OpeningDialog : MonoBehaviour
    {
        /// <summary>
        /// The startup or in-game view currently owned by this controller, or null between views.
        /// </summary>
        private OpeningMenuView menu;

        /// <summary>
        /// Whether a network startup is pending and duplicate requests must be ignored.
        /// </summary>
        private bool starting;

        /// <summary>
        /// The XR preparation coroutine to stop when startup is cancelled.
        /// </summary>
        private Coroutine networkPreparation;

#if ENABLE_VR
        /// <summary>
        /// The XR manager initialized by this dialog and awaiting transfer to the player's rig.
        /// </summary>
        private XRManagerSettings pendingXRManager;
#endif

        /// <summary>
        /// Disables this dialog if the scene has no user settings.
        /// </summary>
        private void Awake()
        {
            Instance = this;
            if (UserSetting.Instance == null)
            {
                Debug.LogWarning($"{nameof(OpeningDialog)} requires a {nameof(UserSetting)} component.\n");
                enabled = false;
            }
        }

        /// <summary>
        /// Restores the configuration and constructs the startup menu.
        /// </summary>
        private void Start()
        {
            if (NetworkManager.Singleton.IsServer)
            {
                return;
            }

            OpeningMenuDisplaySettings.Restore();
            UserSetting settings = UserSetting.Instance;
            PlayerInputType inputType = settings.InputType;
            OpeningMenuConnection connection = OpeningMenuConnection.FromSettings(settings);
            settings.InputType = PlayerInputType.DesktopPlayer;
            menu = gameObject.AddComponent<OpeningMenuView>();
            menu.Initialize(settings, inputType, connection, StartNetwork, AudioManagerImpl.Instance(), CancelNetwork);
        }

        /// <summary>
        /// Validates and saves the draft, then starts the selected network mode once.
        /// </summary>
        /// <param name="host">Whether to start a host rather than connect as a client.</param>
        private void StartNetwork(bool host)
        {
            if (starting || menu == null)
            {
                return;
            }

            try
            {
                if (menu.Mode == OpeningMenuMode.InGame)
                {
                    if (!menu.TryReadConnection(out OpeningMenuConnection draft))
                    {
                        return;
                    }
                    starting = true;
                    cancelSessionChange = false;
                    menu.ShowLoading(host);
                    networkPreparation = StartCoroutine(PrepareSessionChange(host, draft));
                    return;
                }
                if (!menu.TryApplyConnection())
                {
                    return;
                }

                starting = true;
                menu.ShowLoading(host);
                networkPreparation = StartCoroutine(PrepareNetwork(host));
            }
            catch (Exception exception)
            {
                NetworkCallBack(false, exception.Message);
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Prepares the selected XR provider before spawning a VR player.
        /// </summary>
        /// <param name="host">Whether to start hosting after initialization.</param>
        /// <returns>An enumerator waiting for XR, if requested.</returns>
        private IEnumerator PrepareNetwork(bool host)
        {
#if ENABLE_VR
            if (menu.SelectedInputType == PlayerInputType.VRPlayer)
            {
                // Render the loading panel before invoking the XR runtime.
                yield return null;
                if (!TryPrepareXR(out string error))
                {
                    NetworkCallBack(false, error);
                    yield break;
                }
            }
#endif
            BeginNetwork(host);
            yield break;
        }

        /// <summary>
        /// Cancels XR preparation or an active connection attempt and restores the connection form.
        /// </summary>
        private void CancelNetwork()
        {
            if (!starting)
            {
                return;
            }

            if (menu != null && menu.Mode == OpeningMenuMode.InGame)
            {
                cancelSessionChange = true;
                if (sessionConnectionStarted)
                {
                    UserSetting.Instance.Network.CancelStartup();
                    if (starting)
                    {
                        NetworkCallBack(false, "Connection cancelled. The previous session has ended.");
                    }
                }
                return;
            }

            if (networkPreparation != null)
            {
                StopCoroutine(networkPreparation);
                networkPreparation = null;
            }

            UserSetting.Instance.Network.CancelStartup();
            if (starting)
            {
                // XR preparation may have been cancelled before the network received its callback.
                NetworkCallBack(false, "Connection cancelled.");
            }
        }

#if ENABLE_VR
        /// <summary>
        /// Initializes the XR loader. The player's XR rig starts its subsystems after spawning.
        /// </summary>
        /// <param name="error">The failure message, or an empty string on success.</param>
        /// <returns>Whether an XR loader is ready to use.</returns>
        private bool TryPrepareXR(out string error)
        {
            XRManagerSettings manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
            if (manager == null || manager.activeLoaders.Count == 0)
            {
                error = "No XR provider is configured. Enable an XR provider before starting in VR.";
                return false;
            }

            if (manager.activeLoader == null)
            {
                pendingXRManager = manager;
                try
                {
                    manager.InitializeLoaderSync();
                }
                catch (Exception exception)
                {
                    error = exception.Message;
                    Debug.LogException(exception);
                    return false;
                }
            }

            error = manager.activeLoader == null
                ? "The XR provider could not start. Check the headset connection and XR runtime."
                : string.Empty;
            return error.Length == 0;
        }

        /// <summary>
        /// Deinitializes an XR loader that this dialog prepared without starting a game.
        /// </summary>
        private void ReleasePendingXR()
        {
            XRManagerSettings manager = pendingXRManager;
            pendingXRManager = null;
            if (manager != null && manager.isInitializationComplete)
            {
                manager.DeinitializeLoader();
            }
        }

#endif

        /// <summary>
        /// Applies the selected input type before the network can spawn the local avatar.
        /// </summary>
        /// <param name="host">Whether to start a host.</param>
        private void BeginNetwork(bool host)
        {
            try
            {
                UserSetting settings = UserSetting.Instance;
                PlayerInputType inputType = menu.SelectedInputType;
#if !ENABLE_VR
                if (inputType == PlayerInputType.VRPlayer)
                {
                    inputType = PlayerInputType.DesktopPlayer;
                }
#endif
                settings.InputType = inputType;
                try
                {
                    settings.Save();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Debug.LogWarning($"Could not save the startup settings. This session will use the selected settings. {exception.Message}\n", this);
                }

                if (host)
                {
                    settings.Network.StartHost(NetworkCallBack);
                }
                else
                {
                    settings.Network.StartClient(NetworkCallBack);
                }
            }
            catch (Exception exception)
            {
                NetworkCallBack(false, exception.Message);
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Hides the menu after success or restores the form after a startup failure.
        /// </summary>
        /// <param name="success">Whether the network started successfully.</param>
        /// <param name="message">The network's result message.</param>
        private void NetworkCallBack(bool success, string message)
        {
            if (menu != null && menu.Mode == OpeningMenuMode.InGame && success)
            {
                StartCoroutine(FinishSessionChange());
                return;
            }
            starting = false;
#if ENABLE_VR
            if (success)
            {
                pendingXRManager = null;
            }
            else
            {
                ReleasePendingXR();
            }
#endif
            if (menu == null)
            {
                return;
            }

            if (success)
            {
                menu.SetVisible(false);
                Destroyer.Destroy(menu);
                menu = null;
            }
            else
            {
                sessionConnectionStarted = false;
                UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSessionSceneLoaded;
                UserSetting.Instance.InputType = PlayerInputType.DesktopPlayer;
                menu.ShowConnection();
                menu.ShowError(message);
                ShowNotification.Error("Network problem", message, log: false);
            }
        }
    }
}
