using System;
using System.Collections.Generic;
using UnityEngine;
using SEE.Graphs;
using SEE.Controls.Interactables;
using SEE.SceneManipulation;
using SEE.Extensions;
using SEE.Net.Actions.GraphElement;
using SEE.UI.PropertyDialog;
using SEE.Utils;
using SEE.GraphElementRefs;
using SEE.Controls.KeyActions;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Action to edit an existing node's attributes.
    /// </summary>
    internal class EditNodeAction : AbstractPlayerAction
    {
        /// <summary>
        /// The life cycle of this edit action.
        /// </summary>
        private enum ProgressState
        {
            NoNodeSelected,  // initial state when no node is selected
            WaitingForInput, // a node is currently selected, the dialog is opened, and we wait for input
            ValuesAreGiven,  // the dialog is closed and input is given
            EditIsCanceled,  // the edit action is canceled
        }

        /// <summary>
        /// The current state of the edit node process.
        /// </summary>
        private ProgressState progress = ProgressState.NoNodeSelected;

        /// <summary>
        /// The information we need to (re-)edit a node.
        /// </summary>
        private struct Memento
        {
            /// <summary>
            /// Node whose state is represented here.
            /// </summary>
            public readonly Node Node;
            /// <summary>
            /// The original source name of the node that should be used when the state is to be restored.
            /// </summary>
            public readonly string OriginalName;
            /// <summary>
            /// The original type of the node that should be used when the state is to be restored.
            /// </summary>
            public readonly string OriginalType;
            /// <summary>
            /// The new source name of the node that should be used for Redo().
            /// </summary>
            public string NewName;
            /// <summary>
            /// The new type of the node that should be used for Redo().
            /// </summary>
            public string NewType;
            /// <summary>
            /// Constructor setting the information necessary to re-set an edited node to
            /// its original state.
            /// </summary>
            /// <param name="node">The node that was edited.</param>
            public Memento(Node node)
            {
                this.Node = node;
                this.OriginalName = node.SourceName;
                this.OriginalType = node.Type;
                this.NewName = string.Empty;
                this.NewType = string.Empty;
            }
        }

        /// <summary>
        /// The memento holding the information for Undo and Redo.
        /// </summary>
        private Memento memento;

        /// <summary>
        /// The node property dialog currently owned by this action, or null if no dialog is open.
        /// </summary>
        private NodePropertyDialog dialog;

        /// <summary>
        /// The Update method's behavior depends on the edit-progress state (sequential series).
        /// NoNodeSelected: Waits until a node is selected by selecting a game node via the mouse button.
        /// NodeSelected: Instantiates the canvasObject if a gameNode is selected.
        /// ValuesAreGiven: Saves the new values of the node in a memento and updates the specific node.
        /// EditIsCanceled: Removes the canvas and resets all values if the process is canceled.
        /// See <see cref="IReversibleAction.Update"/>.
        /// </summary>
        /// <returns>True if completed.</returns>
        public override bool Update()
        {
            bool result = false;
            switch (progress)
            {
                case ProgressState.NoNodeSelected:
                    // FIXME: Needs adaptation for VR where no mouse is available.
                    if (KeyBindings.IsMouseButtonDown(0)
                        && Raycasting.RaycastGraphElement(out RaycastHit raycastHit, out GraphElementRef _) == HitGraphElement.Node)
                    {
                        // the hit object is the node to be edited
                        GameObject editedNode = raycastHit.collider.gameObject;
                        if (editedNode.TryGetNode(out Node node))
                        {
                            progress = ProgressState.WaitingForInput;
                            memento = new Memento(node);
                            OpenDialog();
                        }
                        else
                        {
                            Debug.LogError($"Game node {editedNode.name}'s node reference is null.\n");
                        }
                    }
                    break;

                case ProgressState.WaitingForInput:
                    // Waiting until the dialog is closed and all input is present
                    break;

                case ProgressState.ValuesAreGiven:
                    progress = ProgressState.NoNodeSelected;
                    result = true;
                    CurrentState = IReversibleAction.Progress.Completed;
                    NotifyClients(memento.Node);
                    break;

                case ProgressState.EditIsCanceled:
                    progress = ProgressState.NoNodeSelected;
                    break;

                default:
                    throw new NotImplementedException($"Unhandled case {nameof(progress)}.");
            }
            return result;
        }

        /// <summary>
        /// Used to execute the <see cref="EditNodeAction"/> from the context menu.
        /// Opens the edit dialog for the <paramref name="node"/>
        /// and ensures that the <see cref="Update"/> method performs the execution via context menu.
        /// </summary>
        /// <param name="node">The node to be edit.</param>
        public void ContextMenuExecution(Node node)
        {
            progress = ProgressState.WaitingForInput;
            memento = new Memento(node);
            OpenDialog();
        }

        /// <summary>
        /// Sends an EditNodeNetAction to all clients with the given <paramref name="node"/>'s
        /// ID, SourceName and Type.
        /// </summary>
        /// <param name="node">Node whose changes should be propagated.</param>
        private static void NotifyClients(Node node)
        {
            new EditNodeNetAction(node.ID, node.SourceName, node.Type).Execute();
        }

        /// <summary>
        /// Stops this action and closes its pending edit dialog without applying the entered values.
        /// Completed edits retain their memento for Undo and Redo.
        /// </summary>
        public override void Stop()
        {
            base.Stop();

            if (dialog != null)
            {
                NodePropertyDialog abandonedDialog = DetachDialog();
                progress = ProgressState.NoNodeSelected;
                memento = default;
                abandonedDialog.Close();
            }
        }

        /// <summary>
        /// Undoes this EditNodeAction.
        /// </summary>
        public override void Undo()
        {
            base.Undo();
            GameNodeEditor.ChangeName(memento.Node, memento.OriginalName);
            GameNodeEditor.ChangeType(memento.Node, memento.OriginalType);
            NotifyClients(memento.Node);
        }

        /// <summary>
        /// Redoes this EditNodeAction.
        /// </summary>
        public override void Redo()
        {
            base.Redo();
            GameNodeEditor.ChangeName(memento.Node, memento.NewName);
            GameNodeEditor.ChangeType(memento.Node, memento.NewType);
            NotifyClients(memento.Node);
        }

        /// <summary>
        /// Returns a new instance of <see cref="EditNodeAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public static IReversibleAction CreateReversibleAction() => new EditNodeAction();

        /// <summary>
        /// Returns a new instance of <see cref="EditNodeAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public override IReversibleAction NewInstance() => CreateReversibleAction();

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of this action.
        /// </summary>
        /// <returns><see cref="ActionStateType.EditNode"/>.</returns>
        public override ActionStateType GetActionStateType() => ActionStateTypes.EditNode;

        /// <summary>
        /// Returns all IDs of gameObjects manipulated by this action.
        /// </summary>
        /// <returns>All IDs of gameObjects manipulated by this action.</returns>
        public override HashSet<string> GetChangedObjects() =>
            memento.Node == null ? new HashSet<string>() : new HashSet<string> { memento.Node.ID };

        /// <summary>
        /// Opens a dialog where the user can enter the node name and type.
        /// If the user presses the OK button, the SourceName and Type of
        /// <see cref="Memento.Node"/> will have the new values entered
        /// and <see cref="Memento.NewName"/> and <see cref="Memento.NewType"/>
        /// will be set to memorize these and <see cref="progress"/> is
        /// moved forward to <see cref="ProgressState.ValuesAreGiven"/>.
        /// If the user presses the Cancel button, the <see cref="memento"/>
        /// including <see cref="Memento.Node"/> will not be changed and
        /// <see cref="progress"/> is moved forward to
        /// <see cref="ProgressState.EditIsCanceled"/>.
        /// </summary>
        private void OpenDialog()
        {
            // This dialog will set the source name and type of memento.Node.
            dialog = new NodePropertyDialog(memento.Node);
            dialog.OnConfirm.AddListener(OKButtonPressed);
            dialog.OnCancel.AddListener(CancelButtonPressed);
            dialog.Open();
        }

        /// <summary>
        /// Records the confirmed node attributes and releases the action's dialog callbacks.
        /// The dialog closes itself after notifying its listeners.
        /// </summary>
        private void OKButtonPressed()
        {
            if (dialog == null)
            {
                return;
            }

            progress = ProgressState.ValuesAreGiven;
            memento.NewName = memento.Node.SourceName;
            memento.NewType = memento.Node.Type;
            DetachDialog();
            InteractableObject.UnselectAll(true);
        }

        /// <summary>
        /// Records cancellation without modifying the node and releases the action's dialog callbacks.
        /// Signals cancellation to the context menu if the edit was initiated there.
        /// </summary>
        private void CancelButtonPressed()
        {
            if (dialog == null)
            {
                return;
            }

            progress = ProgressState.EditIsCanceled;
            DetachDialog();

            if (WasExecutedViaContextMenu)
            {
                IsCanceled = true;
            }
        }

        /// <summary>
        /// Removes this action's listeners from its open dialog and clears the reference.
        /// </summary>
        /// <returns>The previously owned dialog, or null if none was open.</returns>
        private NodePropertyDialog DetachDialog()
        {
            NodePropertyDialog previousDialog = dialog;
            dialog = null;

            if (previousDialog != null)
            {
                previousDialog.OnConfirm.RemoveListener(OKButtonPressed);
                previousDialog.OnCancel.RemoveListener(CancelButtonPressed);
            }

            return previousDialog;
        }
    }
}
