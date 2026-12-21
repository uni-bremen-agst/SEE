using Cysharp.Threading.Tasks;
using MoreLinq;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

using SEE.Audio;
using SEE.Controls.KeyActions;
using SEE.Controls.Players;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net.Actions;
using SEE.Net.Actions.GraphElement;
using SEE.SceneManipulation;
using SEE.UI.Menu;
using SEE.UI.Notification;
using SEE.UserSettings;
using SEE.Utils;
using SEE.XR;
using SEE.Controls.Interactables;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Action to delete the currently selected game object (edge or node)
    /// including all its children.
    /// </summary>
    internal class DeleteAction : AbstractPlayerAction
    {
        /// <summary>
        /// Returns a new instance of <see cref="DeleteAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public static IReversibleAction CreateReversibleAction()
        {
            return new DeleteAction();
        }

        /// <summary>
        /// Returns a new instance of <see cref="DeleteAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public override IReversibleAction NewInstance()
        {
            return CreateReversibleAction();
        }

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of this action.
        /// </summary>
        /// <returns><see cref="ActionStateType.Delete"/>.</returns>
        public override ActionStateType GetActionStateType()
        {
            return ActionStateTypes.Delete;
        }

        /// <summary>
        /// Disables the general selection provided by <see cref="SEEInput.Select"/>.
        /// We need to avoid that the selection of graph elements to be deleted
        /// interferes with the general <see cref="SelectAction"/>.
        /// </summary>
        public override void Start()
        {
            base.Start();
            SEEInput.SelectionEnabled = false;
        }

        /// <summary>
        /// Re-enables the general selection provided by <see cref="SEEInput.Select"/>.
        /// </summary>
        public override void Stop()
        {
            base.Stop();
            SEEInput.SelectionEnabled = true;
        }

        /// <summary>
        /// Deletes all objects marked as deleted by this action (i.e., set inactive)
        /// for good if action was actually completed.
        /// </summary>
        ~DeleteAction()
        {
            if (deletedGameObjects != null && CurrentState == IReversibleAction.Progress.Completed)
            {
                foreach (GameObject nodeOrEdge in deletedGameObjects)
                {
                    if (!nodeOrEdge.activeInHierarchy)
                    {
                        Destroyer.Destroy(nodeOrEdge);
                    }
                }
            }
        }

        /// <summary>
        /// The graph elements (game objects, each representing a node or edge) that were
        /// chosen by the user for deletion.
        /// </summary>
        private List<GameObject> hitGraphElements = new();

        /// <summary>
        /// The graph element ids of <see cref="hitGraphElements"/>.
        /// </summary>
        private List<string> hitGraphElementIDs = new();

        /// <summary>
        /// Contains all implicitly deleted nodes and edges as a consequence of the deletion
        /// of one particular selected game object (in <see cref="Update"/>).
        ///
        /// If an edge is deleted, this set will contain only that deleted edge.
        /// If a node is deleted, the whole node subtree rooted by the selected
        /// node including edges whose source or target is contained in the subtree
        /// are deleted and contained in this set. This set will always include the
        /// explicitly selected node to be deleted.
        ///
        /// Note that we will not actually destroy the deleted objects for the time
        /// being to be able to revert the deletion. Instead the objects will simply be set
        /// to inactive so that they are no longer visible and findable. They will
        /// eventually be deleted for good when this action ceases to exist, that
        /// is, in the destructor.
        /// </summary>
        private ISet<GameObject> deletedGameObjects;

        /// <summary>
        /// The elements from <see cref="deletedGameObjects"/>.
        /// The value is only set when the <see cref="GraphElement"/> is a <see cref="Node"/>.
        /// </summary>
        private List<RestoreGraphElement> deletedElements;

        /// <summary>
        /// The <see cref="VisualNodeAttributes"/> for the node types that are deleted, to allow
        /// them to be restored.
        /// This is needed only in the case of deleting an implementation or architecture root.
        /// </summary>
        private Dictionary<string, VisualNodeAttributes> deletedNodeTypes = new();

        /// <summary>
        /// Indicates whether node types should be removed as part of this delete action.
        /// </summary>
        private bool removeNodeTypes = false;

        /// <summary>
        /// Represents the life cycle of a delete action.
        /// </summary>
        private enum ProgressState
        {
            /// <summary>
            /// We are still waiting for the user's request to delete anything.
            /// </summary>
            Input,
            /// <summary>
            /// The user has initiated a deletion by selecting at least one graph element.
            /// </summary>
            Validation,
            /// <summary>
            /// The deletion is to be finalized.
            /// </summary>
            Deletion,
            /// <summary>
            /// The deletion was canceled and this action must not process further input.
            /// </summary>
            Canceled
        }

        /// <summary>
        /// The current state of the delete process.
        /// </summary>
        private ProgressState progress = ProgressState.Input;

        /// <summary>
        /// Indicates whether the validation phase has already been started.
        /// Prevents multiple instances of <see cref="HandleValidationAsync"/>
        /// from being triggered in consecutive Update calls.
        /// </summary>
        private bool validationStarted = false;

        /// <summary>
        /// Whether the current deletion was initiated through the context menu.
        /// </summary>
        private bool validationViaContextMenu = false;

        /// <summary>
        /// See <see cref="IReversibleAction.Update"/>.
        ///
        /// The interaction is as follows. If the user wants to delete only one
        /// graph element, he/she simply selects it. If she/he wants to delete
        /// multiple elements at once, she/he uses a modifier (Ctrl on the keyboard
        /// when running in a desktop environment) and multi-selects all elements to
        /// be deleted. When done, she/he selects the "Delete" entry from the mouse
        /// menu.
        /// </summary>
        /// <returns>True if completed.</returns>
        public override bool Update()
        {
            switch (progress)
            {
                case ProgressState.Input:
                    HandleInputSelection();
                    break;
                case ProgressState.Validation:
                    if (!validationStarted)
                    {
                        validationStarted = true;
                        HandleValidationAsync().Forget();
                    }
                    break;
                case ProgressState.Deletion:
                    return Delete();
                case ProgressState.Canceled:
                    break;
            }
            return false;
        }

        /// <summary>
        /// Handles the input phase of the delete action.
        /// Detects user interactions (mouse click, XR selection, or context menu)
        /// and transitions to the <see cref="ProgressState.Validation"/> phase
        /// once a valid deletion target has been selected.
        /// VR input without a valid graph element as the local world hover target is discarded.
        /// </summary>
        private void HandleInputSelection()
        {
            if (UserSetting.IsDesktop && KeyBindings.IsMouseButtonDown(0)
                && Raycasting.RaycastGraphElement(out RaycastHit raycastHit, out GraphElementRef _)
                    != HitGraphElement.None)
            {
                // the hit object is the one to be deleted
                hitGraphElements.Add(raycastHit.collider.gameObject);
                hitGraphElementIDs.Add(raycastHit.collider.gameObject.name);
                validationViaContextMenu = false;
                progress = ProgressState.Validation;
            }
            else if (UserSetting.IsVR && XRSEEActions.TryConsumeWorldSelection(out InteractableObject target)
                && (target.gameObject.HasNodeRef() || target.gameObject.HasEdgeRef()))
            {
                // the hit object is the one to be deleted
                hitGraphElements.Add(target.gameObject);
                hitGraphElementIDs.Add(target.gameObject.name);
                validationViaContextMenu = false;
                progress = ProgressState.Validation;
            }
            else if (ExecuteViaContextMenu)
            {
                ExecuteViaContextMenu = false;
                validationViaContextMenu = true;
                progress = ProgressState.Validation;
            }
        }

        /// <summary>
        /// Handles the validation phase of the delete action.
        /// Checks the selected deletion targets and shows a confirmation dialog
        /// asking whether unused node types should also be deleted,
        /// but only if one of the selected objects is an architecture or implementation root node.
        /// If the dialog is closed without an explicit choice, the current deletion is canceled.
        /// A regular delete action returns to the input phase, while a context-menu action enters
        /// the <see cref="ProgressState.Canceled"/> state. Otherwise, the action proceeds to the
        /// deletion phase.
        /// </summary>
        private async UniTask HandleValidationAsync()
        {
            if (hitGraphElements.Any(ele => ele.CompareTag(Tags.Node)
                && ele.GetNode().IsArchitectureOrImplementationRoot()))
            {
                string message = "Should the unused node types also be removed?";
                ConfirmResult result =
                    await ConfirmDialog.ConfirmWithResultAsync(ConfirmConfiguration.YesNo(message));

                if (result == ConfirmResult.Closed)
                {
                    hitGraphElements.Clear();
                    hitGraphElementIDs.Clear();
                    removeNodeTypes = false;

                    if (validationViaContextMenu)
                    {
                        progress = ProgressState.Canceled;
                        IsCanceled = true;
                    }
                    else
                    {
                        validationStarted = false;
                        progress = ProgressState.Input;
                    }

                    return;
                }

                removeNodeTypes = result == ConfirmResult.Confirmed;
            }
            progress = ProgressState.Deletion;
        }

        /// <summary>
        /// Executes the deletion.
        /// </summary>
        /// <returns>True if the deletion can be executed.</returns>
        private bool Delete()
        {
            deletedGameObjects = new HashSet<GameObject>();
            deletedElements = new();
            InteractableObject.UnselectAll(true);
            int numberOfExplicitlyDeletedNodes = 0;
            int numberOfExplicitlyDeletedEdges = 0;
            StringBuilder namesOfExplicitlyDeletedElements = new();

            // We will report *all* explicitly deleted graph elements even if it
            // is a long list.
            // Rationale: The goal is to inform the user of the consequences.
            // Reporting only an arbitrary subset hides information. If a user
            // is annoyed by a long report, he/she could always successively delete
            // smaller chunks of graph elements.
            // We will report the total number of implicitly deleted nodes and edges, too.
            // Rationale: The user should be aware of what else gets deleted without
            // overwhelming him/her with all details.
            foreach (GameObject go in hitGraphElements)
            {
                // We only delete nodes and edges and nodes only if they are not the root.
                // The root node must not be deleted.
                bool isNode = go.HasNodeRef();
                bool isEdge = go.HasEdgeRef();
                if (!isNode && !isEdge || isNode && go.IsRoot())
                {
                    continue;
                }

                // Recording the names of explicitly deleted nodes and their number.
                if (isNode)
                {
                    numberOfExplicitlyDeletedNodes++;
                    namesOfExplicitlyDeletedElements.Append(NodeDisplayName(go));
                }
                else
                {
                    // It must be an edge.
                    numberOfExplicitlyDeletedEdges++;
                    namesOfExplicitlyDeletedElements.Append(EdgeDisplayName(go));
                }
                namesOfExplicitlyDeletedElements.Append(' ');

                // Actual deletion (on all clients and locally).
                new DeleteNetAction(go.name, removeNodeTypes).Execute();

                (GraphElementsMemento mem,
                 ISet<GameObject> deleted,
                 Dictionary<string, VisualNodeAttributes> deletedNTypes) = GameElementDeleter.Delete(go, removeNodeTypes);

                if (deleted == null)
                {
                    continue;
                }

                // Keeping a record of what has been deleted (either explicitly or implicitly)
                // later for undo/redo.
                deletedGameObjects.UnionWith(deleted);
                deleted.ForEach(go =>
                {
                    SEECity city = go.ContainingCity<SEECity>();

                    GraphElement ele = GetGraphElement(go);
                    if (ele is Node node)
                    {
                        deletedElements.Add(new RestoreNodeElement(((SubgraphMemento)mem).Parents[node].ID,
                            node.ID, go.transform.position, go.transform.lossyScale, node.Type, node.SourceName, node.Level));
                    }
                    else if (ele is Edge edge)
                    {
                        deletedElements.Add(new RestoreEdgeElement(edge.ID, edge.Source.ID, edge.Target.ID, edge.Type));
                    }
                });
                deletedNodeTypes = deletedNodeTypes.Concat(deletedNTypes)
                                .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
            }

            // We are done.
            CurrentState = IReversibleAction.Progress.Completed;
            AudioManagerImpl.EnqueueSoundEffect(IAudioManager.SoundEffect.DropSound, true);

            // Show notification for deleted elements after fade animation completes
            if (deletedGameObjects.Count > 0)
            {
                // Last character of namesOfExplicitlyDeletedElements is a blank. We remove it.
                namesOfExplicitlyDeletedElements.Length--;
                ShowDeletionNotificationAsync
                    (DeletionSummary(namesOfExplicitlyDeletedElements,
                                     numberOfExplicitlyDeletedNodes,
                                     numberOfExplicitlyDeletedEdges,
                                     deletedGameObjects)).Forget();
            }

            return true;

            // Returns the graph element for go, either a Node or an Edge.
            // If go does not represent a graph element, null is returned.
            static GraphElement GetGraphElement(GameObject go)
            {
                if (go.TryGetNode(out Node node))
                {
                    return node;
                }
                else if (go.TryGetEdge(out Edge edge))
                {
                    return edge;
                }
                return null;
            }

            /// <summary>
            /// Returns the <see cref="Node.SourceName"/> if different from null
            /// or otherwise <see cref="Node.ID"/> for <paramref name="gameNode"/>.
            /// If <paramref name="gameNode"/> is null or not a node, the empty string
            /// is returned.
            /// </summary>
            /// <param name="gameNode">The game node from which to retrieve a
            /// human-readable name.</param>
            /// <returns>Human-readable name.</returns>
            static string NodeDisplayName(GameObject gameNode)
            {
                if (gameNode == null)
                {
                    return string.Empty;
                }

                if (gameNode.TryGetNode(out Node node))
                {
                    string sourceName = node.SourceName;
                    if (!string.IsNullOrWhiteSpace(sourceName))
                    {
                        return node.SourceName;
                    }
                    return node.ID;
                }
                return string.Empty;
            }

            /// <summary>
            /// Returns the <see cref="Node.SourceName"/> if different from null
            /// or otherwise <see cref="Node.ID"/> for <paramref name="gameEdge"/>.
            /// If <paramref name="gameEdge"/> is null or not a node, the empty string
            /// is returned.
            /// </summary>
            /// <param name="gameEdge">The game edge from which to retrieve a
            /// human-readable name.</param>
            /// <returns>Human-readable name.</returns>
            static string EdgeDisplayName(GameObject gameEdge)
            {
                if (gameEdge == null)
                {
                    return string.Empty;
                }

                if (gameEdge.TryGetEdge(out Edge edge))
                {
                    return edge.ToShortString();
                }
                return string.Empty;
            }

            static string DeletionSummary(StringBuilder namesOfExplicitlyDeletedNodes,
                                          int numberOfExplicitlyDeletedNodes,
                                          int numberOfExplicitlyDeletedEdges,
                                          ISet<GameObject> deletedGameObjects)
            {
                int implicityDeleted = deletedGameObjects.Count - (numberOfExplicitlyDeletedNodes + numberOfExplicitlyDeletedEdges);
                return $"Deleted elements: {namesOfExplicitlyDeletedNodes}.\nIn addition, {implicityDeleted} graph elements were deleted implicitly.";
            }
        }

        /// <summary>
        /// Shows the deletion notification after waiting for the fade animation to complete.
        /// The total animation time is calculated from <see cref="GameObjectFader"/> constants.
        /// </summary>
        /// <param name="message">The message about the deleted elements to display in the notification.</param>
        private static async UniTaskVoid ShowDeletionNotificationAsync(string message)
        {
            // Blink animation: 2 * NumberOfColorCycles * BlinkTime
            float totalAnimationTime = 2 * GameObjectFader.NumberOfColorCycles * GameObjectFader.BlinkTime
                                     + GameObjectFader.FadeTime;
            int delayMs = (int)(totalAnimationTime * 1000);
            await UniTask.Delay(delayMs);
            ShowNotification.Info("Deleted Successfully", $"{message} Press Ctrl+Z to undo.", log: false);
        }

        /// <summary>
        /// Used to execute the <see cref="DeleteAction"> from the context menu.
        /// It sets the object to be deleted and ensures that the <see cref="Update"/> method
        /// performs the execution via context menu.
        /// </summary>
        /// <param name="toDelete">The object to be deleted.</param>
        public void ContextMenuExecution(GameObject toDelete)
        {
            ContextMenuExecution(new List<GameObject> { toDelete });
        }

        /// <summary>
        /// Used to execute the <see cref="DeleteAction"/> from the multiselection context menu.
        /// It sets the objects to be deleted and ensures that the <see cref="Update"/> method
        /// performs the execution via context menu.
        /// </summary>
        /// <param name="toDelete">The objects to be deleted.</param>
        public void ContextMenuExecution(IEnumerable<GameObject> toDelete)
        {
            ExecuteViaContextMenu = true;
            hitGraphElements = toDelete.ToList();
            hitGraphElementIDs = toDelete.Select(x => x.name).ToList();
        }

        /// <summary>
        /// Undoes this <see cref="DeleteAction">.
        /// </summary>
        public override void Undo()
        {
            base.Undo();
            /// First, try to find the corresponding <see cref="GameObject"/>s if the references in the set are null.
            if (deletedGameObjects.All(go => go == null))
            {
                deletedGameObjects.Clear();
                deletedGameObjects.UnionWith(deletedElements.Select(ele => GraphElementIDMap.Find(ele.ID)));
            }
            /// Revive the objects.
            if (deletedGameObjects.All(go => go != null))
            {
                GameElementDeleter.Revive(deletedGameObjects, deletedNodeTypes);
                new ReviveNetAction((from go in deletedGameObjects select go.name).ToList(), deletedNodeTypes).Execute();
            }
            else
            /// Occurs if the corresponding <see cref="GameObject"/>s cannot be found. This typically happens after a redraw.
            {
                GameElementDeleter.Restore(deletedElements, deletedNodeTypes);
                new RestoreNetAction(deletedElements, deletedNodeTypes).Execute();
            }
        }

        /// <summary>
        /// Redoes this <see cref="DeleteAction">.
        /// </summary>
        public override void Redo()
        {
            base.Redo();
            if (hitGraphElements.All(go => go == null))
            {
                hitGraphElements = hitGraphElementIDs.Select(go => GraphElementIDMap.Find(go)).ToList();
            }
            foreach (GameObject go in hitGraphElements)
            {
                if (go.IsRoot())
                {
                    continue;
                }
#pragma warning disable VSTHRD110
                new DeleteNetAction(go.name, removeNodeTypes).Execute();
                GameElementDeleter.Delete(go, removeNodeTypes);
#pragma warning restore VSTHRD110
            }
        }

        /// <summary>
        /// Returns all IDs of gameObjects manipulated by this action.
        /// </summary>
        /// <returns>All IDs of gameObjects manipulated by this action.</returns>
        public override HashSet<string> GetChangedObjects()
        {
            if (deletedElements == null)
            {
                return new HashSet<string>();
            }
            else
            {
                return new HashSet<string>(deletedElements.Select(ele => ele.ID));
            }
        }
    }
}
