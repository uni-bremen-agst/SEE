using DynamicPanels;
using Michsky.MUIP;
using SEE.Controls.KeyActions;
using SEE.Controls.Players;
using SEE.Extensions;
using SEE.Game.City;
using SEE.Game.City.BranchFocus;
using SEE.Utils;
using SEE.VCS;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SEE.UI.Window.BranchWindow
{
    /// <summary>
    /// A window in which the local player chooses the branch a <see cref="BranchCity"/>
    /// is shown for and reads what that branch changes and where it conflicts.
    /// </summary>
    /// <remarks>
    /// Built from the prefabs of the tree window. The window keeps no state of the
    /// city itself: it reads and sets the properties the inspector shows and rebuilds
    /// its list whenever the city tells that they have changed. Closing it therefore
    /// leaves the chosen branch and its view as they are.
    ///
    /// Not shared with other players, which is the default of <see cref="BaseWindow"/>.
    ///
    /// <b>Keyboard.</b> While the search field has the focus, the keyboard shortcuts of
    /// SEE are off, so that typing does not move the player. This follows the focus of
    /// the field, checked in every frame, and not its being selected: after Escape and
    /// Enter, the field has lost the focus but is still the selected object, so that a
    /// click gives it the focus again without its telling of a selection.
    ///
    /// <b>Mouse.</b> SEE ignores the mouse wheel and clicks for the city while the mouse
    /// is over a window. The rotation of the camera does not make that check. A drag
    /// that starts over this window must not turn the camera, so the movement of the
    /// player is suspended until the button is released. This must be decided before
    /// <see cref="DesktopPlayerMovement"/> looks at the mouse in the same frame, hence
    /// the execution order.
    /// </remarks>
    [DefaultExecutionOrder(-100)]
    public class BranchWindow : BaseWindow
    {
        /// <summary>
        /// Path to the prefab with the search field and the scrollable list.
        /// </summary>
        private const string contentPrefab = "Prefabs/UI/TreeView";

        /// <summary>
        /// Path to the prefab of an item of the list.
        /// </summary>
        private const string itemPrefab = "Prefabs/UI/TreeViewItem";

        /// <summary>
        /// The amount by which an item is indented per level.
        /// </summary>
        private const int indentShift = 22;

        /// <summary>
        /// The font size of all items. That of the prefab shrinks with the length of the text.
        /// </summary>
        private const float fontSize = 24;

        /// <summary>
        /// The size of the font of the branches in the focus view.
        /// </summary>
        private const float focusFontSize = 20;

        /// <summary>
        /// The distance the list is scrolled per unit of the mouse wheel. The prefab has 0.1,
        /// with which the list hardly moves.
        /// </summary>
        /// <remarks>
        /// An item takes 55 units of the canvas, and the input module reports 6 units for a
        /// full notch. Notches of a mouse turned slowly on macOS arrive as less than a full
        /// one, so that this yields about three items there and four elsewhere. A trackpad
        /// reports many small fractions, to which the distance is proportional.
        /// </remarks>
        private const float scrollSensitivity = 40;

        /// <summary>
        /// The color of items that can be clicked.
        /// </summary>
        private static readonly Color clickableColor = new(0.25f, 0.41f, 0.60f);

        /// <summary>
        /// The color of the entry chosen.
        /// </summary>
        private static readonly Color chosenColor = new(0.18f, 0.55f, 0.34f);

        /// <summary>
        /// The color of items that only tell something.
        /// </summary>
        private static readonly Color plainColor = new(0.30f, 0.30f, 0.30f);

        /// <summary>
        /// The alpha keys for the gradient of an item (fully opaque).
        /// </summary>
        private static readonly GradientAlphaKey[] alphaKeys = { new(1, 0), new(1, 1) };

        /// <summary>
        /// The city whose branches are shown. Must be set before the window is started.
        /// </summary>
        internal BranchCity City;

        /// <summary>
        /// The object containing the items; null until the window has been set up.
        /// </summary>
        private RectTransform items;

        /// <summary>
        /// Scrolls the list.
        /// </summary>
        private ScrollRect scrollRect;

        /// <summary>
        /// The item of the branch chosen; null if it is not in the list.
        /// </summary>
        private RectTransform chosenItem;

        /// <summary>
        /// The branch chosen when the list was built last.
        /// </summary>
        private string listedBranch;

        /// <summary>
        /// Whether the list is to be scrolled to <see cref="chosenItem"/>, because another branch
        /// has been chosen, whose summary may still be missing.
        /// </summary>
        private bool scrollsToChosen;

        /// <summary>
        /// Where the list was scrolled to for the sake of <see cref="scrollsToChosen"/>; null if
        /// that has not been done yet.
        /// </summary>
        private float? scrolledTo;

        /// <summary>
        /// The field in which the user searches for a branch.
        /// </summary>
        private TMP_InputField searchField;

        /// <summary>
        /// The text of the item telling what keeps the user from choosing a branch;
        /// null if there is no such item.
        /// </summary>
        private TextMeshProUGUI statusText;

        /// <summary>
        /// Whether the list is to be built anew in the next frame.
        /// </summary>
        private bool outdated;

        /// <summary>
        /// Whether this window has switched the keyboard shortcuts off.
        /// </summary>
        private bool shortcutsOff;

        /// <summary>
        /// The last frame in which the search field had the focus.
        /// </summary>
        private int lastFocusedFrame;

        /// <summary>
        /// Whether this window has activated the tooltip.
        /// </summary>
        private bool tooltipActive;

        /// <summary>
        /// Whether the user was rotating the camera in the last frame.
        /// </summary>
        private bool wasRotating;

        /// <summary>
        /// The movement of the player suspended by this window; null if it is not suspended.
        /// </summary>
        private DesktopPlayerMovement suspendedMovement;

        /// <summary>
        /// The label of the button for the focus view; null if the button is not shown.
        /// </summary>
        private string focusLabel;

        /// <summary>
        /// The position and size of the window on the canvas before the focus view; null if it
        /// was not moved.
        /// </summary>
        private (Vector2 Position, Vector2 Size)? placeInRoom;

        /// <summary>
        /// The share of the width of the screen the window takes at most in the focus view.
        /// </summary>
        private const float focusWidth = 0.3f;

        /// <summary>
        /// The share of the height of the screen the window takes in the focus view.
        /// </summary>
        private const float focusHeight = 0.94f;

        /// <summary>
        /// The title of the window for <paramref name="city"/>.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <returns>The title.</returns>
        internal static string TitleFor(BranchCity city) => $"Branches - {city.name}";

        protected override void StartDesktop()
        {
            if (City == null)
            {
                Debug.LogError($"{nameof(City)} must be set before starting the branch window.\n");
                return;
            }
            base.StartDesktop();
            Transform root = PrefabInstantiator.InstantiatePrefab(contentPrefab, Window.transform.Find("Content"), false).transform;
            items = (RectTransform)root.Find("Content/Items");
            // The prefab comes with buttons for the tree window only.
            root.Find("Search/Filter").gameObject.SetActive(false);
            root.Find("Search/Sort").gameObject.SetActive(false);
            root.Find("Search/Group").gameObject.SetActive(false);
            scrollRect = root.gameObject.MustGetComponent<ScrollRect>();
            scrollRect.scrollSensitivity = scrollSensitivity;

            searchField = root.Find("Search/SearchField").gameObject.MustGetComponent<TMP_InputField>();
            // Told before another input field is selected, which switches them off for itself.
            searchField.onDeselect.AddListener(_ => SwitchShortcutsOn());
            searchField.onValueChanged.AddListener(_ => outdated = true);

            City.BranchPanelChanged += MarkOutdated;
            City.StartAuthorCounts();
            listedBranch = City.SelectedBranch;
            Rebuild();
            if (BranchFocus.IsShown(City))
            {
                PlaceLeft();
            }
        }

        protected override void OnDisable()
        {
            SwitchShortcutsOn();
            ResumeMovement();
            HideTooltip();
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            SwitchShortcutsOn();
            ResumeMovement();
            HideTooltip();
            // Not compared by Unity's operator: the city may be destroyed along with
            // this window, but its event and its counting must be ended nevertheless.
            if (City is not null)
            {
                City.BranchPanelChanged -= MarkOutdated;
                City.CancelAuthorCounts();
            }
            base.OnDestroy();
        }

        protected override void UpdateDesktop()
        {
            if (items == null || City == null)
            {
                return;
            }
            FollowFocus();
            KeepCameraStill();
            // What keeps the user from the focus view may change without the city telling so.
            if (outdated || focusLabel != null && focusLabel != FocusLabel())
            {
                Rebuild();
            }
            else if (statusText != null)
            {
                // The progress of the trial merges is not worth building the list anew.
                statusText.text = City.BranchPanelStatus ?? "";
            }
        }

        public override void RebuildLayout()
        {
            // Nothing needs to be done.
        }

        #region Keyboard and mouse

        /// <summary>
        /// Switches the keyboard shortcuts off as long as the search field has the focus.
        /// </summary>
        private void FollowFocus()
        {
            if (searchField.isFocused)
            {
                SEEInput.KeyboardShortcutsEnabled = false;
                shortcutsOff = true;
                lastFocusedFrame = Time.frameCount;
            }
            // One frame later, so that the key that ended the typing is no shortcut, too.
            else if (shortcutsOff && Time.frameCount > lastFocusedFrame + 1)
            {
                SwitchShortcutsOn();
                // Left selected, the field would get the focus back by Escape or Enter.
                EventSystem eventSystem = EventSystem.current;
                if (eventSystem != null && eventSystem.currentSelectedGameObject == searchField.gameObject)
                {
                    eventSystem.SetSelectedGameObject(null);
                }
            }
        }

        /// <summary>
        /// Switches the keyboard shortcuts on again if this window has switched them off.
        /// Leaves them alone otherwise: another input field may have the focus.
        /// </summary>
        private void SwitchShortcutsOn()
        {
            if (shortcutsOff)
            {
                shortcutsOff = false;
                SEEInput.KeyboardShortcutsEnabled = true;
            }
        }

        /// <summary>
        /// Suspends the movement of the player if the user has just started to rotate the
        /// camera with the mouse over this window, and resumes it once the user stops.
        /// </summary>
        private void KeepCameraStill()
        {
            bool isRotating = SEEInput.RotateCamera();
            if (!isRotating)
            {
                ResumeMovement();
            }
            else if (!wasRotating && IsMouseOverWindow() && DesktopPlayerMovement.Local != null)
            {
                suspendedMovement = DesktopPlayerMovement.Local;
                suspendedMovement.enabled = false;
            }
            wasRotating = isRotating;
        }

        /// <summary>
        /// Resumes the movement of the player if this window has suspended it.
        /// </summary>
        private void ResumeMovement()
        {
            if (suspendedMovement != null)
            {
                suspendedMovement.enabled = true;
            }
            suspendedMovement = null;
        }

        /// <summary>
        /// Whether the mouse is over this window, its frame and tabs included.
        /// </summary>
        /// <returns>True if it is.</returns>
        private bool IsMouseOverWindow()
        {
            if (Window == null || !Window.activeInHierarchy)
            {
                return false;
            }
            Panel panel = Window.GetComponentInParent<Panel>();
            Transform frame = panel == null ? Window.transform : panel.transform;
            // The canvas of the UI is an overlay on the screen, hence no camera.
            return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)frame, SEEInput.MousePosition, null);
        }

        #endregion

        #region Focus view

        /// <summary>
        /// The current label of the button for the focus view.
        /// </summary>
        /// <returns>The label.</returns>
        private string FocusLabel()
        {
            bool isShown = BranchFocus.IsShown(City);
            return BranchPanelTexts.FocusButton(isShown, isShown ? null : BranchFocus.Obstacle(City));
        }

        /// <summary>
        /// Adds the button for the focus view, or a gray item telling why it cannot be opened.
        /// </summary>
        private void AddFocusButton()
        {
            focusLabel = FocusLabel();
            if (BranchFocus.IsShown(City))
            {
                AddItem(focusLabel, Icons.ArrowLeft, 0, clickableColor, () => BranchFocus.Leave(City));
            }
            else if (focusLabel == BranchPanelTexts.FocusView)
            {
                AddItem(focusLabel, Icons.Crosshairs, 0, clickableColor, () => BranchFocus.Enter(City));
            }
            else
            {
                AddItem(focusLabel, Icons.Crosshairs, 0, plainColor);
            }
        }

        /// <summary>
        /// The panel containing this window.
        /// </summary>
        /// <returns>The panel; null if there is none.</returns>
        private Panel PanelOfWindow() => Window == null ? null : Window.GetComponentInParent<Panel>(true);

        /// <summary>
        /// Moves the window to the left edge of the screen for the focus view and makes it
        /// narrow and high. Leaves a docked window where the user has docked it.
        /// </summary>
        internal void PlaceLeft()
        {
            Panel panel = PanelOfWindow();
            if (panel == null || panel.IsDocked || placeInRoom != null)
            {
                return;
            }
            placeInRoom = (panel.Position, panel.Size);
            Vector2 screen = panel.Canvas.Size;
            panel.FloatingSize = new Vector2(Mathf.Min(panel.Size.x, focusWidth * screen.x), focusHeight * screen.y);
            panel.RectTransform.anchoredPosition = new Vector2(0, (screen.y - panel.Size.y) / 2);
        }

        /// <summary>
        /// Gives the window the position and size it had before <see cref="PlaceLeft"/>, unless
        /// the user has docked it meanwhile.
        /// </summary>
        internal void RestorePlace()
        {
            Panel panel = PanelOfWindow();
            if (placeInRoom != null && panel != null && !panel.IsDocked)
            {
                panel.FloatingSize = placeInRoom.Value.Size;
                panel.RectTransform.anchoredPosition = placeInRoom.Value.Position;
            }
            placeInRoom = null;
        }

        /// <summary>
        /// The place of the window on the screen in pixels.
        /// </summary>
        /// <returns>The place; null if the window is not visible.</returns>
        internal Rect? ScreenRect()
        {
            Panel panel = PanelOfWindow();
            if (panel == null || !Window.activeInHierarchy)
            {
                return null;
            }
            // The canvas of the UI is an overlay on the screen, whose units are pixels.
            Rect rect = panel.RectTransform.rect;
            Vector2 min = panel.RectTransform.TransformPoint(rect.min);
            Vector2 max = panel.RectTransform.TransformPoint(rect.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        #endregion

        #region List

        /// <summary>
        /// Has the list built anew in the next frame, however often it is called until then.
        /// </summary>
        private void MarkOutdated() => outdated = true;

        /// <summary>
        /// Builds the list anew from the current state of the city. Scrolls it only if another
        /// branch has been chosen.
        /// </summary>
        private void Rebuild()
        {
            if (listedBranch != City.SelectedBranch)
            {
                listedBranch = City.SelectedBranch;
                scrollsToChosen = true;
                scrolledTo = null;
            }
            BuildList();
            if (scrollsToChosen)
            {
                ScrollToChosen();
            }
        }

        /// <summary>
        /// Scrolls the list so that the branch chosen is at the top, with its details below. To be
        /// called whenever the list has been built until the details are there, as the list
        /// may be too short before.
        /// </summary>
        private void ScrollToChosen()
        {
            // The user has scrolled meanwhile.
            if (scrolledTo != null && Mathf.Abs(items.anchoredPosition.y - scrolledTo.Value) > 1)
            {
                scrollsToChosen = false;
                return;
            }
            if (chosenItem == null)
            {
                return;
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(items);
            float top = -(chosenItem.localPosition.y + chosenItem.rect.yMax);
            float end = Mathf.Max(items.rect.height - scrollRect.viewport.rect.height, 0);
            scrollRect.StopMovement();
            items.anchoredPosition = items.anchoredPosition.WithXY(y: Mathf.Min(top, end));
            scrolledTo = items.anchoredPosition.y;
            scrollsToChosen = City.SelectedBranchSummary == null && !SelectedBranchConflicts.IsNoBranch(listedBranch);
        }

        /// <summary>
        /// Replaces all items by those for the current state of the city.
        /// </summary>
        private void BuildList()
        {
            outdated = false;
            chosenItem = null;
            focusLabel = null;
            // An item destroyed does not tell that the mouse has left it.
            HideTooltip();
            foreach (Transform child in items)
            {
                // It is destroyed only at the end of the frame and must not take space until then.
                child.gameObject.SetActive(false);
                Destroyer.Destroy(child.gameObject);
            }

            string status = City.BranchPanelStatus;
            statusText = status == null ? null : AddItem(status, Icons.Info, 0, plainColor);
            AddFocusButton();
            if (!City.EnableTrialMerge)
            {
                return;
            }

            BranchConflictReport report = City.TrialMergeReport;
            AddCheckbox("Gray other files", City.GrayOtherFiles, value => City.GrayOtherFiles = value);
            AddCheckbox(BranchPanelTexts.ShowMerged(report), City.ShowMergedBranches,
                        value => City.ShowMergedBranches = value);
            if (report == null)
            {
                return;
            }

            string chosen = City.SelectedBranch;
            AddBranch(BranchPanelTexts.WholeCity, SelectedBranchConflicts.NoBranch, chosen);
            if (chosen == report.DefaultBranch)
            {
                // It can be chosen in the inspector only.
                AddItem($"{chosen} is the default branch: the city is shown as usual.", Icons.Info, 0, plainColor);
            }

            bool isFocused = BranchFocus.IsShown(City);
            IReadOnlyList<BranchList.Row> rows = BranchList.Rows(report);
            IReadOnlyList<BranchList.Row> found = BranchList.Search(rows, searchField.text);
            foreach (BranchList.Row row in found)
            {
                AddBranch(isFocused ? BranchPanelTexts.FocusRow(row, City.BranchAuthorCounts)
                                    : BranchPanelTexts.Row(row, City.BranchAuthorCounts), row.Branch, chosen);
                if (row.Branch == chosen)
                {
                    AddDetails(report, chosen);
                }
            }
            if (found.Count == 0 && rows.Count > 0)
            {
                AddItem(BranchPanelTexts.NothingFound, Icons.Info, 0, plainColor);
            }
        }

        /// <summary>
        /// Adds the summary of the chosen branch and the files it would conflict in.
        /// </summary>
        /// <param name="report">The report of the trial merges.</param>
        /// <param name="branch">The chosen branch.</param>
        private void AddDetails(BranchConflictReport report, string branch)
        {
            bool isFocused = BranchFocus.IsShown(City);
            BranchSummary summary = City.SelectedBranchSummary;
            if (summary == null)
            {
                AddItem(City.BranchSummaryText, Icons.Info, 1, plainColor);
            }
            else
            {
                foreach (string line in BranchPanelTexts.SummaryLines(summary, withAuthors: !isFocused))
                {
                    AddItem(line, Icons.Info, 1, plainColor);
                }
                if (isFocused)
                {
                    // In the colors of their spheres and lines.
                    foreach (AuthorColors.Entry author in AuthorColors.Of(City))
                    {
                        AddItem(BranchPanelTexts.Author(author.Author, author.Files), Icons.Pencil, 1, author.Color);
                    }
                }
            }

            IReadOnlyDictionary<string, IReadOnlyList<string>> conflicts = SelectedBranchConflicts.ByFile(report, branch);
            AddItem(BranchPanelTexts.ConflictHeading(conflicts.Count), Icons.Split, 1, plainColor);
            HashSet<string> gameNodes = new(City.GameNodeIDs());
            foreach (KeyValuePair<string, IReadOnlyList<string>> conflict in conflicts)
            {
                string path = conflict.Key;
                IReadOnlyList<string> others = conflict.Value;
                if (isFocused)
                {
                    others = others.Select(BranchPanelTexts.ShortBranch).ToList();
                }
                bool hasBuilding = gameNodes.Contains(path);
                // Without any game node, the city is not drawn, which the status tells.
                string text = BranchPanelTexts.ConflictingFile(path, others, hasBuilding || gameNodes.Count == 0);
                if (hasBuilding)
                {
                    AddItem(text, Icons.LightBulb, 2, clickableColor, () => City.HighlightFile(path));
                }
                else
                {
                    AddItem(text, Icons.Code, 2, plainColor);
                }
                if (others.Count > 1)
                {
                    foreach (string other in others)
                    {
                        AddItem(other, Icons.Split, 3, plainColor);
                    }
                }
            }
        }

        /// <summary>
        /// Adds an entry to choose <paramref name="branch"/>.
        /// </summary>
        /// <param name="text">The text of the entry.</param>
        /// <param name="branch">The branch, or <see cref="SelectedBranchConflicts.NoBranch"/>.</param>
        /// <param name="chosen">The branch chosen currently.</param>
        private void AddBranch(string text, string branch, string chosen)
        {
            bool isChosen = branch == chosen;
            TextMeshProUGUI textMesh = AddItem(text, isChosen ? Icons.CheckedRadio : Icons.EmptyRadio, 0,
                                               isChosen ? chosenColor : clickableColor, () => City.SelectedBranch = branch);
            if (isChosen)
            {
                chosenItem = (RectTransform)textMesh.transform.parent.parent;
            }
            if (BranchFocus.IsShown(City))
            {
                ShowInFull(textMesh);
            }
        }

        /// <summary>
        /// Lets an item be as high as its text needs, broken into lines.
        /// </summary>
        /// <param name="textMesh">The component showing the text.</param>
        private void ShowInFull(TextMeshProUGUI textMesh)
        {
            RectTransform foreground = (RectTransform)textMesh.transform.parent;
            RectTransform item = (RectTransform)foreground.parent;
            RectTransform background = (RectTransform)item.Find("Background");
            textMesh.fontSize = focusFontSize;
            textMesh.textWrappingMode = TextWrappingModes.Normal;
            // The width of the item is set by the list only later on.
            float width = items.rect.width + textMesh.rectTransform.sizeDelta.x;
            float missing = textMesh.GetPreferredValues(textMesh.text, width, 0).y + focusFontSize / 2 - item.sizeDelta.y;
            if (missing > 0)
            {
                foreach (RectTransform part in new[] { item, foreground, background })
                {
                    part.sizeDelta += new Vector2(0, missing);
                }
            }
        }

        /// <summary>
        /// Adds a checkbox.
        /// </summary>
        /// <param name="text">The label.</param>
        /// <param name="value">Whether it is checked.</param>
        /// <param name="setter">Called with the new value when the user clicks it.</param>
        private void AddCheckbox(string text, bool value, Action<bool> setter)
        {
            AddItem(text, value ? Icons.CheckedCheckbox : Icons.EmptyCheckbox, 0, clickableColor, () => setter(!value));
        }

        /// <summary>
        /// Adds an item to the end of the list.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="icon">The icon, given as a unicode character.</param>
        /// <param name="level">The level of indentation.</param>
        /// <param name="color">The color of the background.</param>
        /// <param name="onClick">Called when the user clicks the item with the left mouse button;
        /// null if the item only tells something.</param>
        /// <returns>The component showing <paramref name="text"/>.</returns>
        private TextMeshProUGUI AddItem(string text, char icon, int level, Color color, Action onClick = null)
        {
            GameObject item = PrefabInstantiator.InstantiatePrefab(itemPrefab, items, false);
            RectTransform foreground = (RectTransform)item.transform.Find("Foreground");
            RectTransform background = (RectTransform)item.transform.Find("Background");
            foreground.offsetMin = foreground.offsetMin.WithXY(x: indentShift * level);
            background.offsetMin = background.offsetMin.WithXY(x: indentShift * level);
            foreground.Find("Expand Icon").gameObject.SetActive(false);

            Color textColor = color.IdealTextColor();
            TextMeshProUGUI textMesh = foreground.Find("Text").gameObject.MustGetComponent<TextMeshProUGUI>();
            // Names of branches and files are shown as they are, whatever is in them.
            textMesh.richText = false;
            textMesh.enableAutoSizing = false;
            textMesh.fontSize = fontSize;
            textMesh.textWrappingMode = TextWrappingModes.NoWrap;
            textMesh.overflowMode = TextOverflowModes.Ellipsis;
            textMesh.text = text;
            textMesh.color = textColor;
            TextMeshProUGUI iconMesh = foreground.Find("Type Icon").gameObject.MustGetComponent<TextMeshProUGUI>();
            iconMesh.text = icon.ToString();
            iconMesh.color = textColor;

            Color[] gradient = { color, color.Darker(0.3f) };
            background.gameObject.MustGetComponent<UIGradient>().EffectGradient
                      .SetKeys(gradient.ToGradientColorKeys().ToArray(), alphaKeys);

            PointerHelper pointerHelper = item.MustGetComponent<PointerHelper>();
            pointerHelper.EnterEvent.AddListener(_ => ShowTooltip(textMesh));
            pointerHelper.ExitEvent.AddListener(_ => HideTooltip());

            if (onClick == null)
            {
                // No feedback on hovering for an item that cannot be clicked.
                item.MustGetComponent<Button>().transition = Selectable.Transition.None;
            }
            else
            {
                pointerHelper.ClickEvent.AddListener(e =>
                {
                    if (e.button == PointerEventData.InputButton.Left)
                    {
                        onClick();
                    }
                });
            }
            return textMesh;
        }

        /// <summary>
        /// Shows the full text of an item as a tooltip if it is cut off in the list.
        /// </summary>
        /// <param name="textMesh">The component showing the text.</param>
        private void ShowTooltip(TextMeshProUGUI textMesh)
        {
            if (textMesh.isTextTruncated)
            {
                // The tooltip would take parts of a name in angle brackets for formatting.
                Tooltip.ActivateWith($"<noparse>{textMesh.text}</noparse>");
                tooltipActive = true;
            }
        }

        /// <summary>
        /// Hides the tooltip if this window has activated it. Leaves it alone otherwise:
        /// there is only one, which others use, too.
        /// </summary>
        private void HideTooltip()
        {
            if (tooltipActive)
            {
                tooltipActive = false;
                Tooltip.Deactivate();
            }
        }

        #endregion
    }
}
