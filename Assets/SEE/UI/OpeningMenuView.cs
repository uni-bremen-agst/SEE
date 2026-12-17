using Michsky.MUIP;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using SEE.Audio;
using SEE.Controls.KeyActions;
using SEE.Tools.OpenTelemetry;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Shared canvas-based implementation of SEE's startup and in-game pause menus.
    /// Creates a local hierarchy for each view so existing in-game UI prefabs keep their style.
    /// </summary>
    internal partial class OpeningMenuView : MonoBehaviour, IPointerDownHandler
    {
        /// <summary>
        /// The blue accent used for the selected tab and primary action.
        /// </summary>
        private static readonly Color accent = new(0.02f, 0.56f, 0.77f, 1);

        /// <summary>
        /// The background color of an unselected tab or switch.
        /// </summary>
        private static readonly Color tabColor = Color.clear;

        /// <summary>
        /// The translucent background color of the main panels.
        /// </summary>
        private static readonly Color panelColor = new(0.055f, 0.06f, 0.065f, 0.86f);

        /// <summary>
        /// The background color of editable fields and secondary buttons.
        /// </summary>
        private static readonly Color fieldColor = new(0.04f, 0.045f, 0.05f, 0.7f);

        /// <summary>
        /// The color used for secondary graphics and disabled controls.
        /// </summary>
        private static readonly Color muted = new(0.7f, 0.75f, 0.77f, 1);

        /// <summary>The initial keyboard selection for the current page.</summary>
        private GameObject defaultMenuSelection;

        /// <summary>The binding row to reselect after the captured input has been processed.</summary>
        private GameObject pendingRebindSelection;

        /// <summary>The last selected control, so scrolling by hand does not continually snap back.</summary>
        private GameObject previousSelection;

        /// <summary>Whether directional navigation controls button highlighting instead of the pointer.</summary>
        internal bool ShowKeyboardFocus { get; set; }

        /// <summary>The EventSystem created for scenes without their own input handler.</summary>
        private GameObject menuEventSystem;

        /// <summary>The X position of the active Host segment.</summary>
        private const float hostTabLeft = 536;

        /// <summary>The X position of the active Join segment.</summary>
        private const float joinTabLeft = 808;

        /// <summary>The top inset of either connection tab.</summary>
        private const float connectionTabTop = 32;

        /// <summary>
        /// The canvas owned by this menu, created during initialization.
        /// </summary>
        private Canvas canvas;

        /// <summary>
        /// The non-null settings instance edited by this view after initialization.
        /// </summary>
        private UserSetting userSettings;

        /// <summary>
        /// The optional audio manager receiving immediate playback changes.
        /// </summary>
        private AudioManagerImpl audioManager;

        /// <summary>Resolves services initialized after this menu's Start callback.</summary>
        private AudioManagerImpl ActiveAudioManager => audioManager != null ? audioManager : audioManager = AudioManagerImpl.Instance();

        /// <summary>
        /// The screen containing the SEE wordmark and main actions.
        /// </summary>
        private RectTransform home;

        /// <summary>
        /// The screen containing the host and client connection form.
        /// </summary>
        private RectTransform connection;

        /// <summary>
        /// The screen containing the audio, video and keyboard tabs.
        /// </summary>
        private RectTransform settings;

        /// <summary>
        /// The screen shown while network startup is pending.
        /// </summary>
        private RectTransform loading;

        /// <summary>
        /// The scrollable audio preferences page.
        /// </summary>
        private RectTransform audioPage;

        /// <summary>
        /// The scrollable video preferences page.
        /// </summary>
        private RectTransform videoPage;

        /// <summary>
        /// The keyboard categories and editable binding list.
        /// </summary>
        private RectTransform keysPage;

        /// <summary>
        /// The content transform containing all categories of bindings.
        /// </summary>
        private RectTransform keyRows;

        /// <summary>
        /// The scroll view containing the editable key bindings.
        /// </summary>
        private ScrollRect keyScroll;

        /// <summary>
        /// The independently scrollable category navigation.
        /// </summary>
        private ScrollRect keyCategoryScroll;

        /// <summary>
        /// The section anchors in the same order as the category navigation.
        /// </summary>
        private readonly Dictionary<KeyActionCategory, RectTransform> keySections = new();

        /// <summary>
        /// The category currently highlighted in the navigation, or null before initialization.
        /// </summary>
        private KeyActionCategory? activeKeyCategory;

        /// <summary>
        /// The label displaying validation and network startup errors.
        /// </summary>
        private TextMeshProUGUI error;

        /// <summary>
        /// The MUIP action button for the selected network mode.
        /// </summary>
        private ButtonManager startButton;

        /// <summary>
        /// The label describing the pending network operation.
        /// </summary>
        private TextMeshProUGUI loadingLabel;

        /// <summary>
        /// The MUIP button selecting host mode.
        /// </summary>
        private ButtonManager hostButton;

        /// <summary>The selected voice system until the connection form is applied.</summary>
        private VoiceChatSystems selectedVoiceChat;

        /// <summary>
        /// The MUIP button selecting client mode.
        /// </summary>
        private ButtonManager joinButton;

        /// <summary>The shared sliding fill behind the network-mode buttons.</summary>
        private RectTransform connectionSelection;

        /// <summary>The horizontal speed retained when reversing the selection animation.</summary>
        private float connectionSelectionVelocity;

        /// <summary>The MUIP buttons selecting audio, video and keybindings.</summary>
        private ButtonManager[] settingsTabs;

        /// <summary>
        /// The MUIP buttons selecting keyboard action categories.
        /// </summary>
        private readonly Dictionary<KeyActionCategory, ButtonManager> categoryButtons = new();

        /// <summary>
        /// The field holding the draft server address for joining.
        /// </summary>
        private TMP_InputField serverIP;

        /// <summary>The label describing the address shown for the selected mode.</summary>
        private TextMeshProUGUI serverAddressLabel;

        /// <summary>The host's configured listener shown in place of the Join address field.</summary>
        private TextMeshProUGUI hostListenAddress;

        /// <summary>
        /// The field holding the draft UDP port.
        /// </summary>
        private TMP_InputField port;

        /// <summary>
        /// The masked field holding the draft room password.
        /// </summary>
        private TMP_InputField password;

        /// <summary>
        /// The field holding the draft backend API URL.
        /// </summary>
        private TMP_InputField backend;

        /// <summary>
        /// The field holding the draft remote telemetry endpoint.
        /// </summary>
        private TMP_InputField telemetryURL;

        /// <summary>
        /// The MUIP dropdown selecting local or remote telemetry.
        /// </summary>
        private CustomDropdown telemetryMode;

        /// <summary>
        /// The MUIP switch enabling or disabling telemetry.
        /// </summary>
        private SwitchManager telemetryEnabled;

        /// <summary>
        /// The callback requesting a host or client startup after user selection.
        /// </summary>
        private Action<bool> startNetwork;

        /// <summary>
        /// The optional callback cancelling network startup and restoring the connection form.
        /// </summary>
        private Action cancelNetwork;

        /// <summary>
        /// Whether the connection form currently selects host mode.
        /// </summary>
        private bool host = true;

        /// <summary>
        /// Whether an audio or video preference needs to be saved.
        /// </summary>
        private bool dirty;

        /// <summary>
        /// The keyboard shortcut state restored when the menu releases input.
        /// </summary>
        private bool previousShortcuts;

        /// <summary>
        /// Whether this view currently owns keyboard shortcut suppression.
        /// </summary>
        private bool shortcutsCaptured;

        /// <summary>
        /// The action awaiting a new key, or null when no rebinding is pending.
        /// </summary>
        private KeyActionDescriptor bindingToRebind;

        /// <summary>
        /// The MUIP button displaying feedback for the pending key binding.
        /// </summary>
        private ButtonManager bindingButton;

        /// <summary>
        /// The frame in which capture ended, so the same key cannot also navigate the menu.
        /// </summary>
        private int rebindEndedFrame = -1;

        /// <summary>
        /// The existing TextMesh Pro font used by the menu.
        /// </summary>
        private TMP_FontAsset font;

        /// <summary>Menu-owned material with screen-space antialiasing for scaled text.</summary>
        private Material textMaterial;

        /// <summary>
        /// The player input mode to apply after the connection form is confirmed.
        /// </summary>
        internal PlayerInputType SelectedInputType
        {
            get => IsInGame ? pendingInputType : userSettings.InputTypeToPersist ?? userSettings.InputType;
            private set
            {
                if (IsInGame)
                {
                    pendingInputType = value;
                }
                else
                {
                    userSettings.InputTypeToPersist = value;
                }
            }
        }

        /// <summary>
        /// Whether the menu should keep a stored VR preference for a build that can use it.
        /// </summary>
        private bool PreserveUnsupportedVrPreference =>
#if ENABLE_VR
            false;
#else
            userSettings.InputTypeToPersist == PlayerInputType.VRPlayer;
#endif

        /// <summary>
        /// Builds the menu once using the current user preferences and the supplied connection draft.
        /// </summary>
        /// <param name="configuration">The non-null settings instance edited by this view.</param>
        /// <param name="inputType">The player input mode to select initially.</param>
        /// <param name="connectionSettings">The non-null draft used to populate the connection form.</param>
        /// <param name="onStart">The non-null callback receiving true for a host or false for a client.</param>
        /// <param name="audioManager">The optional manager for immediate audio playback updates; may be null.</param>
        /// <param name="onCancel">The optional callback cancelling the pending connection attempt.</param>
        /// <param name="mode">Whether to build the startup view or the in-game pause view.</param>
        /// <param name="onResume">The optional callback restoring gameplay from the in-game view; may be null.</param>
        /// <param name="onAdditionalSettings">The optional callback opening additional runtime settings; may be null.</param>
        /// <exception cref="ArgumentNullException">A required configuration, draft or callback is null.</exception>
        /// <exception cref="InvalidOperationException">The view is already initialized.</exception>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        internal void Initialize(UserSetting configuration, PlayerInputType inputType, OpeningMenuConnection connectionSettings, Action<bool> onStart, AudioManagerImpl audioManager = null, Action onCancel = null,
                                 OpeningMenuMode mode = OpeningMenuMode.StartMenu, Action onResume = null, Action onAdditionalSettings = null)
        {
            if (canvas != null)
            {
                throw new InvalidOperationException("The opening menu is already initialized.");
            }

            if (connectionSettings == null)
            {
                throw new ArgumentNullException(nameof(connectionSettings));
            }

            if (onStart == null)
            {
                throw new ArgumentNullException(nameof(onStart));
            }

            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            Mode = mode;
            resumeRequested = onResume;
            additionalSettingsRequested = onAdditionalSettings;
            userSettings = configuration;
            this.audioManager = audioManager;
            SelectedInputType = inputType;
            startNetwork = onStart;
            cancelNetwork = onCancel;
            font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF") ?? TMP_Settings.defaultFontAsset;
            Material menuFontMaterial = Resources.Load<Material>("UI/OpeningMenu/MenuText");
            textMaterial = new(menuFontMaterial != null ? menuFontMaterial : font.material);
            GameObject root = new(IsInGame ? "SEE Pause Menu" : "SEE Main Menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(transform, false);
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            // SEEStart already supplies its camera, background and EventSystem.
            if (EventSystem.current == null)
            {
                menuEventSystem = new GameObject("Menu EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                menuEventSystem.transform.SetParent(transform, false);
            }

            if (!IsInGame)
            {
                backdrop = BuildBackdrop(root.transform);
            }
            RectTransform shade = Stretch("BackdropShade", root.transform);
            Image(shade, new Color(0, 0, 0, 0.3f));
            home = Stretch("Home", root.transform);
            connection = Screen("Connection", root.transform);
            settings = Screen("Settings", root.transform);
            loading = Screen("Loading", root.transform);
            character = Screen("Character", root.transform);
            BuildHome();
            if (!IsInGame)
            {
                BuildCharacter();
            }
            BuildConnection(connectionSettings);
            KeyBindings.LoadKeyBindings();
            BuildSettings();
            BuildLoading();
            BuildSessionConfirmation(root.transform);
            RefreshConnection(connectionSettings);
            CaptureShortcuts();
            if (IsInGame)
            {
                SEEInput.GameplayInputBlocked = true;
            }
            IsReady = true;
            ShowHome();
            backdrop?.AllowPlayback();
        }

        /// <summary>
        /// Builds the SEE wordmark and the main navigation actions.
        /// </summary>
        private void BuildHome()
        {
            RectTransform sidebar = Rect("Sidebar", home, 0, 0, 660, 1080);
            sidebar.anchorMin = Vector2.zero;
            sidebar.anchorMax = new Vector2(0, 1);
            sidebar.sizeDelta = new Vector2(660, 0);
            Image(sidebar, new Color(0.06f, 0.06f, 0.06f, 0.88f));
            string[] initials =
            {
                "S",
                "E",
                "E"
            };
            string[] words =
            {
                "O F T W A R E",
                "N G I N E E R I N G",
                "X P E R I E N C E"
            };
            for (int i = 0; i < 3; i++)
            {
                Label(sidebar, initials[i], 72, 36 + i * 78, 86, 90, 82, FontStyles.Bold).overflowMode = TextOverflowModes.Overflow;
                Label(sidebar, words[i], 150, 54 + i * 78, 440, 58, 32);
            }

            if (IsInGame)
            {
                resumeButton = Button(sidebar, "ResumeButton", "Resume", 92, 340, 470, 82, RequestResume);
                Button(sidebar, "HostButton", "Host", 92, 460, 470, 82, () => ShowConnection(true));
                Button(sidebar, "JoinButton", "Join", 92, 560, 470, 82, () => ShowConnection(false));
                Button(sidebar, "SettingsButton", "Settings", 92, 724, 470, 82, () => ShowSettings(0));
            }
            else
            {
                Button(sidebar, "HostButton", "Host", 92, 360, 470, 82, () => ShowConnection(true));
                Button(sidebar, "JoinButton", "Join", 92, 460, 470, 82, () => ShowConnection(false));
                Button(sidebar, "CharacterButton", "Character", 92, 624, 470, 82, ShowCharacter);
                Button(sidebar, "SettingsButton", "Settings", 92, 724, 470, 82, () => ShowSettings(0));
            }
            Button(sidebar, "ExitButton", "Exit", 92, 900, 470, 82, Exit);
        }

        /// <summary>
        /// Builds the network form with MUIP host, join and telemetry controls.
        /// </summary>
        /// <param name="connectionSettings">The non-null draft used to populate the connection form.</param>
        private void BuildConnection(OpeningMenuConnection connectionSettings)
        {
            RectTransform panel = Rect("Panel", connection, 0, 0, 1600, 760);
            Image(panel, panelColor);
            Image(Rect("ConnectionTabs", panel, 528, 24, 544, 66), Color.clear, true);
            connectionSelection = Rect("ConnectionSelection", panel, hostTabLeft, connectionTabTop, 256, 50);
            Image(connectionSelection, accent).raycastTarget = false;
            hostButton = Button(panel, "HostButton", "Host", hostTabLeft, connectionTabTop, 256, 50, () => SelectHost(true));
            joinButton = Button(panel, "JoinButton", "Join", joinTabLeft, connectionTabTop, 256, 50, () => SelectHost(false));
            AddSegmentFocus(hostButton);
            AddSegmentFocus(joinButton);
            serverAddressLabel = Label(panel, "Server IP", 64, 185, 320, 64);
            serverIP = Input(panel, "ServerIP", 400, 185, 560, "127.0.0.1");
            hostListenAddress = Label(panel, string.Empty, 418, 185, 542, 64, 30);
            hostListenAddress.color = muted;
            Label(panel, "Port", 64, 290, 320, 64);
            port = Input(panel, "Port", 400, 290, 560, "7777");
            port.contentType = TMP_InputField.ContentType.IntegerNumber;
            Label(panel, "Room Password", 64, 395, 320, 64);
            password = Input(panel, "RoomPassword", 400, 395, 560, "Password...");
            password.contentType = TMP_InputField.ContentType.Password;
            Label(panel, "Backend API", 64, 500, 320, 64);
            backend = Input(panel, "BackendAPI", 400, 500, 560, "http://localhost:8080/api/v1/");
            Image(Rect("Divider", panel, 995, 160, 2, 490), muted);
            Label(panel, "Options", 1050, 175, 480, 60, 42, FontStyles.Bold);
#if ENABLE_VR
            Switch(panel, "Enable VR", 1050, 345, 475,
                   SelectedInputType == PlayerInputType.VRPlayer,
                   value =>
                   {
                       SelectedInputType = value ? PlayerInputType.VRPlayer : PlayerInputType.DesktopPlayer;
                       dirty = true;
                   });
#else
            SwitchManager vrSwitch = Switch(panel, "Enable VR (unavailable)", 1050, 345, 475, false, _ => { });
            vrSwitch.switchButton.interactable = false;
            CanvasGroup vrVisual = vrSwitch.gameObject.AddComponent<CanvasGroup>();
            vrVisual.alpha = 0.35f;
#endif

            telemetryEnabled = Switch(panel, "Telemetry", 1050, 430, 475, connectionSettings.TelemetryMode != TelemetryMode.Disabled, enabled =>
            {
                SetDropdownEnabled(telemetryMode, enabled);
                telemetryURL.gameObject.SetActive(enabled && telemetryMode.selectedItemIndex == 1);
            });
            telemetryMode = Dropdown(panel, "TelemetryMode", 1050, 515, 475, new[] { "Local", "Remote" }, connectionSettings.TelemetryMode == TelemetryMode.Remote ? 1 : 0, index => telemetryURL.gameObject.SetActive(telemetryEnabled.isOn && index == 1));
            telemetryURL = Input(panel, "TelemetryURL", 1050, 600, 475, "https://telemetry-server/v1/traces");
            telemetryURL.textComponent.fontSize = 23;
            selectedVoiceChat = userSettings.VoiceChat;
            VoiceChatSystems[] voiceChatSystems = Enum.GetValues(typeof(VoiceChatSystems)).Cast<VoiceChatSystems>().ToArray();
            Label(panel, "Voice chat", 1050, 255, 190, 64, 30);
            Dropdown(panel, "VoiceChat", 1255, 255, 270, voiceChatSystems.Select(value => value.ToString()).ToArray(),
                     Mathf.Max(0, Array.IndexOf(voiceChatSystems, selectedVoiceChat)), index => selectedVoiceChat = voiceChatSystems[index]);
            Button(connection, "<BackButton", "‹  Back", 0, 810, 185, 72, ShowHome, false);
            if (!IsInGame)
            {
                Button(connection, "SaveconfigurationButton", "Save configuration", 1160, 810, 440, 72, SaveConnection);
            }
            startButton = Button(connection, "StarthostingButton", "Start hosting", 540, 810, 520, 72, () => startNetwork(host), true);
            error = Label(connection, "", 225, 898, 1150, 54, 25);
            error.color = new Color(1, 0.62f, 0.55f);
            error.alignment = TextAlignmentOptions.Center;
        }

        /// <summary>
        /// Animates the active connection tab and handles menu navigation outside key capture.
        /// </summary>
        private void Update()
        {
            if (!IsReady || canvas == null || !canvas.gameObject.activeInHierarchy)
            {
                return;
            }

            EnsureMenuEventSystem();

            if (connection.gameObject.activeSelf)
            {
                Vector2 position = connectionSelection.anchoredPosition;
                position.x = Mathf.SmoothDamp(position.x, host ? hostTabLeft : joinTabLeft, ref connectionSelectionVelocity,
                    0.12f, Mathf.Infinity, Time.unscaledDeltaTime);
                connectionSelection.anchoredPosition = position;
            }

            if (bindingToRebind != null || rebindEndedFrame == Time.frameCount)
            {
                return;
            }

            EventSystem events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject == null && defaultMenuSelection != null)
            {
                // Restore focus on the next frame so a captured submit key cannot start another rebind.
                events.SetSelectedGameObject(pendingRebindSelection != null && pendingRebindSelection.activeInHierarchy
                    ? pendingRebindSelection : defaultMenuSelection);
            }
            pendingRebindSelection = null;

            if ((Keyboard.current?.escapeKey.wasPressedThisFrame == true
                 || (IsInGame && KeyBindings.IsPauseMenuShortcutDown())) && openedFrame != Time.frameCount)
            {
                if (loading.gameObject.activeSelf)
                {
                    cancelNetwork?.Invoke();
                }
                else if (sessionConfirmation != null && sessionConfirmation.gameObject.activeSelf)
                {
                    ShowConnection();
                }
                else if (IsInGame && home.gameObject.activeSelf)
                {
                    RequestResume();
                }
                else if (character.gameObject.activeSelf)
                {
                    CancelCharacter();
                }
                else
                {
                    SaveSettings();
                    ShowHome();
                }
            }
        }

        /// <summary>Returns to pointer mode when pressing the menu outside a control.</summary>
        /// <param name="_">The pointer event.</param>
        public void OnPointerDown(PointerEventData _) => ShowKeyboardFocus = false;

        /// <summary>Reveals a newly focused settings control after the EventSystem has navigated.</summary>
        private void LateUpdate()
        {
            if (!IsReady || settings == null || !settings.gameObject.activeInHierarchy)
            {
                return;
            }

            GameObject selection = EventSystem.current?.currentSelectedGameObject;
            if (selection == previousSelection)
            {
                return;
            }
            previousSelection = selection;
            if (selection != null && selection.transform is RectTransform control && control.IsChildOf(settings))
            {
                RevealControl(control);
            }
        }

        /// <summary>
        /// Stops key capture when switching pages or hiding the view.
        /// </summary>
        private void CancelRebind()
        {
            pendingRebindSelection = null;
            if (bindingToRebind != null)
            {
                FinishRebind(restoreFocus: false);
                KeyBindings.CancelInteractiveRebind();
            }
        }

        /// <summary>Restores the selected binding's label and returns focus on the next frame.</summary>
        /// <param name="restoreFocus">Whether to return keyboard focus to the edited row.</param>
        private void FinishRebind(bool restoreFocus)
        {
            if (bindingToRebind == null)
            {
                return;
            }
            if (bindingButton != null)
            {
                pendingRebindSelection = restoreFocus ? bindingButton.gameObject : null;
                SetButtonLabel(bindingButton, KeyBindings.BindingDisplayName(bindingToRebind.BindingPath));
            }
            bindingToRebind = null;
            bindingButton = null;
            rebindEndedFrame = Time.frameCount;
        }

        /// <summary>
        /// Refreshes the connection form from a supplied draft without applying it.
        /// </summary>
        /// <param name="connectionSettings">The non-null draft used to populate the connection form.</param>
        /// <exception cref="ArgumentNullException">The supplied draft is null.</exception>
        internal void RefreshConnection(OpeningMenuConnection connectionSettings)
        {
            if (connectionSettings == null)
            {
                throw new ArgumentNullException(nameof(connectionSettings));
            }

            serverIP.SetTextWithoutNotify(connectionSettings.ServerAddress);
            port.SetTextWithoutNotify(connectionSettings.Port);
            password.SetTextWithoutNotify(connectionSettings.RoomPassword);
            backend.SetTextWithoutNotify(connectionSettings.BackendAPI);
            telemetryURL.SetTextWithoutNotify(connectionSettings.TelemetryURL);
            telemetryEnabled.isOn = connectionSettings.TelemetryMode != TelemetryMode.Disabled;
            telemetryEnabled.UpdateUI();
            telemetryMode.SetDropdownIndex(connectionSettings.TelemetryMode == TelemetryMode.Remote ? 1 : 0);
            SetDropdownEnabled(telemetryMode, telemetryEnabled.isOn);
            telemetryURL.gameObject.SetActive(telemetryEnabled.isOn && telemetryMode.selectedItemIndex == 1);
            SelectHost(host);
        }

        /// <summary>
        /// Applies interaction and visual availability together.
        /// </summary>
        /// <param name="dropdown">The non-null menu dropdown to update.</param>
        /// <param name="enabled">Whether its options are available.</param>
        private static void SetDropdownEnabled(CustomDropdown dropdown, bool enabled)
        {
            dropdown.isInteractable = enabled;
            dropdown.GetComponent<OpeningMenuDropdown>().Refresh();
        }

        /// <summary>
        /// Validates the complete form before applying it to the active settings.
        /// </summary>
        /// <returns>Whether validation succeeded and the complete draft was applied.</returns>
        internal bool TryApplyConnection()
        {
            if (!TryReadConnection(out OpeningMenuConnection connectionSettings))
            {
                return false;
            }

            connectionSettings.ApplyTo(userSettings, host);
            userSettings.VoiceChat = selectedVoiceChat;
            RefreshMicrophoneAvailability();
            return true;
        }

        /// <summary>Reads and validates a connection draft without changing a running session.</summary>
        /// <param name="connectionSettings">The draft read from the initialized connection controls, including on failure.</param>
        /// <returns>True if the draft is valid; false if a validation error was displayed.</returns>
        internal bool TryReadConnection(out OpeningMenuConnection connectionSettings)
        {
            connectionSettings = new()
            {
                ServerAddress = serverIP.text,
                Port = port.text,
                RoomPassword = password.text,
                BackendAPI = backend.text,
                TelemetryMode = !telemetryEnabled.isOn ? TelemetryMode.Disabled : telemetryMode.selectedItemIndex == 0 ? TelemetryMode.Local : TelemetryMode.Remote,
                TelemetryURL = telemetryURL.text
            };
            if (!connectionSettings.TryValidate(out string message, host))
            {
                ShowError(message);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Displays a connection validation or startup error below the form.
        /// </summary>
        /// <param name="message">The error message to display.</param>
        internal void ShowError(string message)
        {
            error.color = new Color(1, 0.62f, 0.55f);
            error.text = message;
        }

        /// <summary>
        /// Validates and saves the connection and telemetry draft without starting networking.
        /// </summary>
        private void SaveConnection()
        {
            if (TryApplyConnection())
            {
                dirty = true;
                if (SaveSettings())
                {
                    error.color = new Color(0.55f, 0.9f, 0.75f);
                    error.text = "Configuration saved.";
                }
                else
                {
                    ShowError("Could not save the configuration. These settings are available for this session.");
                }
            }
        }

        /// <summary>
        /// Selects the requested network mode and updates its action label.
        /// </summary>
        /// <param name="value">Whether to select host mode.</param>
        private void SelectHost(bool value)
        {
            host = value;
            serverAddressLabel.text = host ? "Listen address" : "Server IP";
            serverIP.gameObject.SetActive(!host);
            hostListenAddress.gameObject.SetActive(host);
            if (host)
            {
                hostListenAddress.text = userSettings.Network.HostListenAddress;
            }
            SetButtonColor(hostButton, Color.clear, false);
            SetButtonColor(joinButton, Color.clear, false);
            if (startButton != null)
            {
                SetButtonLabel(startButton, host ? "Start hosting" : "Start joining");
            }
        }

        /// <summary>
        /// Shows the main screen and cancels any pending key capture.
        /// </summary>
        private void ShowHome()
        {
            RefreshResumeButton();
            Show(home);
        }

        /// <summary>
        /// Shows the connection form and clears its previous error message.
        /// </summary>
        internal void ShowConnection()
        {
            error.text = "";
            connectionSelection.anchoredPosition = new Vector2(host ? hostTabLeft : joinTabLeft, -connectionTabTop);
            connectionSelectionVelocity = 0;
            Show(connection, host ? hostButton : joinButton);
        }

        /// <summary>
        /// Opens the connection page in the mode requested from the main menu.
        /// </summary>
        /// <param name="hosting">Whether to preselect hosting instead of joining.</param>
        private void ShowConnection(bool hosting)
        {
            SelectHost(hosting);
            ShowConnection();
        }

        /// <summary>
        /// Shows the selected settings tab and its instructions.
        /// </summary>
        /// <param name="tab">The selected tab: zero for audio, one for video, or two for keybindings.</param>
        private void ShowSettings(int tab)
        {
            RefreshSettingsDevices(tab);
            audioPage.gameObject.SetActive(tab == 0);
            videoPage.gameObject.SetActive(tab == 1);
            keysPage.gameObject.SetActive(tab == 2);
            for (int i = 0; i < settingsTabs.Length; i++)
            {
                SetButtonColor(settingsTabs[i], tab == i ? accent : tabColor);
            }
            Show(settings, settingsTabs[tab]);
        }

        /// <summary>
        /// Activates the requested menu screen and gives keyboard navigation a starting point.
        /// </summary>
        /// <param name="screen">The non-null screen to activate.</param>
        /// <param name="initialSelection">The preferred button, or null to select the first button on the screen.</param>
        private void Show(RectTransform screen, ButtonManager initialSelection = null)
        {
            CancelRebind();
            if (screen != character)
            {
                StopCharacterLoad();
            }
            home.gameObject.SetActive(screen == home);
            connection.gameObject.SetActive(screen == connection);
            settings.gameObject.SetActive(screen == settings);
            loading.gameObject.SetActive(screen == loading);
            character.gameObject.SetActive(screen == character);
            if (sessionConfirmation != null)
            {
                sessionConfirmation.gameObject.SetActive(screen == sessionConfirmation);
            }
            ButtonManager defaultButton = initialSelection != null ? initialSelection : screen.GetComponentInChildren<ButtonManager>();
            defaultMenuSelection = defaultButton != null ? defaultButton.gameObject : null;
            EventSystem.current?.SetSelectedGameObject(defaultMenuSelection);
            ScheduleAvatarPreparation();
        }

        /// <summary>
        /// Builds the status panel used while connecting.
        /// </summary>
        private void BuildLoading()
        {
            RectTransform panel = Rect("Panel", loading, 300, 200, 1000, 320);
            Image(panel, panelColor);
            loadingLabel = Label(panel, "Starting...", 40, 80, 920, 80, 48);
            loadingLabel.alignment = TextAlignmentOptions.Center;
            ButtonManager cancel = Button(panel, "CancelButton", "Cancel", 350, 210, 300, 72, () => cancelNetwork?.Invoke());
            cancel.GetComponent<UnityEngine.UI.Button>().interactable = cancelNetwork != null;
        }

        /// <summary>
        /// Shows the status panel for the requested network operation.
        /// </summary>
        /// <param name="hosting">Whether the pending operation starts a host rather than joins a server.</param>
        internal void ShowLoading(bool hosting)
        {
            loadingLabel.text = hosting ? "Starting host..." : "Joining server...";
            Show(loading);
        }

        /// <summary>
        /// Saves changed preferences through SEE and PlayerPrefs.
        /// </summary>
        /// <returns>Whether any changed preferences were saved successfully.</returns>
        internal bool SaveSettings()
        {
            // Commit a focused percentage/text field before checking dirty or writing the file.
            EventSystem events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject != null
                && events.currentSelectedGameObject.TryGetComponent<TMP_InputField>(out _))
            {
                events.SetSelectedGameObject(null);
            }
            if (!dirty)
            {
                return true;
            }

            try
            {
                PlayerPrefs.Save();
                userSettings.Save();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"Could not save the menu settings. This session will use the selected settings. {exception.Message}\n", this);
                return false;
            }

            dirty = false;
            return true;
        }

        /// <summary>
        /// Changes menu visibility and releases or captures keyboard shortcuts.
        /// </summary>
        /// <param name="visible">Whether to display the menu.</param>
        internal void SetVisible(bool visible)
        {
            if (IsInGame && !visible)
            {
                SEEInput.GameplayInputBlocked = false;
            }
            if (!visible)
            {
                CancelRebind();
                StopCharacterLoad();
                EventSystem events = EventSystem.current;
                if (events != null && events.currentSelectedGameObject != null
                    && events.currentSelectedGameObject.transform.IsChildOf(canvas.transform))
                {
                    events.SetSelectedGameObject(null);
                }
                characterPreview?.ReleaseCachedAvatars();
            }
            canvas.gameObject.SetActive(visible);
            if (menuEventSystem != null)
            {
                menuEventSystem.SetActive(visible);
            }
            if (visible)
            {
                CaptureShortcuts();
                if (IsInGame)
                {
                    SEEInput.GameplayInputBlocked = true;
                }
                EnsureMenuEventSystem();
                EventSystem.current?.SetSelectedGameObject(defaultMenuSelection);
                if (character.gameObject.activeSelf)
                {
                    SelectAvatar(0);
                }
            }
            else
            {
                if (!IsInGame && !PreserveUnsupportedVrPreference)
                {
                    userSettings.InputTypeToPersist = null;
                }
                RestoreShortcuts();
            }
            ScheduleAvatarPreparation();
        }

        /// <summary>
        /// Captures the previous shortcut state and suppresses gameplay shortcuts.
        /// </summary>
        private void CaptureShortcuts()
        {
            if (shortcutsCaptured)
            {
                return;
            }

            previousShortcuts = SEEInput.KeyboardShortcutsEnabled;
            shortcutsCaptured = true;
            SEEInput.KeyboardShortcutsEnabled = false;
        }

        /// <summary>
        /// Restores the shortcut state captured by this view.
        /// </summary>
        private void RestoreShortcuts()
        {
            if (!shortcutsCaptured)
            {
                return;
            }

            SEEInput.KeyboardShortcutsEnabled = previousShortcuts;
            shortcutsCaptured = false;
        }

        /// <summary>
        /// Releases the canvas, input handler, material and shortcut state owned by this view.
        /// </summary>
        private void OnDestroy()
        {
            CancelRebind();
            if (IsInGame)
            {
                SEEInput.GameplayInputBlocked = false;
            }
            if (!IsInGame && userSettings != null && !PreserveUnsupportedVrPreference)
            {
                // Release the temporary desktop environment together with its persistence override.
                userSettings.InputType = SelectedInputType;
                userSettings.InputTypeToPersist = null;
            }
            RestoreShortcuts();
            if (canvas != null)
            {
                canvas.gameObject.SetActive(false);
                Destroyer.Destroy((UnityEngine.Object)canvas.gameObject);
            }
            if (menuEventSystem != null)
            {
                menuEventSystem.SetActive(false);
                Destroyer.Destroy((UnityEngine.Object)menuEventSystem);
            }
            Destroyer.Destroy(textMaterial);
        }

        /// <summary>
        /// Fills the screen with a softened background, preserving its aspect ratio.
        /// </summary>
        /// <param name="parent">The menu canvas transform.</param>
        /// <returns>The background that will start playback after loading.</returns>
        private OpeningMenuBackdrop BuildBackdrop(Transform parent)
        {
            RectTransform background = Stretch("Backdrop", parent);
            Image(background, Color.black).raycastTarget = false;
            RectTransform rect = Stretch("Image", background);
            RawImage image = rect.gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            image.color = new Color(0.75f, 0.75f, 0.75f, 1);
            OpeningMenuBackdrop backgroundVideo = rect.gameObject.AddComponent<OpeningMenuBackdrop>();
            backgroundVideo.Initialize(image);
            return backgroundVideo;
        }

        /// <summary>
        /// Saves changed preferences and stops Play Mode or exits the player.
        /// </summary>
        private void Exit()
        {
            SaveSettings();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
