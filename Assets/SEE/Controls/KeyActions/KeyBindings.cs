using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.Utilities;

/// <summary>
/// Keyboard actions, binding persistence and their tests.
/// </summary>
namespace SEE.Controls.KeyActions
{
    /// <summary>
    /// Provides access to SEE's central Input System actions and legacy preference import.
    /// </summary>
    internal static class KeyBindings
    {
        /// <summary>
        /// The name of the keyboard action file for SEE. Contains
        /// all registered actions and their default bindings.
        /// It is a <see cref="InputActionAsset"/> file.
        /// </summary>
        private const string keyboardActionAssetFile = "SEEKeyboardActions";

        /// <summary>
        /// Path to the legacy key bindings file imported for existing installations.
        /// </summary>
        private static readonly string keyBindingsPath = Application.dataPath + "/StreamingAssets/KeyBindings.json";

        /// <summary>
        /// The non-null path used to load and save Input System binding overrides.
        /// Configure it before loading bindings when using a separate settings profile.
        /// </summary>
        internal static string InputBindingOverridesPath { get; set; } = Application.persistentDataPath + "/SEEInputBindingOverrides.json";

        /// <summary>
        /// Mapping of every <see cref="KeyAction"/> onto its currently
        /// bound <see cref="KeyActionDescriptor"/>.
        /// </summary>
        /// <remarks>Key actions can be re-bound.</remarks>
        private static readonly KeyMap keyBindings = new();

        /// <summary>
        /// Central desktop action asset. The action map is loaded from Resources and enabled
        /// after persisted overrides or legacy preferences have been applied.
        /// </summary>
        private static InputActionAsset inputActionAsset;

        /// <summary>The action map containing SEE's desktop keyboard actions.</summary>
        private static InputActionMap inputActionMap;

        /// <summary>Whether bindings have been loaded and the action map enabled.</summary>
        private static bool bindingsLoaded;

        /// <summary>Whether loading the bindings failed in <see cref="TryLoadKeyBindings"/>.</summary>
        private static bool loadingFailed;

        /// <summary>
        /// The active interactive keyboard rebind operation, if one is running.
        /// </summary>
        private static InputActionRebindingExtensions.RebindingOperation activeRebinding;

        /// <summary>Versioned envelope used to persist Input System binding overrides.</summary>
        [Serializable]
        private class BindingOverrideData
        {
            /// <summary>Schema version, serialized under the existing lowercase JSON field name.</summary>
            [JsonProperty("version")]
            internal int Version { get; set; }

            /// <summary>Override payload, serialized under the existing lowercase JSON field name.</summary>
            [JsonProperty("overrides")]
            internal string Overrides { get; set; }
        }

        /// <summary>
        /// An exception indicating that the Input Action asset does not match SEE's
        /// registered actions, e.g., because the SEE map or a default binding is missing.
        /// </summary>
        internal class InvalidInputActionAssetException : Exception
        {
            /// <summary>Creates an exception for a malformed Input Action asset.</summary>
            /// <param name="message">Description of the inconsistency.</param>
            internal InvalidInputActionAssetException(string message) : base(message) { }
        }

        /// <summary>
        /// Returns true if the user has pressed down a key requesting the given <paramref name="keyAction"/>
        /// in the last frame.
        ///
        /// Unlike <see cref="IsPressed(KeyAction)"/>, it fires only once, then immediately
        /// returns false, even if the user keeps holding the key.
        /// </summary>
        /// <param name="keyAction">The <see cref="KeyAction"/> to check.</param>
        /// <returns>True if the user has pressed a key requesting the given <paramref name="keyAction"/>.</returns>
        /// <remarks>Note the difference to <see cref="IsPressed(KeyAction)"/> described there.</remarks>
        internal static bool IsDown(KeyAction keyAction)
        {
            bool pressed = !SEEInput.GameplayInputBlocked && TryGetInputAction(keyAction, out InputAction action)
                && action.WasPressedThisFrame();
            if (pressed && keyAction == KeyAction.Cancel)
            {
                EscapeConsumedFrame = Time.frameCount;
            }
            return pressed;
        }

        /// <summary>The frame in which an existing action used the cancel input.</summary>
        internal static int EscapeConsumedFrame { get; private set; } = -1;

        /// <summary>Allows the menu's own shortcut while gameplay input is blocked.</summary>
        /// <returns>True if the settings-menu shortcut was pressed during this frame.</returns>
        internal static bool IsPauseMenuShortcutDown()
        {
            return TryGetInputAction(KeyAction.ToggleSettings, out InputAction action) && action.WasPressedThisFrame();
        }

        /// <summary>
        /// Returns true if the user is pressing a key requesting the given <paramref name="keyAction"/>.
        ///
        /// Unlike <see cref="IsDown(KeyAction)"/>, it returns true for every single frame that
        /// the key is physically held down.
        /// </summary>
        /// <param name="keyAction">The <see cref="KeyAction"/> to check.</param>
        /// <returns>True if the user has pressed a key requesting the given <paramref name="keyAction"/>.</returns>
        /// <remarks>The difference to <see cref="IsDown(KeyAction)"/> is that the latter
        /// yields true only once when the key is pressed, while this method returns true in
        /// every frame while the user holds the key.</remarks>
        internal static bool IsPressed(KeyAction keyAction)
        {
            return !SEEInput.GameplayInputBlocked && TryGetInputAction(keyAction, out InputAction action) && action.IsPressed();
        }

        /// <summary>
        /// Checks whether the given key was pressed this frame using the Input System.
        /// </summary>
        /// <param name="key">Key whose press state is checked.</param>
        /// <returns>True if the corresponding direct action was pressed this frame
        /// and <see cref="SEEInput.KeyboardShortcutsEnabled"/>.</returns>
        /// <remarks>A key press triggers something on its own (e.g., Escape cancels), just like a
        /// shortcut, so it is ignored while keyboard shortcuts are disabled, e.g., while the user
        /// types into an input field or rebinds a key. <see cref="IsKeyPressed"/> and
        /// <see cref="IsKeyUp"/> are not affected: a held modifier only modifies mouse
        /// interactions, and a release must still be seen to end what the press started.
        /// These held and released queries still honor <see cref="SEEInput.GameplayInputBlocked"/>.</remarks>
        internal static bool IsKeyDown(Key key)
        {
            bool pressed = SEEInput.KeyboardShortcutsEnabled
                && TryGetDirectKeyAction(key, out InputAction action) && action.WasPressedThisFrame();
            if (pressed && key == Key.Escape)
            {
                EscapeConsumedFrame = Time.frameCount;
            }
            return pressed;
        }

        /// <summary>
        /// Checks whether the given key is held using the Input System.
        /// </summary>
        /// <param name="key">Key whose held state is checked.</param>
        /// <returns>True while the corresponding direct action is pressed.</returns>
        internal static bool IsKeyPressed(Key key)
        {
            return !SEEInput.GameplayInputBlocked && TryGetDirectKeyAction(key, out InputAction action) && action.IsPressed();
        }

        /// <summary>
        /// Checks whether the given key was released this frame using the Input System.
        /// </summary>
        /// <param name="key">Key whose release state is checked.</param>
        /// <returns>True if the corresponding direct action was released this frame.</returns>
        internal static bool IsKeyUp(Key key)
        {
            return !SEEInput.GameplayInputBlocked && TryGetDirectKeyAction(key, out InputAction action) && action.WasReleasedThisFrame();
        }

        /// <summary>Checks whether the player-menu action for a digit was pressed this frame.</summary>
        /// <param name="digit">Digit from 0 through 9.</param>
        /// <returns>True if the digit action was pressed; otherwise false.</returns>
        internal static bool IsPlayerMenuDigitDown(int digit)
        {
            if (digit < 0 || digit > 9)
            {
                return false;
            }
            if (!TryLoadKeyBindings())
            {
                return false;
            }
            InputAction action = GetInputActionMap().FindAction("PlayerMenuDigit" + digit, throwIfNotFound: false);
            return !SEEInput.GameplayInputBlocked && action != null && action.WasPressedThisFrame();
        }

        /// <summary>
        /// Checks whether the given mouse button was pressed this frame.
        /// </summary>
        /// <param name="button">Unity mouse button index: 0 left, 1 right, 2 middle.</param>
        /// <returns>True if that button was pressed this frame.</returns>
        internal static bool IsMouseButtonDown(int button)
        {
            return !SEEInput.GameplayInputBlocked && TryGetMouseButton(button, out ButtonControl control) && control.wasPressedThisFrame;
        }

        /// <summary>
        /// Checks whether the given mouse button is held.
        /// </summary>
        /// <param name="button">Unity mouse button index: 0 left, 1 right, 2 middle.</param>
        /// <returns>True while that button is pressed.</returns>
        internal static bool IsMouseButtonPressed(int button)
        {
            return !SEEInput.GameplayInputBlocked && TryGetMouseButton(button, out ButtonControl control) && control.isPressed;
        }

        /// <summary>
        /// Checks whether the given mouse button was released this frame.
        /// </summary>
        /// <param name="button">Unity mouse button index: 0 left, 1 right, 2 middle.</param>
        /// <returns>True if that button was released this frame.</returns>
        internal static bool IsMouseButtonUp(int button)
        {
            return !SEEInput.GameplayInputBlocked && TryGetMouseButton(button, out ButtonControl control) && control.wasReleasedThisFrame;
        }

        /// <summary>
        /// Reads the current vertical mouse wheel delta, or zero when no mouse is connected.
        /// </summary>
        internal static float MouseScrollDeltaY => SEEInput.GameplayInputBlocked ? 0f : Mouse.current?.scroll.ReadValue().y ?? 0f;

        /// <summary>Finds the Input System control for a Unity mouse button index.</summary>
        /// <param name="button">Unity mouse button index.</param>
        /// <param name="control">The matching button control, or null if unavailable.</param>
        /// <returns>True if the mouse and requested button control are available.</returns>
        private static bool TryGetMouseButton(int button, out ButtonControl control)
        {
            Mouse mouse = Mouse.current;
            control = mouse == null ? null : button switch
            {
                0 => mouse.leftButton,
                1 => mouse.rightButton,
                2 => mouse.middleButton,
                _ => null
            };
            return control != null;
        }

        /// <summary>Finds a direct Input System action for a supported modifier or Escape key.</summary>
        /// <param name="key">Key to look up.</param>
        /// <param name="action">Matching action, or null if the key has no direct action.</param>
        /// <returns>True if a matching action exists.</returns>
        private static bool TryGetDirectKeyAction(Key key, out InputAction action)
        {
            action = null;
            string actionName = DirectActionNameFor(key);
            if (actionName == null)
            {
                return false;
            }
            if (!TryLoadKeyBindings())
            {
                return false;
            }
            action = GetInputActionMap().FindAction(actionName, throwIfNotFound: false);
            return action != null;
        }

        /// <summary>Maps a direct keyboard key to its fixed action name.</summary>
        /// <param name="key">Key to map.</param>
        /// <returns>Action name, or null when the key is not mapped directly.</returns>
        private static string DirectActionNameFor(Key key)
        {
            return key.ToString() switch
            {
                "LeftCtrl" => "DirectLeftControl",
                "RightCtrl" => "DirectRightControl",
                "LeftShift" => "DirectLeftShift",
                "RightShift" => "DirectRightShift",
                "Escape" => "DirectEscape",
                _ => null
            };
        }

        /// <summary>
        /// Gets an enabled Input System action corresponding to the currently persisted key binding.
        /// </summary>
        /// <param name="keyAction">SEE action to look up.</param>
        /// <param name="action">Matching action, or null if it is absent from the action map.</param>
        /// <returns>True if the action exists in the loaded map.</returns>
        private static bool TryGetInputAction(KeyAction keyAction, out InputAction action)
        {
            action = null;
            if (!TryLoadKeyBindings())
            {
                return false;
            }
            action = GetInputActionMap().FindAction(keyAction.ToString(), throwIfNotFound: false);
            return action != null;
        }

        /// <summary>
        /// Like <see cref="LoadKeyBindings"/>, but for the per-frame input queries: if the
        /// Input Action asset cannot be loaded or does not match the registered actions,
        /// the error is logged once and false is returned instead of throwing; later calls
        /// return false immediately, so that every key query just reports "not pressed".
        /// </summary>
        /// <returns>True if the key bindings are loaded and the action map is enabled.</returns>
        private static bool TryLoadKeyBindings()
        {
            if (bindingsLoaded)
            {
                return true;
            }
            if (loadingFailed)
            {
                return false;
            }
            try
            {
                LoadKeyBindings();
                return true;
            }
            catch (Exception exception)
            {
                loadingFailed = true;
                Debug.LogError($"Could not load the key bindings. Keyboard shortcuts are disabled: {exception.Message}\n");
                return false;
            }
        }

        /// <summary>Loads the action asset and returns SEE's action map.</summary>
        /// <returns>The action map named <c>SEE</c>.</returns>
        /// <exception cref="System.IO.FileNotFoundException">The action asset cannot be loaded from the resources.</exception>
        /// <exception cref="InvalidInputActionAssetException">The action asset does not contain the map.</exception>
        private static InputActionMap GetInputActionMap()
        {
            if (inputActionMap == null)
            {
                inputActionAsset = Resources.Load<InputActionAsset>(keyboardActionAssetFile);
                if (inputActionAsset == null)
                {
                    throw new FileNotFoundException($"Could not load keyboard actions from {keyboardActionAssetFile}.");
                }
                else
                {
                    Debug.Log($"Loaded keyboard actions from {keyboardActionAssetFile}\n");
                }
                inputActionMap = inputActionAsset.FindActionMap("SEE", throwIfNotFound: false);
                if (inputActionMap == null)
                {
                    throw new InvalidInputActionAssetException($"The keyboard actions {keyboardActionAssetFile} has no SEE map.");
                }
            }
            return inputActionMap;
        }

        /// <summary>Applies registered descriptor paths as overrides to the action map.</summary>
        /// <remarks>Null paths leave actions unchanged; empty paths unbind them.</remarks>
        private static void ApplyRegisteredBindingPaths()
        {
            InputActionMap actionMap = GetInputActionMap();
            foreach (KeyValuePair<KeyAction, KeyActionDescriptor> binding in keyBindings)
            {
                InputAction action = actionMap.FindAction(binding.Key.ToString(), throwIfNotFound: false);
                if (action == null || action.bindings.Count == 0 || binding.Value.BindingPath == null)
                {
                    continue;
                }
                if (!string.Equals(action.bindings[0].path, binding.Value.BindingPath, StringComparison.OrdinalIgnoreCase))
                {
                    action.ApplyBindingOverride(0, binding.Value.BindingPath);
                }
            }
        }

        /// <summary>Writes current binding overrides to the versioned persistent settings file.</summary>
        /// <exception cref="System.IO.IOException">The settings file cannot be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The process does not have permission to write the settings file.</exception>
        private static void SaveBindingOverrides()
        {
            BindingOverrideData data = new()
            {
                Version = 1,
                Overrides = inputActionAsset.SaveBindingOverridesAsJson()
            };
            System.IO.File.WriteAllText(InputBindingOverridesPath,
                JsonConvert.SerializeObject(data, Formatting.Indented));
        }

        /// <summary>Initializes registered descriptors from the Input Action asset's defaults.</summary>
        /// <param name="actionMap">Map containing one default binding for each registered action.</param>
        /// <exception cref="InvalidInputActionAssetException">A registered action is missing or does not have exactly one binding.</exception>
        private static void InitializeDescriptorsFromAssetDefaults(InputActionMap actionMap)
        {
            foreach (KeyValuePair<KeyAction, KeyActionDescriptor> binding in keyBindings)
            {
                InputAction action = actionMap.FindAction(binding.Key.ToString(), throwIfNotFound: false);
                if (action == null)
                {
                    throw new InvalidInputActionAssetException($"Input Action binding for {binding.Key} not found.");
                }
                int count = action.bindings.Count;
                if (count > 1)
                {
                    throw new InvalidInputActionAssetException($"Input Action asset has multiple default bindings for {binding.Key}.");
                }
                if (count == 0)
                {
                    throw new InvalidInputActionAssetException($"Input Action asset has no default bindings for {binding.Key}.");
                }
                binding.Value.BindingPath = action.bindings[0].path;
            }
        }

        /// <summary>
        /// Dumps the content of <paramref name="actionMap"/>.
        /// Can be used for debugging.
        /// </summary>
        /// <param name="actionMap">The map to be dumped.</param>
        private static void Dump(InputActionMap actionMap)
        {
            foreach (InputAction action in actionMap.actions)
            {
                Debug.Log($"Action {action.name} has {action.bindings.Count} bindings.\n");
                foreach (InputBinding binding in action.bindings)
                {
                    Debug.Log($"  Binding path: {binding.path}\n");
                }
            }
        }

        /// <summary>Converts a stored legacy key name to a keyboard path when it is recognized.</summary>
        /// <param name="keyCodeName">Legacy Unity <see cref="KeyCode"/> name.</param>
        /// <param name="bindingPath">Converted path, or null if the name is not supported.</param>
        /// <returns>True if the legacy name was converted to a keyboard path.</returns>
        internal static bool TryKeyboardPathFor(string keyCodeName, out string bindingPath)
        {
            bindingPath = null;
            if (!Enum.TryParse(keyCodeName, ignoreCase: true, out KeyCode keyCode)
                || !Enum.IsDefined(typeof(KeyCode), keyCode))
            {
                return false;
            }
            bindingPath = KeyboardPathFor(keyCode);
            return !string.IsNullOrEmpty(bindingPath);
        }
        /// <summary>
        /// Converts the legacy Unity KeyCode name to an Input System keyboard control path.
        /// The mapping preserves the physical-key semantics of the existing bindings.
        /// </summary>
        /// <param name="keyCode">Legacy key code to convert.</param>
        /// <returns>Keyboard control path, or null for unsupported keys.</returns>
        private static string KeyboardPathFor(KeyCode keyCode)
        {
            if (keyCode == KeyCode.None || keyCode.ToString().StartsWith("Mouse", StringComparison.Ordinal))
            {
                return null;
            }
            string name = keyCode.ToString();
            if (name.StartsWith("Alpha", StringComparison.Ordinal))
            {
                name = name.Substring("Alpha".Length);
            }
            else if (name.StartsWith("Keypad", StringComparison.Ordinal))
            {
                name = "Numpad" + name.Substring("Keypad".Length);
            }
            else
            {
                name = name switch
                {
                    "Return" => "Enter",
                    "LeftControl" => "LeftCtrl",
                    "RightControl" => "RightCtrl",
                    "LeftCommand" => "LeftMeta",
                    "RightCommand" => "RightMeta",
                    "LeftApple" => "LeftMeta",
                    "RightApple" => "RightMeta",
                    "LeftWindows" => "LeftMeta",
                    "RightWindows" => "RightMeta",
                    "Print" => "PrintScreen",
                    "Menu" => "ContextMenu",
                    "AltGr" => "RightAlt",
                    _ => name
                };
            }

            // Many KeyCodes have no counterpart on the Input System keyboard, e.g.,
            // joystick buttons or shifted characters such as Exclaim or Hash.
            return IsKeyboardControlName(name) ? "<Keyboard>/" + char.ToLowerInvariant(name[0]) + name.Substring(1) : null;
        }

        /// <summary>
        /// Names and aliases of all controls of the Input System's keyboard layout (case-insensitive).
        /// Loaded on first use.
        /// </summary>
        private static HashSet<string> keyboardControlNames;

        /// <summary>
        /// True if <paramref name="controlName"/> is the name or an alias of a control of the
        /// Input System's keyboard layout, i.e., if <c>&lt;Keyboard&gt;/controlName</c> denotes
        /// an existing key. The comparison is case-insensitive like Input System control paths.
        /// </summary>
        /// <param name="controlName">Control name to check, e.g., <c>printScreen</c>.</param>
        /// <returns>True if the keyboard has such a control.</returns>
        internal static bool IsKeyboardControlName(string controlName)
        {
            if (keyboardControlNames == null)
            {
                HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
                foreach (InputControlLayout.ControlItem control in InputSystem.LoadLayout("Keyboard").controls)
                {
                    names.Add(control.name.ToString());
                    foreach (InternedString alias in control.aliases)
                    {
                        names.Add(alias.ToString());
                    }
                }
                keyboardControlNames = names;
            }
            return !string.IsNullOrEmpty(controlName) && keyboardControlNames.Contains(controlName);
        }

        /// <summary>
        /// Returns true if <paramref name="keyAction"/> is bound, in which case <paramref name="descriptor"/>
        /// will contain the <see cref="KeyActionDescriptor"/> <paramref name="keyAction"/> is bound
        /// to. If <paramref name="keyAction"/> is not bound, false will be returned and
        /// <paramref name="descriptor"/> is undefined.
        /// </summary>
        /// <param name="keyAction">Action to be looked up.</param>
        /// <param name="descriptor">The descriptor <paramref name="keyAction"/> is bound to or
        /// undefined.</param>
        /// <returns>True if <paramref name="keyAction"/> is bound.</returns>
        internal static bool TryGetKeyActionDescriptor(KeyAction keyAction, out KeyActionDescriptor descriptor)
        {
            if (!TryLoadKeyBindings())
            {
                descriptor = null;
                return false;
            }
            return keyBindings.TryGetValue(keyAction, out descriptor);
        }

        /// <summary>
        /// Starts Input System's interactive rebinding workflow for a registered action.
        /// Only keyboard controls are accepted by the current settings interface.
        /// </summary>
        /// <param name="descriptor">Registered binding selected by the user.</param>
        /// <param name="completed">Callback receiving the candidate path after capture.</param>
        /// <param name="cancelled">Callback invoked when capture is cancelled or cannot start.</param>
        /// <remarks>The selected action is temporarily disabled while Unity captures a control.</remarks>
        /// <exception cref="InvalidOperationException">The action cannot be rebound in its current state.</exception>
        internal static void StartInteractiveRebind(KeyActionDescriptor descriptor,
                                                    Action<string> completed,
                                                    Action cancelled)
        {
            if (!TryGetKeyActionForDescriptor(descriptor, out KeyAction keyAction)
                || !TryGetInputAction(keyAction, out InputAction action))
            {
                cancelled?.Invoke();
                return;
            }

            string candidatePath = null;
            bool actionWasEnabled = action.enabled;
            if (actionWasEnabled)
            {
                action.Disable();
            }

            InputActionRebindingExtensions.RebindingOperation rebindOperation = action.PerformInteractiveRebinding()
                .WithControlsHavingToMatchPath("<Keyboard>")
                .WithCancelingThrough("<Keyboard>/escape")
                // Keep the action unchanged until the user confirms the new binding.
                .OnApplyBinding((_, path) => candidatePath = path)
                .OnComplete(operation =>
                {
                    string path = candidatePath;
                    operation.Dispose();
                    activeRebinding = null;
                    if (actionWasEnabled)
                    {
                        action.Enable();
                    }
                    if (string.IsNullOrEmpty(path))
                    {
                        cancelled?.Invoke();
                    }
                    else
                    {
                        completed?.Invoke(path);
                    }
                })
                .OnCancel(operation =>
                {
                    operation.Dispose();
                    activeRebinding = null;
                    if (actionWasEnabled)
                    {
                        action.Enable();
                    }
                    cancelled?.Invoke();
                });
            activeRebinding = rebindOperation;
            try
            {
                rebindOperation.Start();
            }
            catch
            {
                activeRebinding = null;
                rebindOperation.Dispose();
                if (actionWasEnabled)
                {
                    action.Enable();
                }
                throw;
            }
        }

        /// <summary>Cancels the active interactive rebind, if any.</summary>
        internal static void CancelInteractiveRebind()
        {
            if (activeRebinding != null)
            {
                InputActionRebindingExtensions.RebindingOperation operation = activeRebinding;
                activeRebinding = null;
                // Cancel invokes the registered callback synchronously, which owns disposal.
                operation.Cancel();
            }
        }

        /// <summary>Returns a human-readable label for an Input System control path.</summary>
        /// <param name="bindingPath">Control path to display.</param>
        /// <returns>Readable control name, or <c>Unbound</c> for an empty path.</returns>
        internal static string BindingDisplayName(string bindingPath)
        {
            return string.IsNullOrEmpty(bindingPath)
                ? "Unbound"
                : InputControlPath.ToHumanReadableString(bindingPath,
                    InputControlPath.HumanReadableStringOptions.OmitDevice);
        }

        /// <summary>Gets the display label for a registered action's current binding.</summary>
        /// <param name="keyAction">SEE action whose label is requested.</param>
        /// <param name="displayName">Current readable label when the action is registered.</param>
        /// <returns>True if the action is registered and has a non-empty binding.</returns>
        internal static bool TryGetBindingDisplayName(KeyAction keyAction, out string displayName)
        {
            if (TryLoadKeyBindings() && keyBindings.TryGetValue(keyAction, out KeyActionDescriptor descriptor))
            {
                displayName = BindingDisplayName(descriptor.BindingPath);
                return !string.IsNullOrEmpty(descriptor.BindingPath);
            }
            displayName = null;
            return false;
        }

        /// <summary>Finds the registered action associated with a descriptor instance.</summary>
        /// <param name="descriptor">Descriptor to find.</param>
        /// <param name="keyAction">Associated action, or the default enum value if not found.</param>
        /// <returns>True if the descriptor belongs to a registered action.</returns>
        private static bool TryGetKeyActionForDescriptor(KeyActionDescriptor descriptor, out KeyAction keyAction)
        {
            foreach (KeyValuePair<KeyAction, KeyActionDescriptor> binding in keyBindings)
            {
                if (ReferenceEquals(binding.Value, descriptor))
                {
                    keyAction = binding.Key;
                    return true;
                }
            }
            keyAction = default;
            return false;
        }

        /// <summary>
        /// Registers the metadata for the given action. Its default binding comes from the Input Action asset.
        /// </summary>
        /// <param name="keyAction">The action's stable identifier.</param>
        /// <param name="name">The short name shown for the action.</param>
        /// <param name="scope">The category containing the action.</param>
        /// <param name="description">The help message shown for the action.</param>
        private static void Register(KeyAction keyAction, string name, KeyActionCategory scope, string description)
        {
            try
            {
                keyBindings.Bind(keyAction, new KeyActionDescriptor(name, description, scope));
            }
            catch (Exception ex)
            {
                // Because this method is called by the static initializer, it represents an internal
                // problem. The user is not responsible for it. We do not show a notification.
                Debug.LogError(ex.Message + "\n");
            }
        }

        /// <summary>
        /// Registers all available <see cref="KeyAction"/>s.
        /// </summary>
        static KeyBindings()
        {
            // Ctrl-Z/Ctrl-Y are reserved for Undo/Redo; digits 0-9 are reserved for the player menu.

            // Note: The order of the key actions is important. They are displayed to the
            // user in the order of appearance here.

            // General
            Register(KeyAction.Help, "Help",
                     KeyActionCategory.General, "Provides help");
            Register(KeyAction.ToggleMenu, "Toggle menu",
                     KeyActionCategory.General, "Toggles the user-action menu.");
            Register(KeyAction.ToggleSettings, "Toggle settings",
                     KeyActionCategory.General, "Turns on/off the settings menu.");
            Register(KeyAction.ConfigMenu, "Config",
                     KeyActionCategory.General, "Opens/closes the configuration menu.");
            Register(KeyAction.ToggleBrowser, "Toggle browser",
                     KeyActionCategory.General, "Turns on/off the browser.");
            Register(KeyAction.ToggleMirror, "Toggle mirror",
                     KeyActionCategory.General, "Turns on/off the mirror.");
            Register(KeyAction.Undo, "Undo",
                     KeyActionCategory.General, "Undoes the last action.");
            Register(KeyAction.Redo, "Redo",
                     KeyActionCategory.General, "Re-does the last action.");
            Register(KeyAction.CloseNotifications, "Close notifications",
                     KeyActionCategory.General, "Clears all notifications.");
            Register(KeyAction.ToggleFaceCam, "Toggle face cam",
                     KeyActionCategory.General, "Toggles the face camera on or off.");
            Register(KeyAction.ToggleFaceCamPosition, "Toggle face-cam position",
                     KeyActionCategory.General, "Toggles the position of the FaceCam on the player's face.");
            Register(KeyAction.ToggleVoiceControl, "Toggle voice control",
                     KeyActionCategory.General, "Toggles voice controlled commands.");
            Register(KeyAction.OpenSnapshotWindow, "Open snapshot window",
                     KeyActionCategory.General, "Opens the snapshot window.");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Ask SEE (AI agent); like the agent itself, only in the Editor and development builds.
            Register(KeyAction.AskSee, "Ask SEE",
                     KeyActionCategory.General,
                     "Opens the Ask SEE box to ask an AI agent about the code. "
                     + "With Ctrl, Alt or Shift: debug keys of the agent's city effects.");
#endif

            // Movement
            Register(KeyAction.BoostCameraSpeed, "Boost speed",
                     KeyActionCategory.Movement, "Boosts the speed of the player movement. While pressed, movement is faster.");
            Register(KeyAction.MoveForward, "Move forward",
                     KeyActionCategory.Movement, "Move forward.");
            Register(KeyAction.MoveBackward, "Move backward",
                     KeyActionCategory.Movement, "Move backward.");
            Register(KeyAction.MoveRight, "Move right",
                     KeyActionCategory.Movement, "Move to the right.");
            Register(KeyAction.MoveLeft, "Move left",
                     KeyActionCategory.Movement, "Move to the left.");
            Register(KeyAction.MoveUp, "Move up",
                     KeyActionCategory.Movement, "Move up.");
            Register(KeyAction.MoveDown, "Move down",
                     KeyActionCategory.Movement, "Move down.");

            // MetricCharts
            Register(KeyAction.ToggleCharts, "Toggle charts",
                     KeyActionCategory.MetricCharts, "Turns the metric charts on/off.");
            Register(KeyAction.ToggleMetricHoveringSelection, "Toggle metric hovering/selection",
                     KeyActionCategory.MetricCharts, "Toggles hovering/selection for markers in metric charts.");
            Register(KeyAction.ToggleHolisticMetricsMenu, "Toggle metrics menu",
                     KeyActionCategory.MetricCharts, "Toggles the menu for holistic code metrics");

            // Browsing
            Register(KeyAction.TreeView, "Tree view and Search",
                     KeyActionCategory.Browsing, "Opens/closes the tree view window.");
            Register(KeyAction.ToggleEdges, "Toggle edges",
                     KeyActionCategory.Browsing, "Toggles the visibility of all edges of a hovered code city.");
            Register(KeyAction.Unselect, "Unselect",
                     KeyActionCategory.Browsing, "Forgets all currently selected objects.");
            Register(KeyAction.Cancel, "Cancel",
                     KeyActionCategory.Browsing, "Cancels an action.");
            Register(KeyAction.Reset, "Reset",
                     KeyActionCategory.Browsing, "Resets a code city to its original position and scale.");
            Register(KeyAction.ZoomInto, "Zoom in",
                     KeyActionCategory.Browsing, "To zoom into a city.");
            Register(KeyAction.Snap, "Snap",
                     KeyActionCategory.Browsing, "Snap move/rotate city.");
            Register(KeyAction.DragHovered, "Drag hovered",
                     KeyActionCategory.Browsing, "Drag code city.");
            Register(KeyAction.ToggleCameraLock, "Toggle camera lock",
                     KeyActionCategory.Browsing, "Toggles between the locked and free camera mode.");
            Register(KeyAction.Pointing, "Point",
                     KeyActionCategory.Browsing, "Toggles between Pointing.");
            Register(KeyAction.HandAnimations, "Hand animations",
                KeyActionCategory.Browsing, "Switches the hand animations with MediaPipe on and off.");

            // Evolution
            Register(KeyAction.SetMarker, "Set marker",
                     KeyActionCategory.Evolution, "Sets a new marker.");
            Register(KeyAction.DeleteMarker, "Delete marker",
                     KeyActionCategory.Evolution, "Deletes a marker.");
            Register(KeyAction.ToggleEvolutionCanvases, "Toggle evolution canvases",
                     KeyActionCategory.Evolution, "Toggles between between the two canvases for the animation and selection of a revision.");

            // Animation
            Register(KeyAction.Previous, "Previous",
                     KeyActionCategory.Animation, "Go to previous element in the animation.");
            Register(KeyAction.Next, "Next",
                     KeyActionCategory.Animation, "Go to next element in the animation.");
            Register(KeyAction.ToggleAutoPlay, "Toggle auto play",
                     KeyActionCategory.Animation, "Toggles auto play of the animation.");
            Register(KeyAction.IncreaseAnimationSpeed, "Increase animation speed",
                     KeyActionCategory.Animation, "Doubles animation speed.");
            Register(KeyAction.DecreaseAnimationSpeed, "Decrease animation speed",
                     KeyActionCategory.Animation, "Halves animation speed.");

            // Debugging
            Register(KeyAction.ToggleExecutionOrder, "Toggle execution order",
                     KeyActionCategory.Debugging, "Toggles execution order (foward/backward).");
            Register(KeyAction.ExecuteToBreakpoint, "Execute to breakpoint",
                     KeyActionCategory.Debugging, "Continues execution until next breakpoint is reached.");
            Register(KeyAction.FirstStatement, "First statement",
                     KeyActionCategory.Debugging, "Execution is back to very first statement.");

            // Code Viewer
            Register(KeyAction.ShowWindowMenu, "Show window menu",
                     KeyActionCategory.CodeViewer, "Toggles the menu of the open windows.");
            // Chat
            Register(KeyAction.ToggleTextChat, "Toggle text chat",
                     KeyActionCategory.Chat, "Toggles the text chat.");
            Register(KeyAction.ToggleVoiceChat, "Toggle voice chat",
                     KeyActionCategory.Chat, "Toggles the voice chat.");
            Register(KeyAction.ToggleTranscription, "Toggle transcription",
                     KeyActionCategory.Chat, "Toggles the transcription of your voice chat. The text is shown to all players.");

            // Drawable
            Register(KeyAction.PartUndo, "Part undo",
                     KeyActionCategory.Drawable, "Undoes a part of the currently running action.");
            Register(KeyAction.MoveObjectUp, "Move object up",
                     KeyActionCategory.Drawable, "Moves the object up.");
            Register(KeyAction.MoveObjectDown, "Move object down",
                     KeyActionCategory.Drawable, "Moves the object down.");
            Register(KeyAction.MoveObjectLeft, "Move object left",
                     KeyActionCategory.Drawable, "Moves the object left.");
            Register(KeyAction.MoveObjectRight, "Move object right",
                     KeyActionCategory.Drawable, "Moves the object right.");
            Register(KeyAction.MoveObjectForward, "Move object forward",
                     KeyActionCategory.Drawable, "Moves the object forward.");
            Register(KeyAction.MoveObjectBackward, "Move object backward",
                     KeyActionCategory.Drawable, "Moves the object backward.");
            Register(KeyAction.DrawableManagerView, "Toggle drawable manager menu.",
                     KeyActionCategory.Drawable, "Turns on/off the drawable manager menu.");

            // CameraPaths
            Register(KeyAction.SavePathPosition, "Save position",
                     KeyActionCategory.CameraPaths, "Saves the current position when recording paths.");
            Register(KeyAction.TogglePathPlaying, "Toggle path playing",
                     KeyActionCategory.CameraPaths, "Starts/stops the automated camera movement along a path.");

            // EchoFace
            Register(KeyAction.ToggleEchoFace, "Toggle EchoFace",
                     KeyActionCategory.General, "Toggles facial tracking with EchoFace on and off.");
        }

        /// <summary>Applies and persists a new control path for a registered action.</summary>
        /// <param name="descriptor">Registered action descriptor to update.</param>
        /// <param name="path">New Input System control path, or an empty string to unbind the action.</param>
        /// <exception cref="ArgumentException">The descriptor has no matching Input System action.</exception>
        /// <exception cref="KeyMap.KeyBindingsExistsException">Another action already uses the path.</exception>
        /// <exception cref="System.IO.IOException">The updated overrides cannot be saved.</exception>
        /// <exception cref="UnauthorizedAccessException">The process cannot write the settings file.</exception>
        internal static void SetBindingForPath(KeyActionDescriptor descriptor, string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }
            LoadKeyBindings();
            if (!TryGetKeyActionForDescriptor(descriptor, out KeyAction keyAction))
            {
                throw new ArgumentException($"Could not find the Input Action for {descriptor.Name}.", nameof(descriptor));
            }
            InputAction action = inputActionMap.FindAction(keyAction.ToString(), throwIfNotFound: true);
            CheckNotReserved(action, descriptor, path);
            keyBindings.ResetBinding(descriptor, path);
            action.Disable();
            action.ApplyBindingOverride(0, path);
            action.Enable();
            SaveBindingOverrides();
        }

        /// <summary>
        /// Throws if <paramref name="path"/> is used by one of the fixed actions of the SEE map
        /// that cannot be rebound, i.e., the actions not registered as a <see cref="KeyAction"/>,
        /// such as the direct modifier and Escape keys or the player-menu digits. If a
        /// registered action used such a key, both actions would be triggered together.
        /// </summary>
        /// <remarks>Some actions share their default key with a fixed action by design
        /// (e.g., <see cref="KeyAction.DragHovered"/> and Left Ctrl). Rebinding such an
        /// action back to its own default is therefore allowed.</remarks>
        /// <param name="action">The registered action to be rebound.</param>
        /// <param name="descriptor">The descriptor of <paramref name="action"/>.</param>
        /// <param name="path">The new control path for <paramref name="action"/>.</param>
        /// <exception cref="KeyMap.KeyBindingsExistsException">A fixed action uses <paramref name="path"/>.</exception>
        private static void CheckNotReserved(InputAction action, KeyActionDescriptor descriptor, string path)
        {
            if (string.IsNullOrEmpty(path) || (action.bindings.Count > 0
                && string.Equals(action.bindings[0].path, path, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            HashSet<string> registered = new(keyBindings.Select(binding => binding.Key.ToString()));
            InputAction reserved = inputActionMap.actions.FirstOrDefault(
                other => !registered.Contains(other.name)
                         && other.bindings.Any(binding => string.Equals(binding.effectivePath, path,
                                                                        StringComparison.OrdinalIgnoreCase)));
            if (reserved != null)
            {
                throw new KeyMap.KeyBindingsExistsException($"Cannot register control path {path} for {descriptor.Name}."
                    + $" It is reserved for {reserved.name}.\n");
            }
        }

        /// <summary>
        /// Returns the current mapping of <see cref="KeyAction"/>s onto their
        /// <see cref="KeyActionDescriptor"/> grouped by their <see cref="KeyActionCategory"/>.
        /// </summary>
        /// <returns>Current mapping of key actions onto their descriptor.</returns>
        internal static IEnumerable<IGrouping<KeyActionCategory, KeyValuePair<KeyAction, KeyActionDescriptor>>> AllBindings()
        {
            LoadKeyBindings();
            return keyBindings.AllBindings();
        }

        /// <summary>Loads saved overrides or imports legacy preferences, then enables SEE's action map.</summary>
        /// <remarks>Initialization runs once. Invalid saved overrides fall back to asset defaults and legacy preferences.</remarks>
        /// <exception cref="System.IO.FileNotFoundException">The action asset cannot be loaded from the resources.</exception>
        /// <exception cref="InvalidInputActionAssetException">The action asset's registered actions do not match the descriptors.</exception>
        internal static void LoadKeyBindings()
        {
            if (bindingsLoaded)
            {
                return;
            }

            InputActionMap actionMap = GetInputActionMap();
            InitializeDescriptorsFromAssetDefaults(actionMap);
            if (File.Exists(InputBindingOverridesPath))
            {
                try
                {
                    string storedOverrides = File.ReadAllText(InputBindingOverridesPath);
                    BindingOverrideData storedData = JsonConvert.DeserializeObject<BindingOverrideData>(storedOverrides);
                    if (storedData != null && storedData.Version > 1)
                    {
                        throw new NotSupportedException($"Unsupported input binding settings version {storedData.Version}.");
                    }
                    // Accept an unwrapped Unity override string as well, for compatibility with
                    // development builds created before the versioned settings envelope.
                    string overrideJson = storedData != null && storedData.Version == 1
                        ? storedData.Overrides : storedOverrides;
                    if (storedData != null && storedData.Version == 1 && storedData.Overrides == null)
                    {
                        throw new InvalidDataException("The saved input binding overrides have no payload.");
                    }
                    inputActionAsset.LoadBindingOverridesFromJson(overrideJson);
                    RemoveConflictingOverrides(actionMap);
                    if (HasDuplicateRegisteredPaths())
                    {
                        throw new InvalidDataException("The saved input bindings contain duplicate control paths.");
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogError($"Could not load saved Input System bindings. SEE will try the legacy settings: {exception.Message}\n");
                    inputActionAsset.RemoveAllBindingOverrides();
                    InitializeDescriptorsFromAssetDefaults(actionMap);
                    TryImportLegacyBindings();
                    ApplyRegisteredBindingPaths();
                }
            }
            else
            {
                TryImportLegacyBindings();
                ApplyRegisteredBindingPaths();
            }

            actionMap.Enable();
            bindingsLoaded = true;
        }

        /// <summary>Copies effective paths from the loaded Input System actions into descriptors.</summary>
        /// <param name="actionMap">Map containing the actions with their effective bindings.</param>
        private static void CopyEffectivePathsToDescriptors(InputActionMap actionMap)
        {
            foreach (KeyValuePair<KeyAction, KeyActionDescriptor> binding in keyBindings)
            {
                InputAction action = actionMap.FindAction(binding.Key.ToString(), throwIfNotFound: false);
                if (action != null && action.bindings.Count > 0)
                {
                    binding.Value.BindingPath = action.bindings[0].effectivePath;
                }
            }
        }

        /// <summary>
        /// Removes only those loaded overrides whose path collides with the binding of another
        /// registered action, e.g., with the default of a newly added action, and copies the
        /// resulting effective paths into the descriptors. All other overrides are kept.
        /// </summary>
        /// <remarks>Restoring a default may cause a new collision; hence, we repeat until no
        /// conflicting override is left. Each round removes at least one override, so this terminates.
        /// Collisions among asset defaults themselves are left for the caller to detect.</remarks>
        /// <param name="actionMap">Map containing the actions with their loaded overrides.</param>
        private static void RemoveConflictingOverrides(InputActionMap actionMap)
        {
            while (true)
            {
                CopyEffectivePathsToDescriptors(actionMap);
                List<InputAction> conflicting = keyBindings
                    .GroupBy(binding => binding.Value.BindingPath?.ToLowerInvariant())
                    .Where(group => !string.IsNullOrEmpty(group.Key) && group.Count() > 1)
                    .SelectMany(group => group)
                    .Select(binding => actionMap.FindAction(binding.Key.ToString(), throwIfNotFound: false))
                    .Where(action => action != null && action.bindings.Count > 0
                                     && !string.IsNullOrEmpty(action.bindings[0].overridePath))
                    .ToList();
                if (conflicting.Count == 0)
                {
                    return;
                }
                foreach (InputAction action in conflicting)
                {
                    Debug.LogWarning($"Saved binding {action.bindings[0].overridePath} of {action.name} conflicts "
                                     + $"with another action. {action.name} is reset to its default {action.bindings[0].path}.\n");
                    action.RemoveBindingOverride(0);
                }
            }
        }

        /// <summary>Checks whether registered descriptors contain duplicate paths.</summary>
        /// <returns>True if at least two registered actions use the same path.</returns>
        private static bool HasDuplicateRegisteredPaths()
        {
            return KeyMap.ContainsDuplicates(keyBindings.Select(binding => binding.Value.BindingPath?.ToLowerInvariant())
                .Where(path => !string.IsNullOrEmpty(path)));
        }

        /// <summary>Attempts to import legacy key preferences, preserving asset defaults on failure.</summary>
        private static void TryImportLegacyBindings()
        {
            try
            {
                // Import existing user settings. The old file remains readable and is not rewritten.
                // Note: If keyBindingsPath does not exist, nothing happens and the asset defaults remain in effect.
                keyBindings.Load(keyBindingsPath);
            }
            catch (Exception exception)
            {
                Debug.LogError($"Could not import legacy key bindings. SEE will use the asset defaults: {exception.Message}\n");
            }
        }
    }
}
