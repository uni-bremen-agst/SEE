using Cysharp.Threading.Tasks;
using Michsky.MUIP;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using SEE.Audio;
using SEE.Controls.KeyActions;
using SEE.Extensions;
using SEE.Game;
using SEE.Net.Actions;
using SEE.Tools.LiveKit;
using SEE.Tools.MeetingSecretary;
using SEE.UI.Extensions;
using SEE.UI.Menu;
using SEE.UI.Notification;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Handles the user interactions with the settings menu.
    /// </summary>
    /// <remarks>This component is attached to a player via DesktopPlayer.prefab.</remarks>
    public class SettingsMenu : PlatformDependentComponent, IMenuVisibility
    {
        /// <summary>Whether the existing settings panels are open on behalf of the shared pause menu.</summary>
        private bool additionalSettingsOpen;

        /// <summary>The optional callback returning to the pause settings when these panels close.</summary>
        private Action additionalSettingsClosed;

        /// <summary>The panel names in the existing settings prefab that belong to this menu.</summary>
        private static readonly string[] legacyPanelNames = { "SettingsPanel", "KeybindingsPanel", "AudioSettingsPanel", "VideoPanel", "ExitPanel" };

        /// <summary>Whether these settings currently take priority over opening the pause menu.</summary>
        bool IMenuVisibility.IsVisible => additionalSettingsOpen;

        /// <summary>Keeps existing runtime-only options accessible from the shared pause settings.</summary>
        /// <param name="onClosed">The callback invoked after these settings close, or null if none is needed.</param>
        /// <remarks>The desktop settings prefab must have been initialized before opening its panels.</remarks>
        internal void OpenFromPauseMenu(Action onClosed)
        {
            additionalSettingsOpen = true;
            additionalSettingsClosed = onClosed;
            HideLegacyPanels();
            settingsMenuGameObject.transform.Find("SettingsPanel").gameObject.SetActive(true);
        }

        /// <summary>Hides all panels belonging to the existing settings prefab.</summary>
        private void HideLegacyPanels()
        {
            foreach (string panel in legacyPanelNames)
            {
                settingsMenuGameObject.transform.Find(panel).gameObject.SetActive(false);
            }
        }

        /// <summary>Hides the runtime settings and invokes their return callback once.</summary>
        private void CloseAdditionalSettings()
        {
            HideLegacyPanels();
            additionalSettingsOpen = false;
            Action onClosed = additionalSettingsClosed;
            additionalSettingsClosed = null;
            onClosed?.Invoke();
        }

        /// <summary>
        /// Prefab for the <see cref="SettingsMenu"/>.
        /// </summary>
        private const string settingsPrefab = UIPrefabFolder + "SettingsMenu";

        /// <summary>
        /// Prefab for the keyBindingContent.
        /// </summary>
        private const string keyBindingContent = UIPrefabFolder + "KeyBindingContent";

        /// <summary>
        /// Prefab for the ScrollView.
        /// </summary>
        private const string scrollPrefab = UIPrefabFolder + "ScrollPrefab";

        /// <summary>
        /// The game object instantiated for the <see cref="settingsPrefab"/>.
        /// </summary>
        private GameObject settingsMenuGameObject;

        #region Key-Binding
        /// <summary>
        /// A mapping of the short name of the key binding onto the label of the button that allows to
        /// change the binding. This dictionary is used to update the label if the key binding
        /// was changed by the user.
        /// </summary>
        private readonly Dictionary<string, TextMeshProUGUI> shortNameOfBindingToLabel = new();

        /// <summary>
        /// The key binding that gets updated.
        /// </summary>
        private KeyActionDescriptor bindingToRebind;

        /// <summary>
        /// The notification telling the user to press a key to rebind the key binding.
        /// </summary>
        private Notification.Notification bindingNotification;
        #endregion

        #region Audio components
        /// <summary>
        /// The cached audio manager instance.
        /// </summary>
        private AudioManagerImpl audioManager;

        /// <summary>
        /// The toggle that allows to mute the music.
        /// </summary>
        private Toggle musicToggle;

        /// <summary>
        /// The toggle that allows to mute the local sound effects.
        /// </summary>
        private Toggle sfxToggle;

        /// <summary>
        /// The toggle that allows to mute the remote sound effects.
        /// </summary>
        private Toggle remoteSfxToggle;

        /// <summary>
        /// Dropdown for selecting the microphone device to use.
        /// </summary>
        private Dropdown microphoneDropdown;

        /// <summary>
        /// Checkbox whenever echo cancellation should be enabled.
        /// </summary>
        private Toggle echoCancellationToggle;

        /// <summary>
        /// Checkbox whenever noise suppression should be enabled.
        /// </summary>
        private Toggle noiseSuppressionToggle;

        /// <summary>
        /// Checkbox whenever auto gain control should be enabled.
        /// </summary>
        private Toggle autoGainControlToggle;

        /// <summary>
        /// The slider that allows to change the sound effect volume.
        /// </summary>
        private Slider sfxVolumeSlider;

        /// <summary>
        /// The slider that allows to change the music volume.
        /// </summary>
        private Slider musicVolumeSlider;

        /// <summary>
        /// Checkbox that turns the transcription of the local player's voice on and off.
        /// </summary>
        private Toggle transcriptionToggle;

        /// <summary>
        /// Dropdown for selecting the language of the transcription.
        /// </summary>
        private Dropdown transcriptionLanguageDropdown;

        /// <summary>
        /// The component transcribing the voice of the local player; null if there is none.
        /// </summary>
        private VoiceChatTranscriber voiceChatTranscriber;
        #endregion

        #region LiveKit components
        /// <summary>
        /// The input field of the LiveKit URL.
        /// </summary>
        TMP_InputField liveKitURLInputField;

        /// <summary>
        /// The input field of the Token URL.
        /// </summary>
        TMP_InputField tokenURLInputField;

        /// <summary>
        /// The input field of the room name.
        /// </summary>
        TMP_InputField roomNameInputField;
        #endregion

        /// <summary>
        /// Sets the <see cref="keyBindingContent"/> and adds the onClick event
        /// <see cref="ExitGame"/> to the ExitButton.
        /// </summary>
        protected override void StartDesktop()
        {
            KeyBindings.LoadKeyBindings();
            // instantiates the SettingsMenu
            settingsMenuGameObject = PrefabInstantiator.InstantiatePrefab(settingsPrefab, Canvas.transform, false);
            // adds the ExitGame method to the exit button
            settingsMenuGameObject.transform.Find("ExitPanel/Buttons/Content/Exit").gameObject.MustGetComponent<Button>()
                                  .onClick.AddListener(ExitGame);

            InitializeVideoSettings();
            InitializeAudioSettings();
            InitializeKeyBindings();
        }

        /// <summary>
        /// Toggles the settings panel with the Pause button and handles
        /// the case that the user wants to change the key of a keyBinding.
        /// </summary>
        protected override void UpdateDesktop()
        {
            if (additionalSettingsOpen && !legacyPanelNames.Any(panel => settingsMenuGameObject.transform.Find(panel).gameObject.activeSelf))
            {
                CloseAdditionalSettings();
                return;
            }
            if (additionalSettingsOpen && bindingToRebind == null
                && (Keyboard.current?.escapeKey.wasPressedThisFrame == true || KeyBindings.IsPauseMenuShortcutDown()))
            {
                CloseAdditionalSettings();
                return;
            }
            // If the buttonToRebind is not null, the user clicked a button to start the rebinding.
            if (bindingToRebind != null)
            {
                SEEInput.KeyboardShortcutsEnabled = false;
            }
            if (SEEInput.ToggleSettings())
            {
                if (!additionalSettingsOpen && OpeningDialog.RequestPauseMenu())
                {
                    return;
                }
                GameObject settingsPanel = settingsMenuGameObject.transform.Find("SettingsPanel").gameObject;
                GameObject keybindingsPanel = settingsMenuGameObject.transform.Find("KeybindingsPanel").gameObject;
                GameObject audioSettingsPanel = settingsMenuGameObject.transform.Find("AudioSettingsPanel").gameObject;
                GameObject videoPanel = settingsMenuGameObject.transform.Find("VideoPanel").gameObject;
                GameObject exitPanel = settingsMenuGameObject.transform.Find("ExitPanel").gameObject;

                // Hide specific setting panels if they are active
                if (keybindingsPanel.activeSelf)
                {
                    keybindingsPanel.SetActive(false);
                }
                else if (audioSettingsPanel.activeSelf)
                {
                    audioSettingsPanel.SetActive(false);
                }
                else if (videoPanel.activeSelf)
                {
                    videoPanel.SetActive(false);
                }
                else if (exitPanel.activeSelf)
                {
                    exitPanel.SetActive(false);
                }
                // Toggle main settings panel
                else
                {
                    settingsPanel.SetActive(!settingsPanel.activeSelf);
                }
            }
        }

        /// <summary>
        /// Reassigns the binding of the given <paramref name="descriptor"/> to the new Input System control path
        /// after confirming the action with the user.
        /// </summary>
        /// <param name="descriptor">The key binding to reassign.</param>
        /// <param name="bindingPath">The Input System control path to assign, or an empty string to unbind.</param>
        /// <returns>A fire-and-forget task waiting for confirmation and applying the requested binding.</returns>
        private async UniTaskVoid ReassignKeyAsync(KeyActionDescriptor descriptor, string bindingPath)
        {
            bindingToRebind = null;
            EnableKeyboardShortcutsNextFrameAsync().Forget();
            if (bindingNotification != null)
            {
                bindingNotification.Close();
                bindingNotification = null;
            }
            string displayName = KeyBindings.BindingDisplayName(bindingPath);
            string question = string.IsNullOrEmpty(bindingPath)
                ? $"Do you really want to remove the key binding for action \"{descriptor.Name}\"?"
                : $"Do you really want to reassign action \"{descriptor.Name}\" to key {displayName}?";
            if (!await ConfirmDialog.ConfirmAsync(new(question, Title: "Change Key?")))
            {
                return;
            }
            try
            {
                KeyBindings.SetBindingForPath(descriptor, bindingPath);
                shortNameOfBindingToLabel[descriptor.Name].text = displayName;
            }
            catch (KeyMap.KeyBindingsExistsException ex)
            {
                ShowNotification.Error("Key code already bound", ex.Message, log: false);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                // The new binding is already in effect; only saving it failed.
                shortNameOfBindingToLabel[descriptor.Name].text = displayName;
                string change = string.IsNullOrEmpty(bindingPath)
                    ? $"The key binding for action \"{descriptor.Name}\" is now removed"
                    : $"Action \"{descriptor.Name}\" is now bound to key {displayName}";
                ShowNotification.Error("Key binding not saved",
                    $"{change}, but this could not be saved "
                    + $"and will be lost when SEE is restarted: {ex.Message}");
            }
            catch (ArgumentException ex)
            {
                ShowNotification.Error("Key binding not changed", ex.Message);
            }
        }

        /// <summary>
        /// Sets the <see cref="bindingToRebind"/>.
        /// </summary>
        /// <param name="binding">The non-null binding descriptor for the action to rebind.</param>
        private void StartRebindFor(KeyActionDescriptor binding)
        {
            KeyBindings.CancelInteractiveRebind();
            bindingToRebind = binding;
            SEEInput.KeyboardShortcutsEnabled = false;
            bindingNotification = ShowNotification.Info("Bind action to key", "Press a key to bind this action.");
            KeyBindings.StartInteractiveRebind(binding,
                path => ReassignKeyAsync(binding, path).Forget(),
                () =>
                {
                    bindingToRebind = null;
                    EnableKeyboardShortcutsNextFrameAsync().Forget();
                    bindingNotification.Close();
                    bindingNotification = null;
                });
        }

        /// <summary>
        /// Re-enables the keyboard shortcuts in the next frame after a rebind has completed
        /// or was cancelled.
        /// </summary>
        /// <remarks>The rebind operation finishes during the Input System update, before the
        /// <c>Update</c> methods of this frame run. The key the user has just pressed (e.g.,
        /// Escape to cancel) is therefore still reported as pressed in this frame. If the
        /// shortcuts were enabled immediately, that key would also trigger the action it is
        /// currently bound to. If another rebind has started in the meantime, the shortcuts
        /// remain disabled.</remarks>
        /// <returns>A fire-and-forget task waiting for the frame after the rebind operation.</returns>
        private async UniTaskVoid EnableKeyboardShortcutsNextFrameAsync()
        {
            await UniTask.NextFrame();
            if (bindingToRebind == null)
            {
                SEEInput.KeyboardShortcutsEnabled = true;
            }
        }

        /// <summary>
        /// Terminates the application (exits the game).
        /// </summary>
        private static void ExitGame()
        {
#if UNITY_EDITOR
            EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>
        /// Initializes the video settings section of the settings menu, specifically the camera selection dropdown.
        /// This method populates the dropdown with all available webcam devices, restores the previously
        /// selected camera from <see cref="PlayerPrefs"/>, and connects the dropdown's selection event
        /// to the <see cref="WebcamManager.SwitchCamera(int)"/> handler,
        /// and invokes <see cref="InitializeLiveKitSettings"/> to configure LiveKit-related options.
        /// </summary>
        /// <remarks>
        /// - If no webcam devices are found, the dropdown remains uninitialized.
        /// - The first available device is used as a fallback if no previous selection is stored.
        /// - The dropdown is expected to be a child object named "CameraDropdown" within
        ///   <see cref="settingsMenuGameObject"/>.
        /// - The currently selected camera is immediately applied to <see cref="WebcamManager"/>.
        /// - LiveKit settings are initialized afterwards to ensure they are bound to the video settings page.
        /// </remarks>
        private void InitializeVideoSettings()
        {
            Dropdown cameraDropdown = settingsMenuGameObject.FindDescendant("CameraDropdown").MustGetComponent<Dropdown>();
            // Load available cameras and populate the dropdown.
            WebCamDevice[] devices = WebCamTexture.devices;

            if (devices.Length > 0)
            {
                cameraDropdown.options.Clear();
                foreach (WebCamDevice device in devices)
                {
                    cameraDropdown.options.Add(new Dropdown.OptionData(string.IsNullOrEmpty(device.name) ? "Unnamed Camera" : device.name));
                }

                cameraDropdown.value = WebcamManager.ActiveIndex;

                // Add a listener for dropdown changes.
                cameraDropdown.onValueChanged.AddListener(WebcamManager.SwitchCamera);
            }

            InitializeLiveKitSettings();
        }

        /// <summary>
        /// Initializes the LiveKit settings UI in the SettingsMenu.
        /// This includes binding input fields to <see cref="UserSetting.Instance.Video"/>,
        /// setting up connect/disconnect/share buttons, and disabling keyboard shortcuts
        /// while typing in the fields.
        /// </summary>
        private void InitializeLiveKitSettings()
        {
            // InputFields of the LiveKit settings.
            liveKitURLInputField = settingsMenuGameObject.FindDescendant("LiveKitURL")
                .GetComponentInChildren<TMP_InputField>();
            tokenURLInputField = settingsMenuGameObject.FindDescendant("TokenURL")
                .GetComponentInChildren<TMP_InputField>();
            roomNameInputField = settingsMenuGameObject.FindDescendant("RoomName")
                .GetComponentInChildren<TMP_InputField>();

            // Buttons and important GameObjects of the LiveKit settings page.
            ButtonManager share = settingsMenuGameObject.FindDescendant("Share")
                .MustGetComponent<ButtonManager>();
            GameObject connectGO = settingsMenuGameObject.FindDescendant("Connect");
            ButtonManager connect = connectGO.MustGetComponent<ButtonManager>();
            GameObject disconnectGO = settingsMenuGameObject.FindDescendant("Disconnect");
            ButtonManager disconnect = disconnectGO.MustGetComponent<ButtonManager>();
            disconnectGO.SetActive(false);

            if (LocalPlayer.TryGetLiveKitVideoManager(out LiveKitManager liveKitVideoManager))
            {
                UpdateLiveKitSettings();

                // Deactivates the shortcuts while typing.
                DisableShortcutsWhileTyping(liveKitURLInputField);
                DisableShortcutsWhileTyping(tokenURLInputField);
                DisableShortcutsWhileTyping(roomNameInputField);

                // Bind input fields to depending attributes
                liveKitURLInputField.onEndEdit.AddListener(input =>
                {
                    UserSetting.Instance.Video.LiveKitUrl = input;
                    UserSetting.Instance.Save();
                });

                tokenURLInputField.onEndEdit.AddListener(input =>
                {
                    UserSetting.Instance.Video.TokenUrl = input;
                    UserSetting.Instance.Save();
                });

                roomNameInputField.onEndEdit.AddListener(input =>
                {
                    UserSetting.Instance.Video.RoomName = input;
                    UserSetting.Instance.Save();
                });

                share.onClick.AddListener(() =>
                {
                    new LiveKitSettingsNetAction(UserSetting.Instance.Video.LiveKitUrl,
                                                 UserSetting.Instance.Video.TokenUrl,
                                                 UserSetting.Instance.Video.RoomName).Execute();
                });

                connect.onClick.AddListener(() =>
                {
                    StartCoroutine(ConnectRoutine());
                });

                disconnect.onClick.AddListener(() =>
                {
                    liveKitVideoManager.Disconnect();
                    disconnectGO.SetActive(false);
                    connectGO.SetActive(true);
                });
            }

            IEnumerator ConnectRoutine()
            {
                using (LoadingSpinner.ShowIndeterminate("Connecting to LiveKit..."))
                {
                    yield return liveKitVideoManager.StartCoroutine(
                        liveKitVideoManager.FetchTokenAndJoinRoomAsync().ToCoroutine()
                    );

                    while (liveKitVideoManager.ConnectionState == LiveKitManager.ConnectionStatus.Disconnected)
                    {
                        yield return null;
                    }

                    switch (liveKitVideoManager.ConnectionState)
                    {
                        case LiveKitManager.ConnectionStatus.Connected:
                            connectGO.SetActive(false);
                            disconnectGO.SetActive(true);
                            liveKitURLInputField.SetNormalState();
                            roomNameInputField.SetNormalState();
                            tokenURLInputField.SetNormalState();
                            break;
                        case LiveKitManager.ConnectionStatus.TokenFailed:
                            tokenURLInputField.SetErrorState();
                            liveKitURLInputField.SetNormalState();
                            roomNameInputField.SetNormalState();
                            break;
                        case LiveKitManager.ConnectionStatus.RoomConnectionFailed:
                            liveKitURLInputField.SetErrorState();
                            roomNameInputField.SetErrorState();
                            tokenURLInputField.SetNormalState();
                            break;
                    }
                }
            }

            static void DisableShortcutsWhileTyping(TMP_InputField inputField)
            {
                inputField.onSelect.AddListener(input => SEEInput.KeyboardShortcutsEnabled = false);
                inputField.onDeselect.AddListener(input => SEEInput.KeyboardShortcutsEnabled = true);
            }
        }

        /// <summary>
        /// Updates the UI input fields with the current LiveKit configuration
        /// retrieved from the <see cref="UserSetting"/>.
        /// </summary>
        public void UpdateLiveKitSettings()
        {
            if (liveKitURLInputField != null && tokenURLInputField != null && roomNameInputField != null)
            {
                liveKitURLInputField.text = UserSetting.Instance.Video.LiveKitUrl;
                tokenURLInputField.text = UserSetting.Instance.Video.TokenUrl;
                roomNameInputField.text = UserSetting.Instance.Video.RoomName;
            }
        }

        /// <summary>
        /// Initializes the audio settings section of the settings menu.
        /// This method wires up the UI controls (toggles and sliders) for music,
        /// sound effects, and remote sound effects, synchronizes them with the
        /// current <see cref="AudioManagerImpl"/> state, and registers listeners
        /// to update audio settings when the user interacts with the controls.
        /// </summary>
        /// <remarks>
        /// - The method expects child objects named "MusicToggle", "MusicVolumeSlider",
        ///   "SFXToggle", "SFXVolumeSlider", and "RemoteSFXToggle" within
        ///   <see cref="settingsMenuGameObject"/>.
        /// - Initial values are loaded from <see cref="AudioManagerImpl"/>.
        /// - Toggles control muting/unmuting, while sliders adjust volume levels.
        /// - Interactivity of sliders and toggles is updated dynamically based on mute state.
        /// </remarks>

        private void InitializeAudioSettings()
        {
            musicToggle = settingsMenuGameObject.FindDescendant("MusicToggle").MustGetComponent<Toggle>();
            musicVolumeSlider = settingsMenuGameObject.FindDescendant("MusicVolumeSlider").MustGetComponent<Slider>();
            sfxToggle = settingsMenuGameObject.FindDescendant("SFXToggle").MustGetComponent<Toggle>();
            sfxVolumeSlider = settingsMenuGameObject.FindDescendant("SFXVolumeSlider").MustGetComponent<Slider>();
            remoteSfxToggle = settingsMenuGameObject.FindDescendant("RemoteSFXToggle").MustGetComponent<Toggle>();

            microphoneDropdown = settingsMenuGameObject.FindDescendant("MicrophoneSelectDropdown").MustGetComponent<Dropdown>();
            echoCancellationToggle = settingsMenuGameObject.FindDescendant("EchoCancellationToggle").MustGetComponent<Toggle>();
            noiseSuppressionToggle = settingsMenuGameObject.FindDescendant("NoiseSuppressionToggle").MustGetComponent<Toggle>();
            autoGainControlToggle = settingsMenuGameObject.FindDescendant("AutoGainControlToggle").MustGetComponent<Toggle>();

            audioManager = AudioManagerImpl.Instance();
            musicVolumeSlider.value = audioManager.MusicVolume;
            musicVolumeSlider.interactable = !audioManager.MusicMuted;
            musicToggle.isOn = !audioManager.MusicMuted;
            sfxVolumeSlider.value = audioManager.SoundEffectsVolume;
            sfxVolumeSlider.interactable = !audioManager.SoundEffectsMuted;
            sfxToggle.isOn = !audioManager.SoundEffectsMuted;
            remoteSfxToggle.isOn = !audioManager.RemoteSoundEffectsMuted;
            remoteSfxToggle.interactable = !audioManager.SoundEffectsMuted;
            echoCancellationToggle.isOn = VoiceChat.EchoCancellation;
            noiseSuppressionToggle.isOn = VoiceChat.NoiseSuppression;
            autoGainControlToggle.isOn = UserSetting.Instance.Audio.Microphone.AutoGainControl;

            string[] devices = UnityEngine.Microphone.devices;
            microphoneDropdown.options.Clear();
            microphoneDropdown.options.Add(new Dropdown.OptionData("System default"));
            foreach (string mic in devices)
            {
                microphoneDropdown.options.Add(new Dropdown.OptionData(mic));
            }
            microphoneDropdown.SetValueWithoutNotify(System.Array.IndexOf(devices, UserSetting.Instance.Audio.Microphone.MicrophoneDevice) + 1);
            microphoneDropdown.RefreshShownValue();

            microphoneDropdown.onValueChanged.AddListener((value) =>
            {
                string device = value == 0 ? string.Empty : devices[value - 1];
                UserSetting.Instance.Audio.Microphone.MicrophoneDevice = device;
                VoiceChat.ApplyMicrophoneDevice(device, UserSetting.Instance.VoiceChat);
            });

            echoCancellationToggle.onValueChanged.AddListener((value) =>
            {
                VoiceChat.EchoCancellation = value;
            });

            noiseSuppressionToggle.onValueChanged.AddListener((value) =>
            {
                VoiceChat.NoiseSuppression = value;
            });

            autoGainControlToggle.onValueChanged.AddListener((value) =>
            {
                UserSetting.Instance.Audio.Microphone.AutoGainControl = value;
            });

            sfxVolumeSlider.onValueChanged.AddListener((value) =>
            {
                audioManager.SoundEffectsVolume = value;
            });

            musicVolumeSlider.onValueChanged.AddListener((value) =>
            {
                audioManager.MusicVolume = value;
            });

            musicToggle.onValueChanged.AddListener((value) =>
            {
                audioManager.MusicMuted = !value;
                musicVolumeSlider.interactable = value;
            });

            sfxToggle.onValueChanged.AddListener((value) =>
            {
                audioManager.SoundEffectsMuted = !value;
                sfxVolumeSlider.interactable = value;
                remoteSfxToggle.interactable = value;
            });

            remoteSfxToggle.onValueChanged.AddListener((value) =>
            {
                audioManager.RemoteSoundEffectsMuted = !value;
            });

            InitializeTranscriptionSettings();
        }

        /// <summary>
        /// Initializes the controls for the transcription in the audio settings:
        /// the checkbox turning the transcription on and off and the dropdown
        /// for its language.
        /// </summary>
        /// <remarks>
        /// - The method expects child objects named "TranscriptionToggle" and
        ///   "TranscriptionLanguageDropdown" within <see cref="settingsMenuGameObject"/>.
        /// - Whether the transcription is on is not saved; it is off at every start.
        /// - The language is saved; it is used the next time the transcription is started.
        /// </remarks>
        private void InitializeTranscriptionSettings()
        {
            transcriptionToggle = settingsMenuGameObject.FindDescendant("TranscriptionToggle").MustGetComponent<Toggle>();
            transcriptionLanguageDropdown = settingsMenuGameObject.FindDescendant("TranscriptionLanguageDropdown").MustGetComponent<Dropdown>();

            // This menu is part of the desktop player, which is a child of the local player.
            voiceChatTranscriber = GetComponentInParent<VoiceChatTranscriber>();
            if (voiceChatTranscriber == null)
            {
                Debug.LogWarning($"No {nameof(VoiceChatTranscriber)} found in the parents of {name}. "
                                 + "The transcription cannot be turned on in the settings.\n");
                transcriptionToggle.SetIsOnWithoutNotify(false);
                transcriptionToggle.interactable = false;
            }
            else
            {
                ShowTranscriptionState(voiceChatTranscriber.State);
                // The transcription can also be toggled by a keyboard shortcut, and turning it on may fail.
                voiceChatTranscriber.OnStateChanged += ShowTranscriptionState;
                transcriptionToggle.onValueChanged.AddListener((value) =>
                {
                    voiceChatTranscriber.SetActive(value);
                });
            }

            TranscriptionLanguage[] languages = (TranscriptionLanguage[])Enum.GetValues(typeof(TranscriptionLanguage));
            transcriptionLanguageDropdown.options.Clear();
            foreach (TranscriptionLanguage language in languages)
            {
                transcriptionLanguageDropdown.options.Add(new Dropdown.OptionData(language.ToString()));
            }
            transcriptionLanguageDropdown.SetValueWithoutNotify(Array.IndexOf(languages, UserSetting.Instance.Audio.Transcription.Language));
            transcriptionLanguageDropdown.RefreshShownValue();

            transcriptionLanguageDropdown.onValueChanged.AddListener((value) =>
            {
                UserSetting.Instance.Audio.Transcription.Language = languages[value];
                UserSetting.Instance.Save();
            });
        }

        /// <summary>
        /// Checks the <see cref="transcriptionToggle"/> if the transcription is starting
        /// or on, and unchecks it if the transcription is off or a start was given up.
        /// </summary>
        /// <param name="state">The state of the transcription.</param>
        private void ShowTranscriptionState(TranscriptionState state)
        {
            // The toggle is only updated here; the transcription must not be toggled again.
            transcriptionToggle.SetIsOnWithoutNotify(state == TranscriptionState.Starting
                                                     || state == TranscriptionState.On);
        }

        /// <summary>
        /// Stops listening to the <see cref="voiceChatTranscriber"/>.
        /// </summary>
        protected override void OnDestroy()
        {
            // The check for null is Unity's: it is also true if the component was destroyed.
            if (voiceChatTranscriber != null)
            {
                voiceChatTranscriber.OnStateChanged -= ShowTranscriptionState;
            }
            base.OnDestroy();
        }

        /// <summary>
        /// Initializes the key bindings section of the settings menu.
        /// This method creates UI elements for each binding group, displays
        /// their associated actions and current key codes, and registers
        /// listeners to allow rebinding of keys at runtime.
        /// </summary>
        /// <remarks>
        /// - Key bindings are retrieved from <see cref="KeyBindings.AllBindings"/>.
        /// - Each binding group is displayed in a scroll view with a group title.
        /// - For each binding, a content element is instantiated showing the
        ///   action name and the bound key.
        /// - Clicking the key button triggers <see cref="StartRebindFor"/> to
        ///   allow the user to change the binding.
        /// - The method expects prefabs for scroll views and key binding content
        ///   to be available via <see cref="PrefabInstantiator"/>.
        /// </remarks>
        private void InitializeKeyBindings()
        {
            // Displays all bindings grouped by their category.
            foreach (IGrouping<KeyActionCategory, KeyValuePair<KeyAction, KeyActionDescriptor>> group in KeyBindings.AllBindings())
            {
                // Creates a list of keybinding descriptions for the given category.
                GameObject scrollView = PrefabInstantiator
                    .InstantiatePrefab(scrollPrefab, Canvas.transform, false)
                    .transform.gameObject;

                scrollView.transform.SetParent(
                    settingsMenuGameObject.transform.Find("KeybindingsPanel/KeybindingsText/Viewport/Content"));

                // set the titles of the scrollViews to the scopes
                TextMeshProUGUI groupTitle = scrollView.transform
                    .Find("Group").gameObject.MustGetComponent<TextMeshProUGUI>();

                groupTitle.text = $"{group.Key}";

                foreach ((_, KeyActionDescriptor descriptor) in group)
                {
                    GameObject keyBindingContentGO = PrefabInstantiator
                        .InstantiatePrefab(SettingsMenu.keyBindingContent, Canvas.transform, false)
                        .transform.gameObject;

                    keyBindingContentGO.transform.SetParent(scrollView.transform.Find("Scroll View/Viewport/Content"));

                    // set the text to the short name of the binding
                    TextMeshProUGUI bindingText = keyBindingContentGO.transform
                        .Find("Binding").gameObject.MustGetComponent<TextMeshProUGUI>();

                    // The short name of the binding.
                    bindingText.text = descriptor.Name;

                    // set the label of the key button
                    TextMeshProUGUI key = keyBindingContentGO.transform
                        .Find("Key/Text (TMP)").gameObject.MustGetComponent<TextMeshProUGUI>();

                    // The name of the key code bound.
                    key.text = KeyBindings.BindingDisplayName(descriptor.BindingPath);
                    shortNameOfBindingToLabel[descriptor.Name] = key;

                    // add the actionlistener to be able to change the key code of a binding.
                    Button keyButton = keyBindingContentGO.transform.Find("Key").gameObject.MustGetComponent<Button>();
                    keyButton.onClick.AddListener(() => StartRebindFor(descriptor));

                    Button clearButton = Instantiate(keyButton, keyButton.transform.parent);
                    clearButton.name = "ClearBinding";
                    clearButton.onClick = new Button.ButtonClickedEvent();
                    clearButton.onClick.AddListener(() =>
                    {
                        KeyBindings.CancelInteractiveRebind();
                        ReassignKeyAsync(descriptor, string.Empty).Forget();
                    });
                    clearButton.GetComponentInChildren<TextMeshProUGUI>().text = "×";
                    RectTransform clearRect = (RectTransform)clearButton.transform;
                    clearRect.sizeDelta = new(50, 60);
                    RectTransform keyRect = (RectTransform)keyButton.transform;
                    keyRect.sizeDelta = new(140, 60);
                    keyRect.anchoredPosition = new(-60, 0);
                }
            }
        }
    }
}
