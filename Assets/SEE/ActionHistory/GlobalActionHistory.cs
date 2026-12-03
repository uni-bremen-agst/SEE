using SEE.Controls.ReversibleActions;
using System;
using static SEE.ReversibleActionHistory.ActionHistory;

namespace SEE.ReversibleActionHistory
{
    /// <summary>
    /// This class manages the history of actions triggered by the player and that
    /// can be undone and re-done.
    /// </summary>
    public static class GlobalActionHistory
    {
        /// <summary>
        /// The history of actions.
        /// </summary>
        private static readonly ActionHistory history = new();

        /// <summary>
        /// A counter that is incremented whenever the user (or code acting on behalf
        /// of the user) explicitly changes the current action, that is, on every call of
        /// <see cref="Execute(ActionStateType)"/>, and on every <see cref="Undo"/> and
        /// <see cref="Redo"/> that actually takes place. It is not incremented when an
        /// action completes by itself and the history continues with a new instance of
        /// the same action (see <see cref="Update"/>).
        ///
        /// The value itself has no meaning; only whether it has changed matters.
        /// A client remembers the value at some point in time and later compares it
        /// with the current value. If the two differ, an explicit transition has happened
        /// in between, so the action the client started may no longer be the current one,
        /// and decisions the client made based on the earlier state are outdated.
        ///
        /// Example: When an action is started from the context menu, the context menu
        /// remembers this value right after starting the action and waits until the
        /// action completes or is canceled. Then it restores the tool the user had
        /// selected before. If the value has changed in the meantime, because the user
        /// selected another tool or used Undo or Redo, the context menu must not restore
        /// the previous tool, because that would override the user's newer decision.
        /// </summary>
        internal static ulong ActionTransitionVersion { get; private set; }

        /// <summary>
        /// Is raised when the <see cref="ActionStateType"/> of the currently executing action changes.
        /// The first argument is the previous action state type and the second argument is the new one.
        /// </summary>
        public static event Action<ActionStateType, ActionStateType> ActionStateChanged
        {
            add => history.ActionStateChanged += value;
            remove => history.ActionStateChanged -= value;
        }

        /// <summary>
        /// Forwards an effect reported outside the regular history update to the local action history.
        /// Only the currently executing action can cause the existing redo entries to be discarded.
        /// </summary>
        /// <param name="action">The action that produced the new effect.</param>
        public static void InvalidateRedoHistory(IReversibleAction action)
        {
            history.InvalidateRedoHistory(action);
        }

        /// <summary>
        /// Executes the currently active action (if there is any).
        /// Expected to be called once for every frame.
        /// </summary>
        public static void Update()
        {
            history.Update();
        }

        /// <summary>
        /// Undoes the currently active action (if there is any).
        /// Invalidates pending context-menu restorations before processing Undo.
        /// </summary>
        /// <returns>The action whose effects were reverted, or null if nothing was undone.</returns>
        public static IReversibleAction Undo()
        {
            if (history.UndoCount() > 0)
            {
                ActionTransitionVersion++;
                return history.Undo();
            }
            return null;
        }

        /// <summary>
        /// Re-does the action that was previously undone.
        /// Invalidates pending context-menu restorations before processing Redo.
        /// </summary>
        /// <remarks>
        /// If Redo fails because of a conflict, <see cref="ActionHistory.Redo"/>
        /// resumes the action that was current before, so no transition has taken
        /// place. <see cref="ActionTransitionVersion"/> is then reset, so that
        /// a pending context-menu restoration for that action, for instance, of an
        /// unfinished New Edge action, still restores the previous tool.
        /// </remarks>
        /// <exception cref="RedoImpossible">Thrown if a conflict prevents the redo.</exception>
        public static void Redo()
        {
            if (history.RedoCount() > 0)
            {
                ulong previousVersion = ActionTransitionVersion;
                ActionTransitionVersion++;
                try
                {
                    history.Redo();
                }
                catch (RedoImpossible)
                {
                    ActionTransitionVersion = previousVersion;
                    throw;
                }
            }
        }

        /// <summary>
        /// Executes the given kind of <paramref name="actionType"/> as new.
        /// Invalidates pending context-menu restorations before activating the new action.
        /// </summary>
        /// <param name="actionType">Kind of action to be executed.</param>
        public static void Execute(ActionStateType actionType)
        {
            IReversibleAction action = actionType.CreateReversible();
            ActionTransitionVersion++;
            history.Execute(action);
        }

        /// <summary>
        /// Pushes new actions to the history of executed actions.
        /// </summary>
        /// <param name="action">The action and all of its specific values which are needed for the history.</param>
        public static void Push(GlobalHistoryEntry action)
        {
            history.Push(action);
        }

        /// <summary>
        /// Replaces an item in the globalHistory.
        /// </summary>
        /// <param name="oldItem">The item that should be replaced.</param>
        /// <param name="newItem">The new item inserted instead.</param>
        /// <param name="isNetwork">True, if the call comes from another client through the network, else false.</param>
        public static void Replace(GlobalHistoryEntry oldItem, GlobalHistoryEntry newItem, bool isNetwork)
        {
            history.Replace(oldItem, newItem, isNetwork);
        }

        /// <summary>
        /// Removes the action with given <paramref name="id"/> from the history of executed actions.
        /// </summary>
        /// <param name="id">The ID of the action that should be removed.</param>
        public static void RemoveAction(string id)
        {
            history.RemoveAction(id);
        }

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of the currently executed
        /// action. If no such action is currently executed, null is returned.
        /// </summary>
        /// <returns><see cref="ActionStateType"/> of the currently executed action or null.</returns>
        public static ActionStateType Current()
        {
            return history.CurrentAction?.GetActionStateType();
        }

        /// <summary>
        /// Gets the currently executed action.
        /// </summary>
        /// <returns>The currently executed action.</returns>
        public static IReversibleAction CurrentAction()
        {
            return history.CurrentAction;
        }

        /// <summary>
        /// Gets the action that would be redone next, or null if no
        /// redoable action exists.
        /// </summary>
        public static IReversibleAction NextRedoAction => history.NextRedoAction;

        /// <summary>
        /// True if the action history is empty.
        /// </summary>
        /// <returns>True if the action history is empty.</returns>
        public static bool IsEmpty()
        {
            return history.UndoCount() == 0;
        }
    }
}
