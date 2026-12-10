using Michsky.MUIP;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SEE.Controls.KeyActions;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Audio, display and keyboard preferences in the opening menu.
    /// </summary>
    internal partial class OpeningMenuView
    {
        /// <summary>The visible warning when a key binding is active but could not be persisted.</summary>
        private TMP_Text bindingSaveWarning;

        /// <summary>The gain option for LiveKit microphone processing.</summary>
        private SwitchManager autoGainSwitch;

        /// <summary>The noise suppression switch for the active voice backend.</summary>
        private SwitchManager noiseSuppressionSwitch;

        /// <summary>The echo cancellation switch for the active voice backend.</summary>
        private SwitchManager echoCancellationSwitch;

        /// <summary>The scrollable audio settings containing the microphone selector.</summary>
        private RectTransform audioContent;

        /// <summary>The scrollable video settings containing the camera selector.</summary>
        private RectTransform videoContent;

        /// <summary>The microphone names currently offered by the selector.</summary>
        private string[] microphoneDevices;

        /// <summary>The webcam names currently offered by the selector.</summary>
        private string[] webcamDevices;

        /// <summary>Reflects the selected voice backend's actual processing capabilities.</summary>
        private void RefreshMicrophoneAvailability()
        {
            if (autoGainSwitch == null)
            {
                return;
            }
            bool dissonance = userSettings.VoiceChat == VoiceChatSystems.Dissonance;
            autoGainSwitch.switchButton.interactable = !dissonance;
            CanvasGroup visual = autoGainSwitch.GetComponent<CanvasGroup>();
            if (visual == null)
            {
                visual = autoGainSwitch.gameObject.AddComponent<CanvasGroup>();
            }
            visual.alpha = dissonance ? 0.35f : 1;
            SEE.UserSettings.Microphone microphone = userSettings.Audio.Microphone;
            noiseSuppressionSwitch.isOn = dissonance ? VoiceChat.DissonanceNoiseSuppression : microphone.NoiseSuppression;
            echoCancellationSwitch.isOn = dissonance ? VoiceChat.DissonanceEchoCancellation : microphone.EchoCancellation;
            noiseSuppressionSwitch.UpdateUI();
            echoCancellationSwitch.UpdateUI();
        }

        /// <summary>
        /// Builds the settings tabs and their scrollable pages.
        /// </summary>
        private void BuildSettings()
        {
            RectTransform panel = Rect("Panel", settings, 0, 0, 1600, 760);
            Image(panel, panelColor);
            (string Name, string Label)[] tabs =
            {
                ("AudioButton", "Audio"),
                ("VideoButton", "Video"),
                ("KeybindingsButton", "Keybindings")
            };
            settingsTabs = new ButtonManager[tabs.Length];
            for (int i = 0; i < tabs.Length; i++)
            {
                int tabIndex = i;
                settingsTabs[i] = Button(panel, tabs[i].Name, tabs[i].Label,
                    400 + i * 270, 28, 260, 58, () => ShowSettings(tabIndex));
            }

            audioPage = Rect("Audio", panel, 64, 138, 1472, 570);
            videoPage = Rect("Video", panel, 64, 138, 1472, 570);
            keysPage = Rect("Keybindings", panel, 64, 138, 1472, 570);
            BuildAudio(ScrollContent(audioPage, 1472, 570, 680));
            BuildVideo(ScrollContent(videoPage, 1472, 570, 930));
            BuildKeys();
            bindingSaveWarning = Label(panel, "", 64, 712, 1472, 40, 24);
            bindingSaveWarning.name = "BindingSaveWarning";
            bindingSaveWarning.color = new(1, 0.75f, 0.4f);
            Button(settings, "<BackButton", "‹  Back", 0, 810, 185, 72, () =>
            {
                SaveSettings();
                ShowHome();
            }, false);
        }

        /// <summary>
        /// Binds the audio controls to the current SEE audio preferences.
        /// </summary>
        /// <param name="content">The non-null parent of the controls.</param>
        private void BuildAudio(RectTransform content)
        {
            audioContent = content;
            SEE.UserSettings.Audio audio = userSettings.Audio;
            Volume(content, "Sound Effects", 20, audio.SoundEffectsMuted ? 0 : audio.SoundEffectsVolume, value =>
            {
                if (value > 0)
                {
                    audio.SoundEffectsVolume = value;
                }
                audio.SoundEffectsMuted = value <= 0;
                if (ActiveAudioManager is { } manager)
                {
                    manager.SoundEffectsVolume = audio.SoundEffectsVolume;
                    manager.SoundEffectsMuted = audio.SoundEffectsMuted;
                }
            });
            // The remote sound effects preference controls muting.
            Switch(content, "Remote SFX", 100, 120, 1240, !audio.RemoteSoundEffectsMuted, value =>
            {
                audio.RemoteSoundEffectsMuted = !value;
                if (ActiveAudioManager is { } manager)
                {
                    manager.RemoteSoundEffectsMuted = !value;
                }

                dirty = true;
            });
            Volume(content, "Music", 220, audio.MusicMuted ? 0 : audio.MusicVolume, value =>
            {
                if (value > 0)
                {
                    audio.MusicVolume = value;
                }
                audio.MusicMuted = value <= 0;
                if (ActiveAudioManager is { } manager)
                {
                    manager.MusicVolume = audio.MusicVolume;
                    manager.MusicMuted = audio.MusicMuted;
                }
            });
            Label(content, "Microphone", 100, 320, 700, 64);
            RefreshMicrophoneDevices(UnityEngine.Microphone.devices);
            autoGainSwitch = Switch(content, "Auto Gain Control", 100, 420, 1240, audio.Microphone.AutoGainControl, value =>
            {
                audio.Microphone.AutoGainControl = value;
                dirty = true;
            });
            noiseSuppressionSwitch = Switch(content, "Noise Cancellation", 100, 510, 1240, audio.Microphone.NoiseSuppression, value =>
            {
                VoiceChat.NoiseSuppression = value;
                dirty = true;
            });
            echoCancellationSwitch = Switch(content, "Echo Cancellation", 100, 600, 1240, audio.Microphone.EchoCancellation, value =>
            {
                VoiceChat.EchoCancellation = value;
                dirty = true;
            });
            RefreshMicrophoneAvailability();
        }

        /// <summary>
        /// Binds the display, webcam and LiveKit controls to the current preferences.
        /// </summary>
        /// <param name="content">The non-null parent of the controls.</param>
        private void BuildVideo(RectTransform content)
        {
            videoContent = content;
            Section(content, "General", 10, 1400);
            Label(content, "Display mode", 100, 95, 700, 64);
            Label(content, "Resolution", 100, 195, 700, 64);
            RefreshDisplayControls(content);
            Label(content, "Select Camera", 100, 295, 700, 64);
            RefreshWebcamDevices(WebCamTexture.devices.Select(device => device.name).ToArray());
            Section(content, "LiveKit", 400, 1400);
            VideoField(content, "LiveKit URL", "LiveKitURL", 490, userSettings.Video.LiveKitUrl, value => userSettings.Video.LiveKitUrl = value);
            VideoField(content, "Token URL", "TokenURL", 590, userSettings.Video.TokenUrl, value => userSettings.Video.TokenUrl = value);
            VideoField(content, "Room name", "RoomName", 690, userSettings.Video.RoomName, value => userSettings.Video.RoomName = value);
        }

        /// <summary>Rebuilds display choices from the current native window state.</summary>
        /// <param name="content">The video settings content containing the display controls.</param>
        private void RefreshDisplayControls(RectTransform content)
        {
            FullScreenMode[] modes =
            {
                FullScreenMode.FullScreenWindow,
                FullScreenMode.Windowed,
                FullScreenMode.ExclusiveFullScreen,
                FullScreenMode.MaximizedWindow
            };
            modes = modes.Where(OpeningMenuDisplaySettings.Supports).ToArray();
            string[] modeNames = modes.Select(mode => mode switch
            {
                FullScreenMode.FullScreenWindow => "Fullscreen",
                FullScreenMode.Windowed => "Windowed",
                FullScreenMode.ExclusiveFullScreen => "Exclusive fullscreen",
                _ => "Maximized window"
            }).ToArray();
            Dropdown(content, "DisplayMode", 860, 95, 480, modeNames, Mathf.Max(0, Array.IndexOf(modes, OpeningMenuDisplaySettings.Mode)), index =>
            {
                OpeningMenuDisplaySettings.SetMode(modes[index]);
                dirty = true;
            });
            Vector2Int current = OpeningMenuDisplaySettings.Resolution;
            Vector2Int[] resolutions = UnityEngine.Screen.resolutions
                .Select(resolution => new Vector2Int(resolution.width, resolution.height))
                .Append(current)
                .Distinct()
                .OrderBy(resolution => resolution.x)
                .ThenBy(resolution => resolution.y)
                .ToArray();
            Dropdown(content, "Resolution", 860, 195, 480, resolutions.Select(r => $"{r.x} x {r.y}").ToArray(), Array.IndexOf(resolutions, current), index =>
            {
                Vector2Int resolution = resolutions[index];
                OpeningMenuDisplaySettings.SetResolution(resolution);
                dirty = true;
            });
        }

        /// <summary>Refreshes the device list for the settings tab being opened.</summary>
        /// <param name="tab">The settings tab index: zero for audio, one for video, or two for keybindings.</param>
        private void RefreshSettingsDevices(int tab)
        {
            if (tab == 0)
            {
                RefreshMicrophoneDevices(UnityEngine.Microphone.devices);
            }
            else if (tab == 1)
            {
                RemoveDeviceDropdown(videoContent, "DisplayModeDropdown");
                RemoveDeviceDropdown(videoContent, "ResolutionDropdown");
                RefreshDisplayControls(videoContent);
                RefreshWebcamDevices(WebCamTexture.devices.Select(device => device.name).ToArray());
            }
        }

        /// <summary>Updates the microphone selector when the available microphones change.</summary>
        /// <param name="devices">The current device names reported by Unity.</param>
        private void RefreshMicrophoneDevices(string[] devices)
        {
            if (microphoneDevices != null && microphoneDevices.SequenceEqual(devices, StringComparer.Ordinal))
            {
                return;
            }

            microphoneDevices = devices;
            RemoveDeviceDropdown(audioContent, "MicrophoneDropdown");
            string[] options = devices.Prepend("System default").ToArray();
            SEE.UserSettings.Microphone microphone = userSettings.Audio.Microphone;
            int selected = Array.IndexOf(devices, microphone.MicrophoneDevice) + 1;
            Dropdown(audioContent, "Microphone", 900, 320, 440, options, selected, index =>
            {
                microphone.MicrophoneDevice = index == 0 ? string.Empty : devices[index - 1];
                VoiceChat.ApplyMicrophoneDevice(microphone.MicrophoneDevice, userSettings.VoiceChat);
                dirty = true;
            });
        }

        /// <summary>Updates the camera selector when the available webcams change.</summary>
        /// <param name="devices">The current device names reported by Unity.</param>
        private void RefreshWebcamDevices(string[] devices)
        {
            if (webcamDevices != null && webcamDevices.SequenceEqual(devices, StringComparer.Ordinal))
            {
                return;
            }

            webcamDevices = devices;
            RemoveDeviceDropdown(videoContent, "CameraDropdown");
            if (devices.Length == 0)
            {
                CustomDropdown camera = Dropdown(videoContent, "Camera", 860, 295, 480, new[] { "No camera detected" }, 0, _ => { });
                SetDropdownEnabled(camera, false);
            }
            else
            {
                int selected = Mathf.Max(0, Array.IndexOf(devices, userSettings.Video.WebcamName));
                Dropdown(videoContent, "Camera", 860, 295, 480, devices, selected, index =>
                {
                    userSettings.Video.WebcamName = devices[index];
                    dirty = true;
                });
            }
        }

        /// <summary>Removes the previous selector before creating its replacement.</summary>
        /// <param name="content">The settings content containing the selector.</param>
        /// <param name="name">The name of the selector's wrapper.</param>
        private static void RemoveDeviceDropdown(RectTransform content, string name)
        {
            Transform previous = content.Find(name);
            if (previous != null)
            {
                previous.gameObject.SetActive(false);
                previous.SetParent(null, false);
                Destroyer.Destroy((UnityEngine.Object)previous.gameObject);
            }
        }

        /// <summary>
        /// Creates an editable video preference and updates its value after editing.
        /// </summary>
        /// <param name="content">The non-null parent of the controls.</param>
        /// <param name="label">The text displayed to the user.</param>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="value">The initial value of the control.</param>
        /// <param name="changed">The non-null callback receiving subsequent user changes.</param>
        private void VideoField(RectTransform content, string label, string name, float y, string value, Action<string> changed)
        {
            Label(content, label, 100, y, 700, 64);
            TMP_InputField input = Input(content, name, 860, y, 480, "");
            input.SetTextWithoutNotify(value);
            input.onValueChanged.AddListener(text =>
            {
                changed(text.Trim());
                dirty = true;
            });
        }

        /// <summary>
        /// Builds the actual keyboard categories and the scrollable binding list.
        /// </summary>
        private void BuildKeys()
        {
            IGrouping<KeyActionCategory, KeyValuePair<KeyAction, KeyActionDescriptor>>[] groups = KeyBindings.AllBindings().ToArray();
            RectTransform categories = Rect("Categories", keysPage, 0, 0, 320, 570);
            RectTransform categoryContent = ScrollContent(categories, 320, 570, groups.Length * 58f);
            keyCategoryScroll = categories.GetComponent<ScrollRect>();
            Image(Rect("Divider", keysPage, 350, 0, 2, 570), muted);
            RectTransform bindings = Rect("Bindings", keysPage, 390, 0, 1082, 570);
            keyRows = ScrollContent(bindings, 1082, 570, 570);
            keyScroll = bindings.GetComponent<ScrollRect>();
            float y = 0;
            for (int i = 0; i < groups.Length; i++)
            {
                KeyActionCategory category = groups[i].Key;
                categoryButtons[category] = Button(categoryContent, category + "Button", CategoryName(category), 0, i * 58f, 290, 50, () => ShowKeyCategory(category), false);
                categoryButtons[category].normalText.alignment = TextAlignmentOptions.MidlineLeft;
                KeyValuePair<KeyAction, KeyActionDescriptor>[] actions = groups[i].ToArray();
                float height = 100f + actions.Length * 84f;
                RectTransform section = Rect(category + "Section", keyRows, 0, y, 1030, height);
                keySections[category] = section;
                Section(section, CategoryName(category), 0, 1020);
                for (int row = 0; row < actions.Length; row++)
                {
                    KeyActionDescriptor binding = actions[row].Value;
                    Label(section, binding.Name, 20, 100f + row * 84f, 635, 64, 30);
                    ButtonManager button = Button(section, actions[row].Key + "Button",
                        KeyBindings.BindingDisplayName(binding.BindingPath), 700, 100f + row * 84f, 250, 64, null);
                    button.onClick.AddListener(() =>
                    {
                        CancelRebind();
                        bindingToRebind = binding;
                        bindingButton = button;
                        // Submit keys are available for rebinding, so do not forward them to the button.
                        EventSystem.current?.SetSelectedGameObject(null);
                        SetButtonLabel(bindingButton, "Press a key...");
                        CaptureBinding();
                    });
                    Button(section, actions[row].Key + "ClearButton", "×", 970, 100f + row * 84f, 60, 64, () =>
                    {
                        CancelRebind();
                        bindingToRebind = binding;
                        bindingButton = button;
                        ApplyBinding(string.Empty);
                    });
                }

                y += height + 40;
            }

            // Leave enough space to align even a short final section with the viewport top.
            float lastTop = groups.Length == 0 ? 0 : -keySections[groups.Last().Key].anchoredPosition.y;
            keyRows.sizeDelta = new(0, Mathf.Max(y - 40, lastTop + 570));
            keyScroll.onValueChanged.AddListener(_ => UpdateKeyCategory());
            UpdateKeyCategory();
        }

        /// <summary>Captures a key with the shared Input System rebinding operation.</summary>
        private void CaptureBinding()
        {
            try
            {
                KeyBindings.StartInteractiveRebind(bindingToRebind, ApplyBinding, () => FinishRebind(restoreFocus: true));
            }
            catch (InvalidOperationException exception)
            {
                Debug.LogWarning($"Could not start key capture. {exception.Message}\n", this);
                FinishRebind(restoreFocus: true);
            }
        }

        /// <summary>Applies or clears a binding and keeps listening if another action already uses the key.</summary>
        /// <param name="path">The keyboard control path, or an empty string to unbind the action.</param>
        private void ApplyBinding(string path)
        {
            try
            {
                KeyBindings.SetBindingForPath(bindingToRebind, path);
                bindingSaveWarning.text = "";
            }
            catch (KeyMap.KeyBindingsExistsException)
            {
                SetButtonLabel(bindingButton, "Key in use");
                CaptureBinding();
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"Could not save the key binding. This session will use the new key. {exception.Message}\n", this);
                bindingSaveWarning.text = "Key binding could not be saved. It is active for this session and will be lost when SEE restarts.";
            }
            FinishRebind(restoreFocus: true);
        }

        /// <summary>
        /// Returns the label displayed for a keyboard action category.
        /// </summary>
        /// <param name="category">The action category to display.</param>
        /// <returns>The category label shown in the menu.</returns>
        private static string CategoryName(KeyActionCategory category) => category == KeyActionCategory.CodeViewer ? "Code Viewer" : category.ToString();

        /// <summary>
        /// Scrolls the continuous binding list to the requested section heading.
        /// </summary>
        /// <param name="category">The action category to display.</param>
        private void ShowKeyCategory(KeyActionCategory category)
        {
            CancelRebind();
            Canvas.ForceUpdateCanvases();
            keyScroll.StopMovement();
            float maximum = Mathf.Max(0, keyRows.rect.height - keyScroll.viewport.rect.height);
            float offset = Mathf.Clamp(-keySections[category].anchoredPosition.y, 0, maximum);
            keyScroll.verticalNormalizedPosition = maximum > 0 ? 1 - offset / maximum : 1;
            UpdateKeyCategory();
        }

        /// <summary>
        /// Highlights the section at the viewport top after scrolling and reveals its anchor.
        /// </summary>
        private void UpdateKeyCategory()
        {
            KeyActionCategory? category = null;
            float top = Mathf.Max(0, keyRows.anchoredPosition.y);
            foreach (KeyValuePair<KeyActionCategory, RectTransform> section in keySections)
            {
                if (category == null || -section.Value.anchoredPosition.y <= top + 1)
                {
                    category = section.Key;
                }
            }

            if (category == activeKeyCategory)
            {
                return;
            }

            activeKeyCategory = category;
            foreach (KeyValuePair<KeyActionCategory, ButtonManager> button in categoryButtons)
            {
                SetButtonColor(button.Value, button.Key == category ? accent : Color.clear);
            }

            if (category.HasValue)
            {
                RectTransform anchor = (RectTransform)categoryButtons[category.Value].transform.parent;
                float anchorTop = -anchor.anchoredPosition.y;
                float visibleTop = keyCategoryScroll.content.anchoredPosition.y;
                float viewportHeight = keyCategoryScroll.viewport.rect.height;
                float target = Mathf.Clamp(visibleTop, anchorTop + anchor.rect.height - viewportHeight, anchorTop);
                float maximum = Mathf.Max(0, keyCategoryScroll.content.rect.height - viewportHeight);
                keyCategoryScroll.StopMovement();
                keyCategoryScroll.verticalNormalizedPosition = maximum > 0 ? 1 - Mathf.Clamp(target, 0, maximum) / maximum : 1;
            }
        }
    }
}
