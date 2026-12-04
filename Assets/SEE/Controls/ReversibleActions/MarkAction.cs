using System.Collections.Generic;
using SEE.Extensions;
using SEE.GraphElementRefs;
using SEE.Net.Actions.GraphElement;
using SEE.SceneManipulation;
using SEE.UserSettings;
using SEE.Utils;
using SEE.XR;
using UnityEngine;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Action to mark a game node by a sphere above it or to remove such a mark again.
    /// Marking works as a toggle: an unmarked node becomes marked and a marked node
    /// becomes unmarked. The change is propagated to all clients and can be undone.
    /// </summary>
    /// <remarks>The visual marking itself is done by <see cref="GameNodeMarker"/>.</remarks>
    internal class MarkAction : AbstractPlayerAction
    {
        /// <summary>
        /// The ID of the game node whose mark was toggled by this action;
        /// null as long as no node has been selected.
        /// The node is looked up by its ID in <see cref="Undo"/> and <see cref="Redo"/>
        /// because its game object may have been replaced in the meantime.
        /// </summary>
        private string nodeID;

        /// <summary>
        /// True if this action marked the node; false if it removed the node's mark.
        /// </summary>
        private bool marked;

        /// <summary>
        /// The game node to be toggled when this action is executed via the context menu.
        /// </summary>
        private GameObject contextMenuNode;

        /// <summary>
        /// Lets this action toggle the mark of <paramref name="gameNode"/> in its next
        /// <see cref="Update"/> without waiting for the user to select a node.
        /// </summary>
        /// <param name="gameNode">The game node selected in the context menu.</param>
        public void ContextMenuExecution(GameObject gameNode)
        {
            contextMenuNode = gameNode;
            ExecuteViaContextMenu = true;
        }

        /// <summary>
        /// Waits until a game node is selected (by mouse, VR controller, or context menu)
        /// and then toggles its mark. See <see cref="IReversibleAction.Update"/>.
        /// </summary>
        /// <returns>True if the mark of a node was toggled.</returns>
        public override bool Update()
        {
            GameObject gameNode = SelectedNode();
            if (gameNode == null)
            {
                return false;
            }
            nodeID = gameNode.name;
            marked = !GameNodeMarker.IsMarked(gameNode);
            Apply(marked);
            CurrentState = IReversibleAction.Progress.Completed;
            return true;
        }

        /// <summary>
        /// Returns the game node the user selected in the current frame, if any.
        /// If the action was started via the context menu, that node is returned.
        /// </summary>
        /// <returns>The selected game node or null if none was selected.</returns>
        private GameObject SelectedNode()
        {
            if (ExecuteViaContextMenu)
            {
                ExecuteViaContextMenu = false;
                if (contextMenuNode == null)
                {
                    IsCanceled = true;
                }
                return contextMenuNode;
            }
            if (UserSetting.IsDesktop && Input.GetMouseButtonDown(0)
                && Raycasting.RaycastGraphElement(out RaycastHit raycastHit, out GraphElementRef graphElementRef, false) == HitGraphElement.Node
                && graphElementRef.gameObject.TryGetComponent(out InteractableObject interactable)
                && interactable.IsInteractable(raycastHit.point))
            {
                return graphElementRef.gameObject;
            }
            if (UserSetting.IsVR && XRSEEActions.Selected
                && InteractableObject.HoveredObjectWithWorldFlag != null
                && InteractableObject.HoveredObjectWithWorldFlag.gameObject.HasNodeRef())
            {
                XRSEEActions.Selected = false;
                return InteractableObject.HoveredObjectWithWorldFlag.gameObject;
            }
            return null;
        }

        /// <summary>
        /// Marks (if <paramref name="mark"/> is true) or unmarks (otherwise) the node
        /// identified by <see cref="nodeID"/> locally and on all other clients.
        /// </summary>
        /// <param name="mark">Whether the node should be marked.</param>
        private void Apply(bool mark)
        {
            GameObject gameNode = GraphElementIDMap.Find(nodeID);
            if (gameNode != null)
            {
                GameNodeMarker.SetMarked(gameNode, mark);
                new MarkNetAction(nodeID, mark).Execute();
            }
        }

        /// <summary>
        /// Restores the mark of the node as it was before this action.
        /// </summary>
        public override void Undo()
        {
            base.Undo();
            Apply(!marked);
        }

        /// <summary>
        /// Toggles the mark of the node again after it was undone.
        /// </summary>
        public override void Redo()
        {
            base.Redo();
            Apply(marked);
        }

        /// <summary>
        /// Returns a new instance of <see cref="MarkAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public static IReversibleAction CreateReversibleAction()
        {
            return new MarkAction();
        }

        /// <summary>
        /// Returns a new instance of <see cref="MarkAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public override IReversibleAction NewInstance()
        {
            return CreateReversibleAction();
        }

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of this action.
        /// </summary>
        /// <returns><see cref="ActionStateTypes.MarkNode"/>.</returns>
        public override ActionStateType GetActionStateType()
        {
            return ActionStateTypes.MarkNode;
        }

        /// <summary>
        /// Returns the IDs of all game objects changed by this action.
        /// </summary>
        /// <returns>The ID of the toggled node or an empty set if no node was toggled yet.</returns>
        public override HashSet<string> GetChangedObjects()
        {
            return nodeID == null ? new HashSet<string>() : new HashSet<string> { nodeID };
        }
    }
}
