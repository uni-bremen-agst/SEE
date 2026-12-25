using Cysharp.Threading.Tasks;
using SEE.Controls;
using SEE.Controls.CodeCityActions;
using SEE.Controls.Interactables;
using SEE.Controls.KeyActions;
using SEE.Controls.Players;
using SEE.Controls.ReversibleActions;
using SEE.Extensions;
using SEE.Gizmos;
using SEE.ReversibleActionHistory;
using SEE.UI;
using SEE.UI.Notification;
using SEE.UI.PopupMenus;
using SEE.UI.StateIndicator;
using SEE.UI.Window.BranchWindow;
using SEE.UserSettings;
using SEE.Utils;
using SEE.VCS;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// The focus view of a <see cref="BranchCity"/>: the room disappears, and the camera
    /// circles around the city, showing the files of the chosen branch. Attached to the
    /// game object of the city.
    /// </summary>
    /// <remarks>
    /// The city shown is the one of the room, so that hovering, selecting and the context
    /// menu work as usual. The main camera itself is moved, because SEE looks through it
    /// for everything the mouse points at; the player stays where they are. Local to the player.
    ///
    /// <b>Way back.</b> Every change to the scene is registered with how to undo it before
    /// it is made; see <see cref="undo"/>. Everything is undone when the view is left, when
    /// this component is disabled or destroyed with its city, when Play mode ends, and when an exception
    /// is thrown while entering or in the view. One step that fails does not keep the
    /// others from being done.
    ///
    /// <b>Order.</b> After <see cref="BranchWindow"/>, which decides about keyboard shortcuts
    /// and resumes the movement of the player, but before the components of SEE reacting to the mouse.
    /// </remarks>
    [DefaultExecutionOrder(-90)]
    internal sealed class BranchFocus : MonoBehaviour
    {
        /// <summary>
        /// The duration of the movement of the camera into the view and back, in seconds.
        /// </summary>
        private const float moveDuration = 1;

        /// <summary>
        /// The time spent in every frame on looking for new objects of the room to be hidden,
        /// in milliseconds.
        /// </summary>
        private const double searchBudget = 0.3;

        /// <summary>
        /// The time after which the room is searched again once this has been done, in seconds.
        /// </summary>
        private const float searchPause = 0.2f;

        /// <summary>
        /// The vertical field of view in degrees; narrower than in the room, in which
        /// buildings at the edge of the screen seem to lean.
        /// </summary>
        private const float focusFieldOfView = 38;

        /// <summary>
        /// The distance within which objects can be clicked, in world units; farther than the
        /// camera can get away from the city.
        /// </summary>
        private const float reach = 100;

        /// <summary>
        /// The angle by which the camera looks down at first, in degrees.
        /// </summary>
        private const float initialPitch = 40;

        /// <summary>
        /// How far the mouse must be moved with a button held to rotate the camera, in pixels.
        /// </summary>
        private const float dragThreshold = 5;

        /// <summary>
        /// The color of the background. Brighter than the night blue #101B36 it is to look like,
        /// because the effects of the camera, such as its vignette, darken the image.
        /// </summary>
        private static readonly Color nightBlue = new(0.045f, 0.115f, 0.265f);

        /// <summary>
        /// The color of the names of conflicting files, similar to that of their markers.
        /// </summary>
        private static readonly Color conflictColor = new(1, 0.55f, 1);

        /// <summary>
        /// The width of the lines to the authors relative to the distance of the camera; about two pixels.
        /// </summary>
        private const float relativeLineWidth = 0.0013f;

        /// <summary>
        /// The path of the prefab for the reminder of how to leave.
        /// </summary>
        private const string reminderPrefab = "Prefabs/UI/ModePanel";

        /// <summary>
        /// The focus view that is currently shown; null if there is none.
        /// </summary>
        private static BranchFocus active;

        /// <summary>
        /// How to undo the changes made to the scene, the latest on top, each with a
        /// name for the console.
        /// </summary>
        private readonly Stack<(string Name, Action Undo)> undo = new();

        /// <summary>
        /// The phase the view is in.
        /// </summary>
        private readonly FocusState state = new(moveDuration);

        /// <summary>
        /// The city.
        /// </summary>
        private BranchCity city;

        /// <summary>
        /// The main camera.
        /// </summary>
        private Camera viewCamera;

        /// <summary>
        /// Where <see cref="viewCamera"/> is in the room, relative to its parent.
        /// </summary>
        private Pose home;

        /// <summary>
        /// The field of view of <see cref="viewCamera"/> in the room.
        /// </summary>
        private float homeFieldOfView;

        /// <summary>
        /// By how much the image is shifted currently, see <see cref="OrbitCamera.ScreenPosition"/>.
        /// </summary>
        private Vector2 shift;

        /// <summary>
        /// Where the camera was when the view was left.
        /// </summary>
        private Pose leaveStart;

        /// <summary>
        /// The field of view when the view was left.
        /// </summary>
        private float leaveFieldOfView;

        /// <summary>
        /// The <see cref="shift"/> when the view was left.
        /// </summary>
        private Vector2 leaveShift;

        /// <summary>
        /// How the camera moves around the city.
        /// </summary>
        private OrbitCamera orbit;

        /// <summary>
        /// Hides the room.
        /// </summary>
        private SceneIsolation isolation;

        /// <summary>
        /// The cursor of the city, which is not beneath it; may be null.
        /// </summary>
        private Transform cursor;

        /// <summary>
        /// The branch whose files the camera was directed at last; null if it was the whole city.
        /// </summary>
        private string framedBranch;

        /// <summary>
        /// Whether the view is to be entered as soon as possible.
        /// </summary>
        private bool enterRequested;

        /// <summary>
        /// The <see cref="GlobalActionHistory.ActionTransitionVersion"/> on entering.
        /// </summary>
        private ulong actionVersion;

        /// <summary>
        /// The mouse button that was pressed over the city; null if there is none.
        /// </summary>
        private MouseButton? heldButton;

        /// <summary>
        /// Whether the button is the left one and selects something if it turns out to be a click.
        /// </summary>
        private bool selectOnClick;

        /// <summary>
        /// Whether <see cref="SEEInput.SelectionEnabled"/> is off for this frame.
        /// </summary>
        private bool selectionHeldBack;

        /// <summary>
        /// Whether the mouse was dragged until this frame.
        /// </summary>
        private bool dragEnded;

        /// <summary>
        /// When the next search of the room starts.
        /// </summary>
        private float nextSearch;

        /// <summary>
        /// Colors the city and moves the spheres of the authors.
        /// </summary>
        private readonly FocusStyle style = new();

        /// <summary>
        /// Shows the names of files and authors; null if there is no canvas.
        /// </summary>
        private FocusLabels labels;

        /// <summary>
        /// The files of the branch for which <see cref="style"/> was applied last. The city has
        /// another list whenever it shows its branch anew.
        /// </summary>
        private IReadOnlyList<GameObject> styledFiles;

        /// <summary>
        /// What the camera was directed at last, how, and in which part of the screen.
        /// </summary>
        private (List<Bounds> Boxes, FocusFraming.Shot Shot, FocusFraming.Area Area) framing;

        /// <summary>
        /// The point the camera was directed at last.
        /// </summary>
        private Vector3 framedCenter;

        /// <summary>
        /// The reminder of how to leave; may be null.
        /// </summary>
        private RectTransform reminderPlace;

        /// <summary>
        /// The parts of the screen covered by the window and the reminder; a field only to be reused.
        /// </summary>
        private readonly List<Rect> covered = new();

        /// <summary>
        /// Measures how long the work of every frame takes: spheres, names and search.
        /// </summary>
        private Measure frames;

        /// <summary>
        /// Measures how long the searches for new objects take.
        /// </summary>
        private Measure searches;

        /// <summary>
        /// The durations of something done repeatedly.
        /// </summary>
        private struct Measure
        {
            /// <summary>
            /// How often it was done.
            /// </summary>
            private int count;

            /// <summary>
            /// The sum of the durations in milliseconds.
            /// </summary>
            private double sum;

            /// <summary>
            /// The longest duration in milliseconds.
            /// </summary>
            private double longest;

            /// <summary>
            /// Adds a duration.
            /// </summary>
            /// <param name="stopwatch">What has measured it.</param>
            internal void Add(Stopwatch stopwatch)
            {
                double duration = stopwatch.Elapsed.TotalMilliseconds;
                count++;
                sum += duration;
                longest = Math.Max(longest, duration);
            }

            /// <summary>
            /// The durations for the console.
            /// </summary>
            /// <returns>The text.</returns>
            public override readonly string ToString()
            {
                return FormattableString.Invariant($"{count} times, {sum / Math.Max(count, 1):F2} ms on average, {longest:F2} ms at most");
            }
        }

        /// <summary>
        /// The current phase.
        /// </summary>
        internal FocusPhase Phase => state.Phase;

        /// <summary>
        /// Whether the focus view of <paramref name="city"/> is shown, the movements into it
        /// and back included.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <returns>True if it is shown.</returns>
        internal static bool IsShown(BranchCity city)
        {
            return active != null && active.city == city;
        }

        /// <summary>
        /// Why the focus view of <paramref name="city"/> cannot be entered right now.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <returns>The reason; null if it can be entered.</returns>
        internal static string Obstacle(BranchCity city)
        {
            if (!UserSetting.IsDesktop)
            {
                return BranchPanelTexts.FocusNeedsDesktop;
            }
            if (active != null)
            {
                return BranchPanelTexts.FocusShown;
            }
            if (!city.gameObject.IsCodeCityDrawn())
            {
                return BranchPanelTexts.FocusNeedsCity;
            }
            if (city.SelectedBranch == SelectedBranchConflicts.NoBranch)
            {
                return BranchPanelTexts.FocusNeedsBranch;
            }
            if (city.IsTransitionRunning)
            {
                return BranchPanelTexts.FocusInTransition;
            }
            return IsActionInProgress() ? BranchPanelTexts.FocusDuringAction : null;
        }

        /// <summary>
        /// Whether the player is doing something in the room that would be interrupted.
        /// </summary>
        /// <returns>True if so.</returns>
        /// <remarks>
        /// Many actions, such as drawing, do not tell that they are half done. That is why
        /// only the default action, moving, is known not to be in progress, while it has had no effect.
        /// </remarks>
        private static bool IsActionInProgress()
        {
            if (SEEInput.Drag())
            {
                return true;
            }
            IReversibleAction action = GlobalActionHistory.CurrentAction();
            if (action == null)
            {
                return false;
            }
            return action.GetActionStateType() != ActionStateTypes.Move
                || action.CurrentProgress() != IReversibleAction.Progress.NoEffect
                || action is AbstractPlayerAction { WasExecutedViaContextMenu: true };
        }

        /// <summary>
        /// Enters the focus view of <paramref name="city"/> as soon as no mouse button is held.
        /// </summary>
        /// <param name="city">The city.</param>
        internal static void Enter(BranchCity city)
        {
            BranchFocus focus = city.gameObject.AddOrGetComponent<BranchFocus>();
            focus.city = city;
            focus.enterRequested = true;
        }

        /// <summary>
        /// Leaves the focus view of <paramref name="city"/> if it is shown.
        /// </summary>
        /// <param name="city">The city.</param>
        internal static void Leave(BranchCity city)
        {
            if (IsShown(city))
            {
                active.StartLeaving();
            }
        }

        #region Life cycle

        /// <summary>
        /// Reacts to the input and to changes of the city.
        /// </summary>
        private void Update()
        {
            if (state.Phase != FocusPhase.Room)
            {
                Guarded(UpdateView);
            }
            // The movement of the player is suspended by the window until the button is
            // released, which must not be mistaken for its original state.
            else if (enterRequested && !SEEInput.RotateCamera())
            {
                enterRequested = false;
                StartEntering();
            }
        }

        /// <summary>
        /// Moves the camera after everything else has moved.
        /// </summary>
        private void LateUpdate()
        {
            if (state.Phase != FocusPhase.Room)
            {
                Guarded(MoveCamera);
            }
        }

        /// <summary>
        /// Is back in the room at once. Called also if the city is destroyed or Play mode ends.
        /// </summary>
        private void OnDisable()
        {
            enterRequested = false;
            Abort();
        }

        /// <summary>
        /// Runs <paramref name="action"/> and is back in the room at once if it fails.
        /// </summary>
        /// <param name="action">What to run.</param>
        private void Guarded(Action action)
        {
            // The camera may be destroyed before the city, for instance, when Play mode is stopped.
            if (state.Phase != FocusPhase.Room && viewCamera == null)
            {
                Abort();
                return;
            }
            try
            {
                action();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Abort();
                ShowNotification.Error("Focus view", $"Back to the room after an error: {e.Message}", log: false);
            }
        }

        /// <summary>
        /// Is back in the room at once, from whatever phase.
        /// </summary>
        private void Abort()
        {
            state.Abort();
            Restore();
        }

        /// <summary>
        /// Changes the scene and starts the movement of the camera to the city.
        /// </summary>
        private void StartEntering()
        {
            string obstacle = Obstacle(city);
            if (obstacle != null)
            {
                ShowNotification.Info("Focus view", obstacle, log: false);
                return;
            }
            Guarded(() =>
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                active = this;
                searches = new Measure();
                frames = new Measure();
                heldButton = null;
                dragEnded = false;
                actionVersion = GlobalActionHistory.ActionTransitionVersion;

                ChangeCamera();
                SuspendPlayer();
                undo.Push(("window", () =>
                {
                    if (TryGetComponent(out BranchWindow window))
                    {
                        window.RestorePlace();
                    }
                }));
                if (TryGetComponent(out BranchWindow window))
                {
                    window.PlaceLeft();
                }

                cursor = TryGetComponent(out CityCursor cityCursor) && cityCursor.Cursor != null
                    ? cityCursor.Cursor.transform : null;
                isolation = new SceneIsolation(transform, cursor);
                undo.Push(("room", isolation.Restore));
                isolation.Search();

                orbit = new OrbitCamera(viewCamera.transform.eulerAngles.y, initialPitch);
                ShowReminder();
                ShowLabels();
                undo.Push(("colors, spheres and lines", style.Restore));
                ApplyStyle();
                Frame(glide: false);
                state.Enter();
                Debug.Log($"Focus view of city \"{name}\" entered in {stopwatch.ElapsedMilliseconds} ms: "
                          + $"{isolation.HiddenRenderers} renderers of the room hidden.\n");
            });
        }

        /// <summary>
        /// Starts the movement of the camera back to the player.
        /// </summary>
        private void StartLeaving()
        {
            leaveStart = new Pose(viewCamera.transform.position, viewCamera.transform.rotation);
            leaveFieldOfView = viewCamera.fieldOfView;
            leaveShift = shift;
            if (state.Leave())
            {
                orbit.Release();
                heldButton = null;
            }
        }

        /// <summary>
        /// Undoes all changes to the scene.
        /// </summary>
        private void Restore()
        {
            ReleaseSelection();
            if (undo.Count > 0)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                while (undo.Count > 0)
                {
                    (string step, Action action) = undo.Pop();
                    try
                    {
                        action();
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"Focus view: could not restore the {step}.\n");
                        Debug.LogException(e);
                    }
                }
                Debug.Log($"Focus view left in {stopwatch.ElapsedMilliseconds} ms. Search for new objects: {searches}. "
                          + $"With spheres and names: {frames}.\n");
            }
            if (active == this)
            {
                active = null;
            }
        }

        #endregion

        #region Changes to the scene

        /// <summary>
        /// Prepares the main camera.
        /// </summary>
        private void ChangeCamera()
        {
            viewCamera = MainCamera.Camera;
            if (viewCamera == null)
            {
                throw new InvalidOperationException("There is no main camera.");
            }
            Camera changed = viewCamera;
            Transform cameraTransform = changed.transform;
            home = new Pose(cameraTransform.localPosition, cameraTransform.localRotation);
            homeFieldOfView = changed.fieldOfView;
            shift = Vector2.zero;
            Pose originalPose = home;
            CameraClearFlags clearFlags = changed.clearFlags;
            Color background = changed.backgroundColor;
            float fieldOfView = changed.fieldOfView;
            float reachInRoom = Raycasting.InteractableReach;
            bool occlusionCulling = changed.useOcclusionCulling;
            int eventMask = changed.eventMask;
            undo.Push(("reach of the mouse", () => Raycasting.InteractableReach = reachInRoom));
            undo.Push(("camera", () =>
            {
                if (changed == null)
                {
                    return;
                }
                cameraTransform.localPosition = originalPose.position;
                cameraTransform.localRotation = originalPose.rotation;
                changed.clearFlags = clearFlags;
                changed.backgroundColor = background;
                changed.fieldOfView = fieldOfView;
                changed.ResetProjectionMatrix();
                changed.useOcclusionCulling = occlusionCulling;
                changed.eventMask = eventMask;
            }));

            changed.clearFlags = CameraClearFlags.SolidColor;
            changed.backgroundColor = nightBlue;
            // The occlusion was worked out for a room whose walls are not hidden.
            changed.useOcclusionCulling = false;
            // Otherwise, the invisible furniture would keep the mouse from the city.
            changed.eventMask = Layers.InteractableObjectsLayerMask;
            Raycasting.InteractableReach = reach;
        }

        /// <summary>
        /// Suspends whatever moves the player, the camera or parts of the city by mouse or keyboard.
        /// </summary>
        private void SuspendPlayer()
        {
            GameObject player = LocalPlayer.Instance;
            if (player == null)
            {
                return;
            }
            Suspend(player.GetComponentsInChildren<DesktopPlayerMovement>(true));
            Suspend(player.GetComponentsInChildren<ZoomActionDesktop>(true));
            Suspend(player.GetComponentsInChildren<ShuffleAction>(true));
            Suspend(player.GetComponentsInChildren<PlayerMenu>(true));
            // Whose window this is and which action is chosen in the room does not matter here.
            Suspend(player.GetComponentsInChildren<AbstractStateIndicator>(true));
        }

        /// <summary>
        /// Disables <paramref name="behaviours"/> until the view is left.
        /// </summary>
        /// <param name="behaviours">The components.</param>
        private void Suspend(IEnumerable<Behaviour> behaviours)
        {
            foreach (Behaviour behaviour in behaviours)
            {
                // One that is disabled already is to stay so.
                if (!behaviour.enabled)
                {
                    continue;
                }
                undo.Push((behaviour.GetType().Name, () =>
                {
                    if (behaviour != null)
                    {
                        behaviour.enabled = true;
                    }
                }));
                behaviour.enabled = false;
            }
        }

        /// <summary>
        /// Goes on with looking for objects of the room that are not hidden yet.
        /// </summary>
        private void SearchRoom()
        {
            if (Time.unscaledTime < nextSearch)
            {
                return;
            }
            Stopwatch stopwatch = Stopwatch.StartNew();
            if (isolation.Search(searchBudget))
            {
                nextSearch = Time.unscaledTime + searchPause;
            }
            searches.Add(stopwatch);
        }

        /// <summary>
        /// Shows how to leave the view at the lower edge of the screen, whether or not a
        /// window is open.
        /// </summary>
        private void ShowReminder()
        {
            GameObject canvas = UICanvas.Canvas;
            if (canvas == null)
            {
                Debug.LogWarning("There is no canvas for the reminder of how to leave the focus view.\n");
                return;
            }
            GameObject reminder = PrefabInstantiator.InstantiatePrefab(reminderPrefab, canvas.transform, false);
            undo.Push(("reminder", () =>
            {
                if (reminder != null)
                {
                    Destroyer.Destroy(reminder);
                }
            }));
            reminder.name = "FocusReminder";
            RectTransform rectTransform = (RectTransform)reminder.transform;
            reminderPlace = rectTransform;
            rectTransform.anchorMin = rectTransform.anchorMax = rectTransform.pivot = new Vector2(0.5f, 0);
            rectTransform.anchoredPosition = new Vector2(0, 10);
            rectTransform.sizeDelta = new Vector2(320, 40);
            reminder.MustGetComponent<Image>().color = new Color(0, 0, 0, 0.5f);
            reminder.transform.Find("ModeText").gameObject.MustGetComponent<TextMeshProUGUI>().text = BranchPanelTexts.FocusReminder;
            // The city can be clicked and rotated behind it.
            foreach (Graphic graphic in reminder.GetComponentsInChildren<Graphic>())
            {
                graphic.raycastTarget = false;
            }
        }

        /// <summary>
        /// Prepares showing the names of files and authors.
        /// </summary>
        private void ShowLabels()
        {
            GameObject canvas = UICanvas.Canvas;
            labels = canvas == null ? null : new FocusLabels(canvas.transform);
            if (labels != null)
            {
                undo.Push(("names", labels.Dispose));
            }
        }

        /// <summary>
        /// Colors the city as it is shown now, and names its files and authors.
        /// </summary>
        private void ApplyStyle()
        {
            styledFiles = city.BranchFileNodes;
            style.Restore();
            style.Apply(city);
            if (labels == null)
            {
                return;
            }

            labels.Clear();
            Dictionary<string, GameObject> buildings = new();
            foreach (GameObject file in styledFiles)
            {
                if (file != null && file.activeInHierarchy)
                {
                    buildings[file.name] = file;
                }
            }
            BranchSummary summary = city.SelectedBranchSummary;
            BranchConflictReport report = city.TrialMergeReport;
            IReadOnlyDictionary<string, IReadOnlyList<string>> conflicts = report == null
                ? null : SelectedBranchConflicts.ByFile(report, city.SelectedBranch);
            IReadOnlyList<LabelChoice.Choice> choices = LabelChoice.Choose(
                buildings.Keys, file => conflicts != null && conflicts.ContainsKey(file),
                file => summary != null && summary.LinesByFile.TryGetValue(file, out (int Added, int Deleted) lines)
                    ? lines.Added + lines.Deleted : 0);
            foreach ((GameObject sphere, string author, Color color) in style.Authors)
            {
                labels.Add(sphere, author, color, LabelPlacement.Kind.Author);
            }
            foreach (LabelChoice.Choice choice in choices)
            {
                labels.Add(buildings[choice.Path], choice.Text, choice.IsConflicting ? conflictColor : Color.white,
                           choice.IsConflicting ? LabelPlacement.Kind.Conflict : LabelPlacement.Kind.Other);
            }
        }

        #endregion

        #region Every frame

        /// <summary>
        /// Leaves the view if there is a reason to, and moves the camera as the user wants.
        /// </summary>
        private void UpdateView()
        {
            // Asked in every phase, as it must know whether the shortcuts were on in the last frame.
            EscapeEffect escape = state.Escape(SEEInput.Cancel(), SEEInput.KeyboardShortcutsEnabled,
                                               () => OpenMenus().Count > 0);
            if (escape == EscapeEffect.CloseMenu)
            {
                CloseMenus();
            }

            if (!gameObject.IsCodeCityDrawn())
            {
                Abort();
                ShowNotification.Info("Focus view", "The city is no longer drawn. Back to the room.", log: false);
                return;
            }
            if (state.Phase == FocusPhase.Leaving)
            {
                return;
            }
            if (city.IsTransitionRunning)
            {
                ShowNotification.Info("Focus view", "The city is changing. Back to the room.", log: false);
                StartLeaving();
                return;
            }
            // An action started by the context menu, such as moving a node, is done in the room.
            if (escape == EscapeEffect.Leave || city.SelectedBranch == SelectedBranchConflicts.NoBranch
                || GlobalActionHistory.ActionTransitionVersion != actionVersion)
            {
                StartLeaving();
                return;
            }

            // When Play mode is stopped, the event system, which tells whether the mouse is over
            // a window, is gone one frame earlier than this component.
            if (state.Phase == FocusPhase.Focus && EventSystem.current != null)
            {
                FollowMouse();
            }
        }

        /// <summary>
        /// Rotates and zooms, and selects what is clicked.
        /// </summary>
        private void FollowMouse()
        {
            if (heldButton == null)
            {
                if (Raycasting.IsMouseOverGUI())
                {
                    return;
                }
                orbit.Zoom(SEEInput.MouseScrollDelta);
                if (SEEInput.MouseDown(MouseButton.Left))
                {
                    heldButton = MouseButton.Left;
                    // SEE selects when the button is pressed. Whether this is a click or the
                    // start of a rotation is known only when it is released.
                    selectOnClick = SEEInput.SelectionEnabled;
                    selectionHeldBack = selectOnClick;
                    SEEInput.SelectionEnabled = false;
                }
                else if (SEEInput.MouseDown(MouseButton.Right))
                {
                    heldButton = MouseButton.Right;
                }
                if (heldButton != null)
                {
                    orbit.Press(SEEInput.MousePosition, dragThreshold);
                }
                return;
            }

            orbit.Move(SEEInput.MousePosition);
            if (!SEEInput.MouseHold(heldButton.Value))
            {
                bool isLeft = heldButton == MouseButton.Left;
                heldButton = null;
                dragEnded = orbit.IsDragged;
                if (orbit.Release() && isLeft && selectOnClick && !Raycasting.IsMouseOverGUI())
                {
                    Select();
                }
            }
        }

        /// <summary>
        /// Selects what the mouse points at, in the same way as <see cref="SelectAction"/>.
        /// </summary>
        private static void Select()
        {
            InteractableObject selected = null;
            if (Raycasting.RaycastInteractableObjectBase(out RaycastHit hit, out InteractableObjectBase hitObject)
                && hitObject is InteractableObject interactable
                && interactable.IsInteractable(interactable.PartiallyInteractable ? hit.point : null))
            {
                selected = interactable;
            }
            if (!KeyBindings.IsKeyPressed(UnityEngine.InputSystem.Key.LeftCtrl))
            {
                InteractableObject.ReplaceSelection(selected, true);
            }
            else if (selected != null)
            {
                selected.SetSelect(!selected.IsSelected, true);
            }
        }

        /// <summary>
        /// Lets SEE select again if it was kept from doing so.
        /// </summary>
        private void ReleaseSelection()
        {
            if (selectionHeldBack)
            {
                selectionHeldBack = false;
                SEEInput.SelectionEnabled = true;
            }
        }

        /// <summary>
        /// Moves the camera, hides new objects of the room and ends the view when the
        /// camera is back.
        /// </summary>
        private void MoveCamera()
        {
            ReleaseSelection();
            if (dragEnded)
            {
                dragEnded = false;
                // With several objects selected, SEE opens the menu even if the mouse was dragged.
                CloseMenus();
            }

            // The movement of the player would turn the view if resumed with the button held.
            bool mayArrive = state.Phase != FocusPhase.Leaving || !SEEInput.RotateCamera();
            // A slow frame, such as the one of entering, must not swallow the movement.
            float time = Mathf.Min(Time.deltaTime, 0.05f);
            state.Advance(time, mayArrive);
            if (state.Phase == FocusPhase.Room)
            {
                Restore();
                return;
            }
            Stopwatch stopwatch = Stopwatch.StartNew();
            SearchRoom();
            FollowCity();

            orbit.Advance(time);
            Pose pose = orbit.Pose;
            float fieldOfView = focusFieldOfView;
            shift = orbit.ScreenPosition;
            float progress = state.Progress;
            if (state.Phase == FocusPhase.Entering)
            {
                pose = Between(HomeInWorld(), pose, progress);
                fieldOfView = Mathf.Lerp(homeFieldOfView, fieldOfView, progress);
                shift *= progress;
            }
            else if (state.Phase == FocusPhase.Leaving)
            {
                pose = Between(leaveStart, HomeInWorld(), progress);
                fieldOfView = Mathf.Lerp(leaveFieldOfView, homeFieldOfView, progress);
                shift = leaveShift * (1 - progress);
            }
            viewCamera.transform.SetPositionAndRotation(pose.position, pose.rotation);
            Project(fieldOfView);

            float share = state.Phase == FocusPhase.Leaving ? 1 - progress : progress;
            style.MoveSpheres(orbit.Rotation, share);
            UpdateLabels(share, time);
            frames.Add(stopwatch);
        }

        /// <summary>
        /// Adapts the view if the city shows its branch anew, for instance, because another one
        /// was chosen.
        /// </summary>
        private void FollowCity()
        {
            if (state.Phase == FocusPhase.Leaving)
            {
                return;
            }
            bool isOutdated = !ReferenceEquals(city.BranchFileNodes, styledFiles);
            if (isOutdated)
            {
                ApplyStyle();
            }
            // The files of a branch chosen just now are not known yet; until then, the
            // camera stays.
            if (city.SelectedBranch != framedBranch && city.SelectedBranchSummary != null)
            {
                Frame(glide: true);
            }
            else if (isOutdated)
            {
                ArrangeSpheres();
            }
        }

        /// <summary>
        /// Moves the names to their buildings and spheres.
        /// </summary>
        /// <param name="alpha">How opaque they are, from 0 to 1.</param>
        /// <param name="time">The time since the last frame.</param>
        private void UpdateLabels(float alpha, float time)
        {
            if (labels == null)
            {
                return;
            }
            GameObject hovered = null;
            string hoveredName = null;
            InteractableObject interactable = InteractableObject.HoveredObjectWithWorldFlag;
            if (interactable != null && interactable.gameObject.IsNode() && interactable.transform.IsChildOf(transform))
            {
                hovered = interactable.gameObject;
                hoveredName = hovered.name[(hovered.name.LastIndexOf('/') + 1)..];
                style.HideHoverLabel(hovered);
            }
            labels.Hover(hovered, hoveredName);

            covered.Clear();
            if (TryGetComponent(out BranchWindow window) && window.ScreenRect() is Rect place)
            {
                covered.Add(place);
            }
            if (reminderPlace != null)
            {
                Rect rect = reminderPlace.rect;
                Vector2 min = reminderPlace.TransformPoint(rect.min);
                covered.Add(new Rect(min, (Vector2)reminderPlace.TransformPoint(rect.max) - min));
            }
            labels.Update(viewCamera, covered, alpha, time,
                          isSettled: state.Phase == FocusPhase.Focus && !orbit.IsGliding);
        }

        /// <summary>
        /// Sets the projection of the camera with the image moved by <see cref="shift"/>.
        /// </summary>
        /// <param name="fieldOfView">The vertical field of view in degrees.</param>
        /// <remarks>
        /// The rays of the mouse and the effects of highlighted objects are derived from the
        /// projection by Unity and Highlight Plus, so that they follow it. Set anew
        /// in every frame because the size of the screen may have changed.
        /// </remarks>
        private void Project(float fieldOfView)
        {
            viewCamera.fieldOfView = fieldOfView;
            viewCamera.ResetProjectionMatrix();
            Matrix4x4 projection = viewCamera.projectionMatrix;
            projection.m02 -= shift.x;
            projection.m12 -= shift.y;
            viewCamera.projectionMatrix = projection;
        }

        /// <summary>
        /// Where the camera is in the room, in world space.
        /// </summary>
        /// <returns>The position and rotation.</returns>
        private Pose HomeInWorld()
        {
            Transform parent = viewCamera.transform.parent;
            return parent == null ? home : new Pose(parent.TransformPoint(home.position), parent.rotation * home.rotation);
        }

        /// <summary>
        /// A position and rotation between two others.
        /// </summary>
        /// <param name="from">The start.</param>
        /// <param name="to">The end.</param>
        /// <param name="share">The share of the way, from 0 to 1.</param>
        /// <returns>The position and rotation.</returns>
        private static Pose Between(Pose from, Pose to, float share)
        {
            return new Pose(Vector3.Lerp(from.position, to.position, share),
                            Quaternion.Slerp(from.rotation, to.rotation, share));
        }

        #endregion

        #region Framing

        /// <summary>
        /// Directs the camera at the files of the chosen branch, or at all nodes of the city if
        /// none of the files has a building or they are not known yet. Leaves space above
        /// them for the spheres of the authors.
        /// </summary>
        /// <param name="glide">Whether to move there gradually.</param>
        private void Frame(bool glide)
        {
            framedBranch = city.SelectedBranchSummary == null ? null : city.SelectedBranch;
            Bounds nodes = new(transform.position, Vector3.zero);
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>())
            {
                if (renderer.gameObject.IsNode())
                {
                    nodes.Encapsulate(renderer.bounds);
                }
            }

            List<Bounds> framed = new();
            foreach (GameObject file in city.BranchFileNodes)
            {
                if (file != null && file.activeInHierarchy && file.TryGetComponent(out Renderer renderer))
                {
                    framed.Add(renderer.bounds);
                }
            }
            if (framed.Count == 0)
            {
                framed.Add(nodes);
            }
            Bounds all = framed[0];
            foreach (Bounds bounds in framed)
            {
                all.Encapsulate(bounds);
            }

            Rect? window = TryGetComponent(out BranchWindow branchWindow) ? branchWindow.ScreenRect() : null;
            FocusFraming.Area area = FocusFraming.FreeArea(viewCamera.pixelWidth,
                                                           window == null ? null : (window.Value.xMin, window.Value.xMax));
            float top = style.Authors.Count > 0 ? AuthorPlacement.Band : 0;
            FocusFraming.Shot shot = FocusFraming.Fit(framed, all.center, orbit.Rotation, focusFieldOfView,
                                                      viewCamera.aspect, area, top);
            orbit.MaximalDistance = Mathf.Max(1.5f * shot.Distance,
                                              FocusFraming.DistanceForAll(nodes, focusFieldOfView, viewCamera.aspect, area));
            orbit.LookAt(all.center, shot.Distance, shot.ScreenPosition, glide);
            framing = (framed, shot, area);
            framedCenter = all.center;
            ArrangeSpheres();
        }

        /// <summary>
        /// Places the spheres of the authors behind what the camera was directed at last.
        /// </summary>
        private void ArrangeSpheres()
        {
            float aspect = viewCamera.aspect;
            float distance = framing.Shot.Distance;
            float center = (framing.Area.Center - framing.Shot.ScreenPosition.x) * aspect;
            style.Arrange(new AuthorPlacement(style.Authors.Count, framing.Boxes, framedCenter, distance,
                                              focusFieldOfView, center, framing.Area.Share * aspect),
                          relativeLineWidth * distance);
        }

        #endregion

        #region Context menu

        /// <summary>
        /// The context menus that are open.
        /// </summary>
        /// <returns>The menus.</returns>
        private static List<PopupMenu> OpenMenus()
        {
            List<PopupMenu> menus = new();
            foreach (PopupMenu menu in FindObjectsByType<PopupMenu>(FindObjectsSortMode.None))
            {
                if (menu.IsOpen)
                {
                    menus.Add(menu);
                }
            }
            return menus;
        }

        /// <summary>
        /// Closes all open context menus.
        /// </summary>
        private static void CloseMenus()
        {
            foreach (PopupMenu menu in OpenMenus())
            {
                menu.HideMenuAsync().Forget();
            }
        }

        #endregion
    }
}
