using System.Collections.Generic;
using System.Linq;
using SEE.Controls.ReversibleActions;
using SEE.Controls.KeyActions;
using SEE.Game;
using SEE.UI.Menu;
using SEE.UI.Notification;
using SEE.UI.StateIndicator;
using SEE.Utils;
using SEE.Extensions;
using UnityEngine;
using SEE.XR;
using MoreLinq;
using SEE.ReversibleActionHistory;

namespace SEE.UI
{
    /// <summary>
    /// Implements the behaviour of the in-game player menu, in which action states can be selected.
    /// </summary>
    /// <remarks>This component is attached to a player via DesktopPlayer.prefab./></remarks>
    public class PlayerMenu : MonoBehaviour
    {
        /// <summary>
        /// The UI object representing the menu the user chooses the action state from.
        /// </summary>
        private SelectionMenu modeMenu;

        /// <summary>
        /// The UI object representing the indicator, which displays the current action state on the screen.
        /// </summary>
        private ActionStateIndicator indicator;

        /// <summary>
        /// This creates and returns the mode menu, with which you can select the active game mode.
        ///
        /// Available modes can be found in <see cref="ActionStateType"/>.
        /// </summary>
        /// <param name="attachTo">The game object the menu should be attached to. If null, a
        /// new game object will be created.</param>
        /// <returns>The newly created mode menu component.</returns>
        private static SelectionMenu CreateModeMenu(GameObject attachTo = null)
        {
            // Note: A ?? expression can't be used here, or Unity's overloaded null-check will be overridden.
            GameObject modeMenuGO = attachTo ? attachTo : new GameObject { name = "Mode Menu" };

            ActionStateType firstType = ActionStateTypes.FirstActionStateType();
            IList<MenuEntry> entries = MenuEntries(ActionStateTypes.AllRootTypes);

            // Initial state will be the first action state type
            GlobalActionHistory.Execute(firstType);

            SelectionMenu modeMenu = modeMenuGO.AddComponent<SelectionMenu>();
            modeMenu.Title = "Mode Selection";
            modeMenu.Description = "Please select the mode you want to activate.";
            modeMenu.AddEntries(entries);
            // Assumption: The name of an action type is used as the title of the menu entry.
            modeMenu.ActiveEntry = entries.First(t => t.Title == firstType.Name);
            return modeMenu;

            #region Local Functions

            // Sets up the menu structure according to given forest structure and content.
            // Returns the list of all MenuEntry instances created for all roots of this forest.
            IList<MenuEntry> MenuEntries(Forest<AbstractActionStateType> allTypes)
            {
                List<MenuEntry> result = new();
                // A mapping of the action groups created onto their corresponding NestedMenuEntry.
                // It will be used to add nested actions (atomic or groups) as a child of their
                // containing NestedMenuEntry (added to the InnerEntries of it).
                Dictionary<ActionStateTypeGroup, NestedMenuEntry<MenuEntry>> toNestedMenuEntry = new();
                allTypes.PreorderTraverse(Visit);
                return result;

                // The callback being called during the pre-order traversal of the forest
                // where the traversal passes the currently visited node as parameter 'child'
                // and the child's parent in parameter 'parent'. The 'parent' will be null
                // if 'child' is a root.
                // If 'child' is an atomic ActionStateType, a corresponding
                // MenuEntry will be created.
                // If 'child' is an ActionStateTypeGroup, a corresponding NestedMenuEntry will
                // be created.
                // If 'parent' is null, thus, 'child' is a root, 'child' will be added to 'result'.
                bool Visit(AbstractActionStateType child, AbstractActionStateType parent)
                {
                    // The menu entry created for child (either a ToggleMenuEntry for an ActionStateType
                    // or a NestedMenuEntry for an ActionStateTypeGroup).
                    MenuEntry entry;

                    if (child is ActionStateType actionStateType)
                    {
                        MenuEntry menuEntry = new(SelectAction: () => GlobalActionHistory.Execute(actionStateType),
                                                  Title: actionStateType.Name,
                                                  Description: actionStateType.Description,
                                                  EntryColor: actionStateType.Color,
                                                  Icon: actionStateType.Icon);
                        entry = menuEntry;
                    }
                    else if (child is ActionStateTypeGroup actionStateTypeGroup)
                    {
                        NestedMenuEntry<MenuEntry> nestedMenuEntry = new(innerEntries: new List<MenuEntry>(),
                                                                          title: actionStateTypeGroup.Name,
                                                                          description: actionStateTypeGroup.Description,
                                                                          entryColor: actionStateTypeGroup.Color,
                                                                          icon: actionStateTypeGroup.Icon);
                        toNestedMenuEntry[actionStateTypeGroup] = nestedMenuEntry;
                        entry = nestedMenuEntry;
                    }
                    else
                    {
                        throw new System.NotImplementedException($"{nameof(child)} not handled.");
                    }

                    // If child is not a root (i.e., has a parent), we will add the entry to
                    // the InnerEntries of the NestedMenuEntry corresponding to the parent.
                    // We know that such a NestedMenuEntry must exist, because we are doing a
                    // preorder traversal.
                    if (parent != null)
                    {
                        if (parent is ActionStateTypeGroup parentGroup)
                        {
                            toNestedMenuEntry[parentGroup].InnerEntries.Add(entry);
                        }
                        else
                        {
                            throw new System.InvalidCastException($"Parent is expected to be an {nameof(ActionStateTypeGroup)}.");
                        }
                    }
                    else
                    {
                        result.Add(entry);
                    }
                    // Continue with the traversal.
                    return true;
                }
            }

            #endregion
        }

        /// <summary>
        /// This creates and returns the <see cref="ActionStateIndicator"/>, which displays the current mode.
        /// The indicator will either be attached to the given GameObject or to a new GameObject if
        /// <paramref name="attachTo"/> is null.
        /// </summary>
        /// <param name="attachTo">The GameObject the indicator shall be attached to.
        /// If null, a new one will be created.</param>
        /// <returns>The newly created ActionStateIndicator.</returns>
        private static ActionStateIndicator CreateActionStateIndicator(GameObject attachTo = null)
        {
            // Note: A ?? expression can't be used here, or Unity's overloaded null-check will be overridden.
            GameObject actionStateGO = attachTo ? attachTo : new GameObject { name = "Action State Indicator" };
            return actionStateGO.AddComponent<ActionStateIndicator>();
        }

        private void Start()
        {
            modeMenu = CreateModeMenu(gameObject);
            indicator = CreateActionStateIndicator(gameObject);
            // Whenever the state is changed, the action state indicator should reflect that.
            modeMenu.OnEntrySelected += SetIndicatorStateToEntry;
            // Initialize action state indicator to current action state.
            SetIndicatorStateToEntry(modeMenu.ActiveEntry);
        }

        /// <summary>
        /// Whenever the state is changed, the action state <see cref="indicator"/> should reflect that.
        /// </summary>
        /// <param name="entry">The entry to be set.</param>
        private void SetIndicatorStateToEntry(MenuEntry entry)
        {
            indicator.ChangeState(entry.Title, entry.EntryColor.WithAlpha(0.5f));
        }

        /// <summary>
        /// Unsubsribes <see cref="SetIndicatorStateToEntry(MenuEntry)"/> from
        /// <see cref="OnEntrySelected"/> of <see cref="modeMenu"/>
        /// </summary>
        private void OnDestroy()
        {
            if (modeMenu != null)
            {
                modeMenu.OnEntrySelected -= SetIndicatorStateToEntry;
            }
        }

        /// <summary>
        /// Handles keyboard selection, menu visibility, undo, redo, and
        /// updates the currently executing action.
        /// Synchronizes radial tool selections before processing history shortcuts.
        /// Context-menu actions preserve the user's selected tool when
        /// they are undone or redone.
        /// </summary>
        private void Update()
        {
            if (RadialSelection.IndicatorChange)
            {
                ActionStateType currentAction = GlobalActionHistory.Current();
                SetPlayerMenu(currentAction.Name);
                indicator.ChangeActionState(currentAction);
                RadialSelection.IndicatorChange = false;
            }

            // Select action state via numbers on the keyboard.
            for (int i = 0; i < modeMenu.Entries.Count; i++)
            {
                if (SEEInput.DigitKeyPressed(i))
                {
                    modeMenu.SelectEntry(modeMenu.Entries[i]);
                    break;
                }
            }

            // Allow toggling the menu unless its search field is focused.
            bool shouldReactToToggleMenu = (modeMenu.ShowMenu && !modeMenu.IsSearchFocused)
                || (!modeMenu.ShowMenu && SEEInput.KeyboardShortcutsEnabled);

            if (shouldReactToToggleMenu && KeyBindings.IsDown(KeyAction.ToggleMenu))
            {
                modeMenu.ToggleMenu();
            }

            if (SEEInput.Undo())
            {
                ActionStateType selectedTool = GetSelectedTool();
                IReversibleAction runningAction = GlobalActionHistory.CurrentAction();

                IReversibleAction undoneAction = null;
                try
                {
                    undoneAction = GlobalActionHistory.Undo();
                }
                catch (UndoImpossible e)
                {
                    // Continue so that the menu reflects the action resumed by the history.
                    ShowNotification.Warn("Undo not possible", e.Message);
                }

                ActionStateType toolToRestore = null;

                if (undoneAction is AbstractPlayerAction contextAction
                    && contextAction.WasExecutedViaContextMenu)
                {
                    // Undoing a context-menu action must not replace the tool the user
                    // had selected. While the context-menu action was still running,
                    // the player menu showed that action, so restore the tool active before it.
                    toolToRestore = ReferenceEquals(contextAction, runningAction)
                        && contextAction.ActionStateBeforeContextMenu != null
                            ? contextAction.ActionStateBeforeContextMenu
                            : selectedTool;
                }

                if (toolToRestore != null)
                {
                    if (GlobalActionHistory.Current() != toolToRestore)
                    {
                        GlobalActionHistory.Execute(toolToRestore);
                    }
                }
                else if (GlobalActionHistory.IsEmpty())
                {
                    modeMenu.ResetToBase();
                    GlobalActionHistory.Execute(ActionStateTypes.FirstActionStateType());
                }

                ActionStateType currentAction = GlobalActionHistory.Current();
                SetPlayerMenu(currentAction.Name);
                indicator.ChangeActionState(currentAction);
            }
            else if (SEEInput.Redo())
            {
                ActionStateType selectedTool = GetSelectedTool();
                IReversibleAction actionToRedo = GlobalActionHistory.NextRedoAction;

                bool redone = false;
                try
                {
                    GlobalActionHistory.Redo();
                    redone = true;
                }
                catch (RedoImpossible e)
                {
                    // Continue so that the menu reflects the action resumed by the history.
                    ShowNotification.Warn("Redo not possible", e.Message);
                }

                if (redone
                    && actionToRedo is AbstractPlayerAction contextAction
                    && contextAction.WasExecutedViaContextMenu
                    && selectedTool != null
                    && GlobalActionHistory.Current() != selectedTool)
                {
                    // Restore the selected tool after redoing the
                    // context-menu action. The completed action remains
                    // in the undo history.
                    GlobalActionHistory.Execute(selectedTool);
                }
                else if (GlobalActionHistory.IsEmpty())
                {
                    // A failed Redo may leave no action to resume.
                    modeMenu.ResetToBase();
                    GlobalActionHistory.Execute(ActionStateTypes.FirstActionStateType());
                }

                ActionStateType currentAction = GlobalActionHistory.Current();
                SetPlayerMenu(currentAction.Name);
                indicator.ChangeActionState(currentAction);
            }

            GlobalActionHistory.Update();
        }

        /// <summary>
        /// Returns the action state associated with the tool currently
        /// selected in the player menu. Falls back to the current history
        /// action when no matching menu entry can be found.
        /// </summary>
        /// <returns>The selected tool's action state, or null if unavailable.</returns>
        private ActionStateType GetSelectedTool()
        {
            string selectedName = modeMenu.ActiveEntry?.Title;

            return ActionStateTypes.AllRootTypes.AllElements()
                .OfType<ActionStateType>()
                .FirstOrDefault(actionType => actionType.Name == selectedName)
                ?? GlobalActionHistory.Current();
        }

        /// <summary>
        /// Sets the currently selected menu entry in PlayerMenu to the action with given <paramref name="actionName"/>.
        /// </summary>
        /// <param name="actionName">Name of the menu entry to be set.</param>
        private static void SetPlayerMenu(string actionName)
        {
            if (LocalPlayer.TryGetPlayerMenu(out PlayerMenu playerMenu))
            {
                // We cannot use PlayerActionHistory.Current here
                MenuEntry entry = playerMenu.modeMenu.Entries
                    .FirstOrDefault(x => x.Title.Equals(actionName))
                    ?? SearchForEntry(actionName);
                playerMenu.modeMenu.ActiveEntry = entry;
            }
            foreach (MenuEntry toggleMenuEntry in playerMenu.modeMenu.Entries)
            {
                if (toggleMenuEntry.Title.Equals(actionName))
                {
                    playerMenu.modeMenu.ActiveEntry = toggleMenuEntry;
                    break;
                }
            }
        }

        /// <summary>
        /// Searches for the specified <paramref name="actionName"/>
        /// and returns the corresponding <see cref="MenuEntry"/>.
        /// </summary>
        /// <param name="actionName">The name of the action to search for.</param>
        /// <returns>The corresponding <see cref="MenuEntry"/> if found. Otherwise, null.</returns>
        private static MenuEntry SearchForEntry(string actionName)
        {
            if (!LocalPlayer.TryGetPlayerMenu(out PlayerMenu playerMenu))
            {
                return null;
            }

            if (playerMenu.modeMenu.CurrentLevel > 0)
            {
                playerMenu.modeMenu.ResetToBase();
            }

            // Try to find top-level entry.
            MenuEntry entry = playerMenu.modeMenu.Entries
                .FirstOrDefault(x => x.Title.Equals(actionName));

            if (entry != null)
            {
                return entry;
            }

            // Otherwise search recursively in nested entries.
            foreach (NestedMenuEntry<MenuEntry> nested in playerMenu.modeMenu.Entries
                .OfType<NestedMenuEntry<MenuEntry>>())
            {
                entry ??= SearchRecursively(nested, actionName, playerMenu);
                if (entry != null)
                {
                    return entry;
                }
            }

            return null;

            static MenuEntry SearchRecursively(NestedMenuEntry<MenuEntry> group, string actionName, PlayerMenu playerMenu)
            {
                MenuEntry entry = null;
                foreach (MenuEntry e in group.InnerEntries)
                {
                    if (e is NestedMenuEntry<MenuEntry> nested)
                    {
                        playerMenu.modeMenu.SelectEntry(group);
                        entry = SearchRecursively(nested, actionName, playerMenu);
                    }
                    else
                    {
                        if (e.Title.Equals(actionName))
                        {
                            playerMenu.modeMenu.SelectEntry(group);
                            entry = e;
                        }
                    }
                }
                return entry;
            }
        }

        /// <summary>
        /// Updates the menu depending on the currently selected action in <see cref="GlobalActionHistory"/>.
        /// It changes the current selected menu entry in PlayerMenu and
        /// it changes also the depending indicator.
        /// </summary>
        internal void UpdateActiveEntry()
        {
            ActionStateType currentAction = GlobalActionHistory.Current();
            SetPlayerMenu(currentAction.Name);
            indicator.ChangeActionState(currentAction);

            foreach (MenuEntry entry in modeMenu.Entries)
            {
                if (entry.Title.Equals(currentAction.Name))
                {
                    modeMenu.SelectEntry(entry);
                }
            }
        }
    }
}