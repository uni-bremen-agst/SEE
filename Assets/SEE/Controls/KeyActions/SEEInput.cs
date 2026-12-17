using InputKey = UnityEngine.InputSystem.Key;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using SEE.Controls.Players;
using SEE.Controls.ReversibleActions;
using SEE.Tools.OpenTelemetry;
using SEE.UserSettings;
using SEE.Utils;
using SEE.XR;

/// <summary>
/// Keyboard actions and logical input queries for SEE.
/// </summary>
namespace SEE.Controls.KeyActions
{
    /// <summary>
    /// Provides a logical abstraction of raw Unity inputs by the user.
    /// </summary>
    public static class SEEInput
    {
        /// <summary>
        /// Current mouse cursor position from the Input System, or zero when no mouse is connected.
        /// </summary>
        public static Vector3 MousePosition => Mouse.current != null
            ? Mouse.current.position.ReadValue()
            : Vector3.zero;

        /// <summary>
        /// Current vertical mouse wheel delta from the Input System.
        /// </summary>
        public static float MouseScrollDelta => KeyBindings.MouseScrollDeltaY;

        /// <summary>Blocks gameplay while a local menu owns the keyboard and pointer.</summary>
        /// <remarks>Input remains blocked for the rest of the frame in which the menu releases it.</remarks>
        internal static bool GameplayInputBlocked
        {
            get => gameplayInputBlocked || gameplayUnblockedFrame == Time.frameCount;
            set
            {
                if (gameplayInputBlocked && !value)
                {
                    gameplayUnblockedFrame = Time.frameCount;
                }
                gameplayInputBlocked = value;
            }
        }

        /// <summary>Whether a menu currently owns gameplay input.</summary>
        private static bool gameplayInputBlocked;

        /// <summary>The frame when gameplay input was released, or -1 before its first release.</summary>
        private static int gameplayUnblockedFrame = -1;

        /// <summary>
        /// If true, all logical inputs that require keyboard interactions are enabled.
        /// If false, we will not listen to keyboard inputs for any of the logical
        /// input queries. This flag is provided to disable the keyboard shortcuts
        /// when there are dialogs asking the user for keyboard inputs. If the shortcuts
        /// were enabled, they would interfere with the user's input for the dialog.
        /// For instance, pressing W would enter the text "W" and move the player
        /// forward.
        /// </summary>
        public static bool KeyboardShortcutsEnabled { get; set; } = true;

#if UNITY_EDITOR
        /// <summary>
        /// Sometimes if the game is not stopped correctly, the keyboard shortcuts
        /// might still be disabled. This method ensures that the keyboard shortcuts
        /// are always enabled when the game is started. This is needed only in the
        /// editor, because the executable will start always with a fresh state.
        /// </summary>
        [InitializeOnEnterPlayMode]
        private static void ResetKeyboardShortcutsEnabled()
        {
            KeyboardShortcutsEnabled = true;
            GameplayInputBlocked = false;
            gameplayUnblockedFrame = -1;
        }
#endif

        //-----------------------------------------------------

        #region General key bindings

        //-----------------------------------------------------

        /// <summary>
        /// Prints help on the key bindings.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Help()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Help);

            if (result)
            {
                // Track the Help action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("Help");
            }

            return result;
        }

        /// <summary>
        /// Toggles voice control (i.e., for voice commands) on/off.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleVoiceControl()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleVoiceControl);

            if (result)
            {
                // Track the ToggleVoiceControl action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("ToggleVoiceControl");
            }

            return result;
        }

        /// <summary>
        /// Turns on/off the player-action menu.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleMenu()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleMenu);

            if (result)
            {
                // Track the ToggleMenu action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("ToggleMenu");
            }

            return result;
        }

        /// <summary>
        /// Turns on/off the settings menu.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleSettings()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleSettings);

            if (result)
            {
                // Track the ToggleSettings action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("ToggleSettings");
            }

            return result;
        }

        /// <summary>
        /// Turns on/off the browser.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleBrowser()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleBrowser);

            if (result)
            {
                // Track the ToggleBrowser action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("ToggleBrowser");
            }

            return result;
        }

        /// <summary>
        /// Turns on/off the mirror.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        /// <remarks>Fires only in the frame, the key is pressed the first time. After
        /// that it returns false, even if the user is still holding the key. Once the
        /// key is release, the cycle can begin anew.</remarks>
        public static bool ToggleMirror()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleMirror);

            if (result)
            {
                // Track the ToggleMirror action when the key is pressed
                TracingHelperService.Instance?.TrackKeyPress("ToggleMirror");
            }

            return result;
        }

        /// <summary>
        /// True if KeyboardShortcutsEnabled and the key for the given <paramref name="digit"/>
        /// was pressed. Used as shortcuts for the menu entries.
        ///
        /// Precondition: 0 &lt;= <paramref name="digit"/> &lt;= 9.
        /// </summary>
        /// <param name="digit">The checked digit.</param>
        /// <returns>True if KeyboardShortcutsEnabled and the key for the given <paramref name="digit"/>
        /// was pressed.</returns>
        public static bool DigitKeyPressed(int digit)
        {
            int keyDigit = (digit + 1) % 10;
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPlayerMenuDigitDown(keyDigit);

            if (result)
            {
                // Track the digit key press action
                TracingHelperService.Instance?.TrackKeyPress($"DigitKeyPressed_{digit}");
            }

            return result;
        }

        /// <summary>
        /// Undoes the last action.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Undo()
        {
            if (UserSetting.IsVR && XRSEEActions.UndoToggle)
            {
                bool undo = XRSEEActions.UndoToggle;
                XRSEEActions.UndoToggle = false;

                // Track the Undo action
                TracingHelperService.Instance?.TrackKeyPress("Undo");

                return undo;
            }

#if UNITY_EDITOR == false
    // Ctrl keys are not available when running the game in the editor
    if (KeyBindings.IsKeyPressed(InputKey.LeftCtrl) || KeyBindings.IsKeyPressed(InputKey.RightCtrl))
    {
#endif
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Undo);

            if (result)
            {
                // Track the Undo action
                TracingHelperService.Instance?.TrackKeyPress("Undo");
            }

            return result;
#if UNITY_EDITOR == false
    }
    else
    {
        return false;
    }
#endif
        }

        /// <summary>
        /// Re-does the last action.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Redo()
        {
            if (UserSetting.IsVR && XRSEEActions.RedoToggle)
            {
                bool redo = XRSEEActions.RedoToggle;
                XRSEEActions.RedoToggle = false;

                // Track the Redo action
                TracingHelperService.Instance?.TrackKeyPress("Redo");

                return redo;
            }

#if UNITY_EDITOR == false
    // Ctrl keys are not available when running the game in the editor
    if (KeyBindings.IsKeyPressed(InputKey.LeftCtrl) || KeyBindings.IsKeyPressed(InputKey.RightCtrl))
    {
#endif
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Redo);

            if (result)
            {
                // Track the Redo action
                TracingHelperService.Instance?.TrackKeyPress("Redo");
            }

            return result;
#if UNITY_EDITOR == false
    }
    else
    {
        return false;
    }
#endif
        }

        /// <summary>
        /// Returns true if the user wants to toggle the run-time configuration
        /// menu allowing him/her to define the settings for code cities.
        /// </summary>
        /// <returns>True if the user wants to toggle the run-time configuration menu.</returns>
        internal static bool ToggleConfigMenu()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ConfigMenu);

            if (result)
            {
                // Track the action of toggling the configuration menu
                TracingHelperService.Instance?.TrackKeyPress("ConfigMenu");
            }

            return result;
        }

        /// <summary>
        /// The user wants to toggle the visibility of all edges in a hovered code city.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        internal static bool ToggleEdges()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleEdges);

            if (result)
            {
                // Track the action of toggling edges visibility
                TracingHelperService.Instance?.TrackKeyPress("ToggleEdges");
            }

            return result;
        }

        /// <summary>
        /// The user wants to toggle the visibility of the tree view window.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        internal static bool ToggleTreeView()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.TreeView);

            if (result)
            {
                // Track the action of toggling tree view visibility
                TracingHelperService.Instance?.TrackKeyPress("ToggleTreeView");
            }

            return result;
        }

        /// <summary>
        /// The user wants to open the Ask SEE box: the key of <see cref="KeyAction.AskSee"/> was
        /// pressed without Ctrl, Alt or Shift.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        internal static bool OpenAskSee()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.AskSee) && !ModifierKeyHeld();

            if (result)
            {
                TracingHelperService.Instance?.TrackKeyPress(nameof(OpenAskSee));
            }

            return result;
        }

        /// <summary>
        /// The user pressed a debug key of the AI agent's city effects: the key of
        /// <see cref="KeyAction.AskSee"/> together with Ctrl, Alt or Shift. Which modifier is
        /// held decides the debug action (see <c>AgentCityEffects</c>).
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        internal static bool AgentEffectsDebugKey()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.AskSee) && ModifierKeyHeld();
        }

        /// <summary>
        /// Whether Ctrl, Alt or Shift is held.
        /// </summary>
        /// <returns>True if at least one of these modifier keys is held.</returns>
        private static bool ModifierKeyHeld()
        {
            GetModifierKeyState(out bool ctrl, out bool alt, out bool shift);
            return ctrl || alt || shift;
        }

        /// <summary>Reads modifier state from the active Input System keyboard.</summary>
        /// <param name="ctrl">Whether either Ctrl key is held.</param>
        /// <param name="alt">Whether either Alt key is held.</param>
        /// <param name="shift">Whether either Shift key is held.</param>
        internal static void GetModifierKeyState(out bool ctrl, out bool alt, out bool shift)
        {
            Keyboard keyboard = Keyboard.current;
            ctrl = keyboard != null && keyboard.ctrlKey.isPressed;
            alt = keyboard != null && keyboard.altKey.isPressed;
            shift = keyboard != null && keyboard.shiftKey.isPressed;
        }

        /// <summary>
        /// Checks if the user wants to open the snapshot window.
        /// </summary>
        /// <returns>True if the right buttons are pressed to request this action.</returns>
        internal static bool OpenSnapshotsView()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.OpenSnapshotWindow);
            if (result)
            {
                TracingHelperService.Instance?.TrackKeyPress(nameof(OpenSnapshotsView));
            }
            return result;
        }

        #endregion

        //-----------------------------------------------------

        #region Camera path recording and playing

        //-----------------------------------------------------

        /// <summary>
        /// Saves the current position when recording paths.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool SavePathPosition()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.SavePathPosition);

            if (result)
            {
                // Track the action of saving the path position
                TracingHelperService.Instance?.TrackKeyPress("SavePathPosition");
            }

            return result;
        }

        /// <summary>
        /// Toggles automatic path playing.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool TogglePathPlaying()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.TogglePathPlaying);

            if (result)
            {
                // Track the action of toggling path playing
                TracingHelperService.Instance?.TrackKeyPress("TogglePathPlaying");
            }

            return result;
        }

        #endregion

        //-----------------------------------------------------

        #region Metric charts

        //-----------------------------------------------------

        /// <summary>
        /// Turns the metric charts on/off.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleMetricCharts()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleCharts);

            if (result)
            {
                // Track the action of toggling metric charts
                TracingHelperService.Instance?.TrackKeyPress("ToggleMetricCharts");
            }

            return result;
        }

        /// <summary>
        /// Toggles hovering/selection for markers in metric charts.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleMetricHoveringSelection()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleMetricHoveringSelection);

            if (result)
            {
                // Track the action of toggling metric hovering/selection
                TracingHelperService.Instance?.TrackKeyPress("ToggleMetricHoveringSelection");
            }

            return result;
        }

        #endregion

        //-----------------------------------------------------

        #region Context menu

        //-----------------------------------------------------

        /// <summary>
        /// True if the user starts the mouse interaction to open the context menu.
        /// </summary>
        /// <returns>True if the user starts the mouse interaction to open the context menu.</returns>
        internal static bool OpenContextMenuStart()
        {
            return KeyBindings.IsMouseButtonDown(rightMouseButton) && !Raycasting.IsMouseOverGUI();
        }

        /// <summary>
        /// True if the user ends the mouse interaction to open the context menu.
        /// </summary>
        /// <returns>True if the user ends the mouse interaction to open the context menu.</returns>
        internal static bool OpenContextMenuEnd()
        {
            return KeyBindings.IsMouseButtonUp(rightMouseButton) && !Raycasting.IsMouseOverGUI();
        }

        #endregion

        //-----------------------------------------------------

        #region Navigation in a code city

        //-----------------------------------------------------

        /// <summary>
        /// Forgets all currently selected objects.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Unselect()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Unselect);

            if (result)
            {
                // Track the Unselect action
                TracingHelperService.Instance?.TrackKeyPress("Unselect");
            }

            return result;
        }

        /// <summary>
        /// Toggles between the locked and free camera mode.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleCameraLock()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleCameraLock);

            if (result)
            {
                // Track the ToggleCameraLock action
                TracingHelperService.Instance?.TrackKeyPress("ToggleCameraLock");
            }

            return result;
        }

        /// <summary>
        /// Cancels an action.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Cancel()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Cancel);

            if (result)
            {
                // Track the Cancel action
                TracingHelperService.Instance?.TrackKeyPress("Cancel");
            }

            return result;
        }

        /// <summary>
        /// To reset a NavigationAction: resets position/rotation to the original position/rotation.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Reset()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Reset);

            if (result)
            {
                // Track the Reset action
                TracingHelperService.Instance?.TrackKeyPress("Reset");
            }

            return result;
        }

        /// <summary>
        /// Zooms into a city.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ZoomInto()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ZoomInto);

            if (result)
            {
                // Track the ZoomInto action
                TracingHelperService.Instance?.TrackKeyPress("ZoomInto");
            }

            return result;
        }

        /// <summary>
        /// While moving the city, snaps to one of eight predefined directions.
        /// While rotating the city, rotates in 45 degree steps.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Snap()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.Snap);

            if (result)
            {
                // Track the Snap action
                TracingHelperService.Instance?.TrackKeyPress("Snap");
            }

            return result;
        }

        /// <summary>
        /// The user wants to drag the hovered element of the city on its plane.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        internal static bool DragHovered()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.DragHovered);

            if (result)
            {
                // Track the DragHovered action
                TracingHelperService.Instance?.TrackKeyPress("DragHovered");
            }

            return result;
        }

        /// <summary>
        /// The user wants to drag the city in its entirety or parts of it.
        /// </summary>
        /// <returns>True if the user requests this action.</returns>
        internal static bool Drag()
        {
            return KeyBindings.IsMouseButtonPressed(middleMouseButton);
        }

        #endregion

        //-----------------------------------------------------

        #region Player (camera) movements.

        //-----------------------------------------------------

        /// <summary>
        /// Boosts the speed of the player movement. While pressed, movement is faster.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool BoostCameraSpeed()
        {
            bool isPressed = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.BoostCameraSpeed);

            TracingHelperService.Instance?.UpdateBoostCameraTracking(isPressed);

            return isPressed;
        }

        /// <summary>
        /// Move camera (player) forward.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveForward()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveForward);
        }

        /// <summary>
        /// Move camera (player) backward.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveBackward()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveBackward);
        }

        /// <summary>
        /// Move camera (player) to the right.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveRight()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveRight);
        }

        /// <summary>
        /// Move camera (player) to the left.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveLeft()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveLeft);
        }

        /// <summary>
        /// Move camera (player) up.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveUp()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveUp);
        }

        /// <summary>
        /// Move camera (player) down.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool MoveDown()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveDown);
        }

        /// <summary>
        /// Index of the left mouse button.
        /// </summary>
        private const int leftMouseButton = 0;

        /// <summary>
        /// Index of the right mouse button.
        /// </summary>
        private const int rightMouseButton = 1;

        /// <summary>
        /// Index of the middle mouse button.
        /// </summary>
        private const int middleMouseButton = 2;

        /// <summary>
        /// Rotates the camera.
        /// </summary>
        /// <returns>True if the user requests this action.</returns>
        public static bool RotateCamera()
        {
            return KeyBindings.IsMouseButtonPressed(rightMouseButton)
                   || KeyBindings.IsKeyPressed(InputKey.LeftCtrl) && KeyBindings.IsMouseButtonPressed(leftMouseButton);
        }

        /// <summary>
        /// True if the user wishes to point.
        /// </summary>
        /// <returns>True if the user wishes to point.</returns>
        public static bool TogglePointing()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Pointing);

            if (result)
            {
                // Track the Pointing action
                TracingHelperService.Instance?.TrackKeyPress("Pointing");
            }

            return result;
        }

        /// <summary>
        /// True if the hand animations with MediaPipe should be activated.
        /// </summary>
        /// <returns>True, if the user wishes to use hand animations with MediaPipe.</returns>
        public static bool ToggleHandAnimations()
        {
            return KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.HandAnimations);
        }

        #endregion

        //--------------------------

        #region Evolution

        //--------------------------

        /// <summary>
        /// Sets a new marker.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool SetMarker()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.SetMarker);

            if (result)
            {
                // Track the SetMarker action
                TracingHelperService.Instance?.TrackKeyPress("SetMarker");
            }

            return result;
        }

        /// <summary>
        /// Deletes a marker.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool DeleteMarker()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.DeleteMarker);

            if (result)
            {
                // Track the DeleteMarker action
                TracingHelperService.Instance?.TrackKeyPress("DeleteMarker");
            }

            return result;
        }

        /// <summary>
        /// Toggles between the two canvases for the animation and selection of a revision.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleEvolutionCanvases()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleEvolutionCanvases);

            if (result)
            {
                // Track the ToggleEvolutionCanvases action
                TracingHelperService.Instance?.TrackKeyPress("ToggleEvolutionCanvases");
            }

            return result;
        }

        #endregion

        //----------------------------------------------------

        #region Animation (shared by Debugging and Evolution)

        //----------------------------------------------------

        /// <summary>
        /// The previous revision is to be shown.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Previous()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Previous);

            if (result)
            {
                // Track the Previous action
                TracingHelperService.Instance?.TrackKeyPress("Previous");
            }

            return result;
        }

        /// <summary>
        /// The next revision is to be shown.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool Next()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.Next);

            if (result)
            {
                // Track the Next action
                TracingHelperService.Instance?.TrackKeyPress("Next");
            }

            return result;
        }

        /// <summary>
        /// Toggles auto play of the animation.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleAutoPlay()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleAutoPlay);

            if (result)
            {
                // Track the ToggleAutoPlay action
                TracingHelperService.Instance?.TrackKeyPress("ToggleAutoPlay");
            }

            return result;
        }

        /// <summary>
        /// Toggles execution order (forward/backward).
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleExecutionOrder()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleExecutionOrder);

            if (result)
            {
                // Track the ToggleExecutionOrder action
                TracingHelperService.Instance?.TrackKeyPress("ToggleExecutionOrder");
            }

            return result;
        }

        /// <summary>
        /// Execution is back to very first statement.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool FirstStatement()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.FirstStatement);

            if (result)
            {
                // Track the FirstStatement action
                TracingHelperService.Instance?.TrackKeyPress("FirstStatement");
            }

            return result;
        }

        /// <summary>
        /// Double animation speed.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool IncreaseAnimationSpeed()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.IncreaseAnimationSpeed);

            if (result)
            {
                // Track the IncreaseAnimationSpeed action
                TracingHelperService.Instance?.TrackKeyPress("IncreaseAnimationSpeed");
            }

            return result;
        }

        /// <summary>
        /// Halve animation speed.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool DecreaseAnimationSpeed()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.DecreaseAnimationSpeed);

            if (result)
            {
                // Track the DecreaseAnimationSpeed action
                TracingHelperService.Instance?.TrackKeyPress("DecreaseAnimationSpeed");
            }

            return result;
        }

        #endregion

        //--------------------------

        #region Debugging

        //--------------------------

        /// <summary>
        /// Continues execution until next breakpoint is reached.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ExecuteToBreakpoint()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ExecuteToBreakpoint);

            if (result)
            {
                // Track the ExecuteToBreakpoint action
                TracingHelperService.Instance?.TrackKeyPress("ExecuteToBreakpoint");
            }

            return result;
        }

        #endregion

        //--------------------

        #region Source-code viewer

        //--------------------

        /// <summary>
        /// Toggles the menu of the open windows.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ShowWindowMenu()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ShowWindowMenu);

            if (result)
            {
                // Track the ShowWindowMenu action
                TracingHelperService.Instance?.TrackKeyPress("ShowWindowMenu");
            }

            return result;
        }

        #endregion

        //-------------------

        #region Selection

        //-------------------

        /// <summary>
        /// If true, selection is enabled. Selection can be disabled by action directly
        /// determining whether anything is selected; for instance, the <see cref="DeleteAction"/>
        /// listens to a selection interaction to determine the graph element to be deleted.
        /// This selection interaction should not interfere with the general <see cref="SelectAction"/>.
        /// </summary>
        public static bool SelectionEnabled = true;

        /// <summary>
        /// True if the user selects a game object (in a desktop environment, the user
        /// presses the left mouse but while the mouse cursor is not over a GUI element).
        /// Selection is enabled only if <see cref="SelectionEnabled"/>.
        /// </summary>
        /// <returns>True if the user selects a game object and <see cref="SelectionEnabled"/>.</returns>
        public static bool Select()
        {
            return SelectionEnabled && KeyBindings.IsMouseButtonDown(leftMouseButton) && !Raycasting.IsMouseOverGUI();
        }

        #endregion

        #region Movement of a node
        /// <summary>
        /// Returns true every single frame as long as the user wants to move a node.
        /// It fires continuously until the user does no longer want to move a node.
        /// </summary>
        /// <returns>True if the user wants to move a node.</returns>
        public static bool MoveObject()
        {
            return LeftMouseInteraction()
                && (KeyBindings.IsKeyPressed(InputKey.LeftShift) || KeyBindings.IsKeyPressed(InputKey.RightShift))
                && !Raycasting.IsMouseOverGUI();
        }

        /// <summary>
        /// True if the user wants to initiate the movement of a node.
        /// Returns true only on the very first frame the user initiates the movement.
        /// Unlike <see cref="MoveObject"/>, this method triggers only once and then
        /// immediately returns false in subsequent frames, even if the user continues to
        /// request a node movement (while <see cref="MoveObject"/> yields true).
        /// </summary>
        /// <returns>True if the user wants to initiate the movement a node.</returns>
        public static bool MoveObjectInitiated()
        {
            return LeftMouseDown()
                && (KeyBindings.IsKeyPressed(InputKey.LeftShift) || KeyBindings.IsKeyPressed(InputKey.RightShift))
                && !Raycasting.IsMouseOverGUI();
        }
        #endregion Movement of a node

        //----------------------------------------------------

        #region Mouse Interaction

        /// <summary>
        /// Returns true every single frame as long as the left mouse button remains
        /// pressed. It fires continuously until the user releases the button.
        /// </summary>
        /// <returns>True if the user uses the left mouse button.</returns>
        public static bool LeftMouseInteraction()
        {
            return KeyBindings.IsMouseButtonPressed(leftMouseButton);
        }

        /// <summary>
        /// Returns true only on the very first frame the user presses the left mouse
        /// button. It triggers once and then immediately returns false in subsequent
        /// frames, even if the user keeps holding the button down.
        /// </summary>
        /// <remarks>
        /// This is only true in the exact frame the mouse button is pressed down.
        /// </remarks>
        /// <returns>True if the user uses left mouse down.</returns>
        public static bool LeftMouseDown()
        {
            return KeyBindings.IsMouseButtonDown(leftMouseButton);
        }

        /// <summary>
        /// Registers the users right mouse button input.
        /// </summary>
        /// <returns>True if the user uses the left mouse button.</returns>
        public static bool RightMouseInteraction()
        {
            return KeyBindings.IsMouseButtonPressed(rightMouseButton);
        }

        /// <summary>
        /// Registers the uses mouse button up input (release the selected button).
        /// </summary>
        /// <param name="state">The mouse button which should be observed.</param>
        /// <returns>True if the user releases the selected mouse button.</returns>
        public static bool MouseUp(MouseButton state)
        {
            return KeyBindings.IsMouseButtonUp((int)state);
        }

        /// <summary>
        /// Registers the uses mouse button input (button holded).
        /// </summary>
        /// <param name="state">The mouse button which should be observed.</param>
        /// <returns>True if the user holds the selected mouse button.</returns>
        public static bool MouseHold(MouseButton state)
        {
            return KeyBindings.IsMouseButtonPressed((int)state);
        }

        /// <summary>
        /// Registers the uses mouse down button input (button down).
        /// </summary>
        /// <param name="state">The mouse down button which should be observed.</param>
        /// <returns>True if the user press the selected mouse button.</returns>
        public static bool MouseDown(MouseButton state)
        {
            return KeyBindings.IsMouseButtonDown((int)state);
        }

        /// <summary>
        /// Registers the use of the mouse wheel for scrolling down.
        /// </summary>
        /// <returns>True if the user scrolls down.</returns>
        public static bool ScrollDown()
        {
            return KeyBindings.MouseScrollDeltaY <= -0.1f;
        }

        /// <summary>
        /// Registers the use of the mouse wheel for scrolling up.
        /// </summary>
        /// <returns>True if the user scrolls up.</returns>
        public static bool ScrollUp()
        {
            return KeyBindings.MouseScrollDeltaY >= 0.1f;
        }

        #endregion

        //----------------------------------------------------

        #region Chat

        //----------------------------------------------------

        /// <summary>
        /// Opens the text chat.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool OpenTextChat()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleTextChat);

            if (result)
            {
                // Track the OpenTextChat action
                TracingHelperService.Instance?.TrackKeyPress("OpenTextChat");
            }

            return result;
        }

        /// <summary>
        /// Toggles the voice chat.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleVoiceChat()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleVoiceChat);

            if (result)
            {
                // Track the ToggleVoiceChat action
                TracingHelperService.Instance?.TrackKeyPress("ToggleVoiceChat");
            }

            return result;
        }

        /// <summary>
        /// Toggles the transcription of the local player's voice chat.
        /// </summary>
        /// <returns>True if the user requests this action and <see cref="KeyboardShortcutsEnabled"/>.</returns>
        public static bool ToggleTranscription()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleTranscription);

            if (result)
            {
                // Track the ToggleTranscription action
                TracingHelperService.Instance?.TrackKeyPress("ToggleTranscription");
            }

            return result;
        }

        #endregion

        //----------------------------------------------------

        #region Notifications

        //----------------------------------------------------

        /// <summary>
        /// True if the user wants to close all notifications.
        /// </summary>
        /// <returns>True if the user wants to close all notifications.</returns>
        public static bool CloseAllNotifications()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.CloseNotifications);

            if (result)
            {
                // Track the CloseAllNotifications action
                TracingHelperService.Instance?.TrackKeyPress("CloseAllNotifications");
            }

            return result;
        }

        #endregion

        #region FaceCam

        /// <summary>
        /// True if the user wants to turn the FaceCam on or off (toggling).
        /// </summary>
        /// <returns>True if the user wants to turn the FaceCam on or off.</returns>
        internal static bool ToggleFaceCam()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleFaceCam);

            if (result)
            {
                // Track the ToggleFaceCam action
                TracingHelperService.Instance?.TrackKeyPress("ToggleFaceCam");
            }

            return result;
        }

        /// <summary>
        /// True if the user wants to switch the position of the FaceCam on the player's face (toggling).
        /// </summary>
        /// <returns>True if the user wants to switch the position of the FaceCam.</returns>
        internal static bool ToggleFaceCamPosition()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleFaceCamPosition);

            if (result)
            {
                // Track the ToggleFaceCamPosition action
                TracingHelperService.Instance?.TrackKeyPress("ToggleFaceCamPosition");
            }

            return result;
        }

        #endregion

        //----------------------------------------------------

        #region Drawable

        /// <summary>
        /// Undoes a part of the current running action.
        /// Needed for removing a point while drawing a straight line.
        /// </summary>
        /// <returns>True if the user wants to undo a part of the running action.</returns>
        internal static bool PartUndo()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.PartUndo);

            if (result)
            {
                // Track the PartUndo action
                TracingHelperService.Instance?.TrackKeyPress("PartUndo");
            }

            return result;
        }

        /// <summary>
        /// Moves an object up.
        /// </summary>
        /// <returns>True if the user wants to move an object up.</returns>
        internal static bool MoveObjectUp()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectUp);

            if (result)
            {
                // Track the MoveObjectUp action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectUp");
            }

            return result;
        }

        /// <summary>
        /// Moves an object down.
        /// </summary>
        /// <returns>True if the user wants to move an object down.</returns>
        internal static bool MoveObjectDown()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectDown);

            if (result)
            {
                // Track the MoveObjectDown action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectDown");
            }

            return result;
        }

        /// <summary>
        /// Moves an object left.
        /// </summary>
        /// <returns>True if the user wants to move an object left.</returns>
        internal static bool MoveObjectLeft()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectLeft);

            if (result)
            {
                // Track the MoveObjectLeft action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectLeft");
            }

            return result;
        }

        /// <summary>
        /// Moves an object right.
        /// </summary>
        /// <returns>True if the user wants to move an object right.</returns>
        internal static bool MoveObjectRight()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectRight);

            if (result)
            {
                // Track the MoveObjectRight action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectRight");
            }

            return result;
        }

        /// <summary>
        /// Moves an object forward.
        /// </summary>
        /// <returns>True if the user wants to move an object forward.</returns>
        internal static bool MoveObjectForward()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectForward);

            if (result)
            {
                // Track the MoveObjectForward action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectForward");
            }

            return result;
        }

        /// <summary>
        /// Moves an object backward.
        /// </summary>
        /// <returns>True if the user wants to move an object backward.</returns>
        internal static bool MoveObjectBackward()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsPressed(KeyAction.MoveObjectBackward);

            if (result)
            {
                // Track the MoveObjectBackward action
                TracingHelperService.Instance?.TrackKeyPress("MoveObjectBackward");
            }

            return result;
        }

        /// <summary>
        /// Toggles the drawable manager menu.
        /// </summary>
        /// <returns>True if the user wants to toggle the drawable manager menu.</returns>
        internal static bool ToggleDrawableManagerView()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.DrawableManagerView);

            if (result)
            {
                // Track the ToggleDrawableManagerView action
                TracingHelperService.Instance?.TrackKeyPress("ToggleDrawableManagerView");
            }

            return result;
        }

        /// <summary>
        /// True if the user wants to toggle the EchoFace facial animation on/off.
        /// </summary>
        /// <returns>True if the user requests this action.</returns>
        internal static bool ToggleEchoFace()
        {
            bool result = KeyboardShortcutsEnabled && KeyBindings.IsDown(KeyAction.ToggleEchoFace);

            if (result)
            {
                // Track the ToggleEchoFace action
                TracingHelperService.Instance?.TrackKeyPress("ToggleEchoFace");
            }

            return result;
        }

        #endregion
    }
}
