using SEE.Audio;
using SEE.Components.GraphElements;
using SEE.Controls.Interactables;
using SEE.Controls.KeyActions;
using SEE.Controls.Modifiers;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Graphs.Reflexion;
using SEE.Net.Actions.GraphElement;
using SEE.ReversibleActionHistory;
using SEE.SceneManipulation;
using SEE.Tools.OpenTelemetry;
using SEE.UI.Notification;
using SEE.UserSettings;
using SEE.Utils;
using SEE.XR;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// An action to grab, move, and drop nodes.
    /// </summary>
    internal class MoveAction : AbstractPlayerAction
    {
        /// <summary>
        /// The currently grabbed object if any.
        /// </summary>
        private GrabbedObject grabbedObject;

        /// <summary>
        /// The object to move which was selected via context menu.
        /// </summary>
        private GameObject contextMenuGameNodeToMove;

        /// <summary>
        /// The offset of the cursor to the pivot of <see cref="GrabbedGameObject"/>.
        /// </summary>
        private Vector3 cursorOffset = Vector3.zero;

        /// <summary>
        /// The desktop mouse position at pickup until the first cursor movement occurs.
        /// Null if movement has started or the action is not controlled by the desktop mouse.
        /// </summary>
        private Vector2? mousePositionAtPickup;

        /// <summary>
        /// True if an interrupted movement could not take back its grab when it was
        /// resumed because another player has grabbed the node in the meantime.
        /// Such a movement is finished by the next <see cref="Update"/> instead of
        /// dragging a node held by someone else.
        /// </summary>
        private bool grabTakenByOtherPlayer;

        #region ReversibleAction
        /// <summary>
        /// This is true if the user is dragging an object.
        /// We use this in VR to activate/deactivate this action.
        /// </summary>
        private bool activeAction;

        /// <summary>
        /// Returns a new instance of <see cref="MoveAction"/>.
        /// </summary>
        /// <returns>New instance of <see cref="MoveAction"/>.</returns>
        internal static IReversibleAction CreateReversibleAction() => new MoveAction();

        /// <summary>
        /// Returns a new instance of <see cref="MoveAction"/>.
        /// </summary>
        /// <returns>New instance.</returns>
        public override IReversibleAction NewInstance() => new MoveAction();

        /// <summary>
        /// Returns the set of IDs of all game objects changed by this action.
        /// <see cref="IReversibleAction.GetChangedObjects"/>
        /// </summary>
        /// <returns>Returns the ID of the moved object if the action has an effect; otherwise
        /// the empty set.</returns>
        public override HashSet<string> GetChangedObjects()
        {
            return CurrentState != IReversibleAction.Progress.NoEffect && !string.IsNullOrEmpty(grabbedObject.Name)
                ? new HashSet<string> { grabbedObject.Name }
                : new HashSet<string>();
        }

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of this action.
        /// </summary>
        /// <returns><see cref="ActionStateType.Move"/>.</returns>
        public override ActionStateType GetActionStateType()
        {
            return ActionStateTypes.Move;
        }

        /// <summary>
        /// Reacts to the user interactions. An object can be grabbed and moved
        /// around. If it is put onto another node, it will be re-parented onto this
        /// node. If we are operating in a <see cref="SEEReflexionCity"/>, re-parenting
        /// may be a mapping of an implementation node onto an architecture node
        /// or a hierarchical re-parenting. If we are operating in a different kind
        /// of city, re-parenting is always hierarchically interpreted. A hierarchical
        /// re-parenting means that the moved node becomes a child of the target node
        /// both in the game-node hierarchy as well as in the underlying graph.
        /// Actual movement changes invalidate Redo, including after resumption.
        /// On desktop, the first movement step requires a change of the mouse position after pickup.
        /// <seealso cref="IReversibleAction.Update"/>.
        /// </summary>
        /// <returns>True if completed.</returns>
        public override bool Update()
        {
            // Another player has grabbed the node while this action was stopped.
            // The node now belongs to that player and must not be touched.
            if (grabTakenByOtherPlayer)
            {
                grabTakenByOtherPlayer = false;
                return AbandonMovement();
            }
            // The grabbed game object was destroyed in the meantime, e.g., by a redraw
            // of the city. The graph node may still have the parent it was given by this
            // movement, so the movement must not be discarded. It is finished once the
            // game objects have been re-created; until then, its memento is preserved.
            if (grabbedObject.IsGrabbed && grabbedObject.GrabbedGameNode == null)
            {
                if (CurrentState == IReversibleAction.Progress.NoEffect)
                {
                    // Nothing to preserve.
                    return FinishMovement();
                }
                if (!grabbedObject.ResolveAfterRedraw())
                {
                    return false;
                }
                return FinishMovement();
            }

            if (Raycasting.IsMouseOverGUI())
            {
                return false;
            }

            bool movementRequested = SEEInput.MoveObject();

            // Grab object
            if (!grabbedObject.IsGrabbed)
            {
                if ((SEEInput.MoveObjectInitiated() || (XRSEEActions.Selected && !activeAction))
                    && !ExecuteViaContextMenu)
                {
                    // Very first initiation of the movement.
                    if (Raycasting.RaycastInteractableObject(out RaycastHit raycastHit, out InteractableObject io)
                        != HitGraphElement.Node)
                    {
                        return false;
                    }
                    cursorOffset = raycastHit.point - io.gameObject.transform.position;

                    // An object to be grabbed must be representing a node that is not the root.
                    if (io.gameObject.TryGetNode(out Node node) && !node.IsRoot()
                        && !node.IsArchitectureOrImplementationRoot())
                    {
                        BeginMovement(io.gameObject);
                        AudioManagerImpl.EnqueueSoundEffect(IAudioManager.SoundEffect.PickupSound, io.gameObject, true);
                    }
                    else
                    {
                        XRSEEActions.Selected = false;
                        return false;
                    }
                }
                else if (ExecuteViaContextMenu && (UserSetting.IsVR || !SEEInput.LeftMouseInteraction()))
                {
                    // User starts dragging object selected via context menu.
                    // Override the initial cursorOffset based on new mouse position to reduce jump
                    if (contextMenuGameNodeToMove.TryGetNodeRef(out NodeRef nodeRef)
                        && Raycasting.RaycastLowestNode(out RaycastHit? targetObjectHit, out Node _, nodeRef))
                    {
                        // Calculate position on object and close to the cursor
                        Vector3 objectSize = contextMenuGameNodeToMove.WorldSpaceSize();
                        Vector3 objectPosition = contextMenuGameNodeToMove.transform.position;
                        Vector3 anchorPosition = targetObjectHit.Value.point;
                        anchorPosition.x = Mathf.Clamp(anchorPosition.x,
                            objectPosition.x - 0.5f * objectSize.x,
                            objectPosition.x + 0.5f * objectSize.x);
                        anchorPosition.z = Mathf.Clamp(anchorPosition.z,
                            objectPosition.z - 0.5f * objectSize.z,
                            objectPosition.z + 0.5f * objectSize.z);
                        cursorOffset = anchorPosition - objectPosition;
                    }
                    BeginMovement(contextMenuGameNodeToMove);
                }
            }
            // Drag grabbed object
            else if (((UserSetting.IsDesktop
                       && (ExecuteViaContextMenu ? !SEEInput.LeftMouseInteraction() : movementRequested))
                      || (UserSetting.IsVR && !XRSEEActions.Selected)) && activeAction)
            {
                if (UserSetting.IsDesktop && !HasMovementInput(Input.mousePosition))
                {
                    return false;
                }

                Raycasting.RaycastLowestNode(out RaycastHit? targetObjectHit, out Node _, grabbedObject.Node, false);
                if (targetObjectHit.HasValue)
                {
                    GameObject newTarget = targetObjectHit.Value.transform.gameObject;
                    Transform movedTransform = grabbedObject.GrabbedGameNode.transform;
                    Vector3 previousPosition = movedTransform.position;
                    Transform previousParent = movedTransform.parent;
                    grabbedObject.MoveToTarget(newTarget, targetObjectHit.Value.point - cursorOffset);
                    // The grabbed node is not yet at its final destination. The user is still moving
                    // it. We will run a what-if reflexion analysis to give immediate feedback on the
                    // consequences if the user were putting the grabbed node onto the node the user
                    // is currently aiming at.
                    grabbedObject.Reparent(newTarget, true);
                    grabbedObject.NewParentID = newTarget.name;
                    ReportMovement(previousPosition, previousParent);
                }
            }
            // End dragging
            else
            {
                return FinishMovement();
            }
            return false;
        }

        /// <summary>
        /// Grabs the node without recording a movement effect.
        /// On desktop, the first movement step waits for a change of the mouse position.
        /// </summary>
        /// <param name="gameObject">The valid non-root game node to be grabbed.</param>
        private void BeginMovement(GameObject gameObject)
        {
            mousePositionAtPickup = UserSetting.IsDesktop ? (Vector2)Input.mousePosition : (Vector2?)null;
            XRSEEActions.Selected = false;
            activeAction = true;
            grabbedObject.Grab(gameObject);
        }

        /// <summary>
        /// Allows desktop movement once the mouse has moved since pickup.
        /// After the first cursor movement, subsequent movement steps are no longer restricted.
        /// </summary>
        /// <param name="mousePosition">The current mouse position in screen coordinates.</param>
        /// <returns>True if the movement step may be performed; false if the mouse has not moved yet.</returns>
        private bool HasMovementInput(Vector2 mousePosition)
        {
            if (!mousePositionAtPickup.HasValue)
            {
                return true;
            }
            if (mousePositionAtPickup.Value.Equals(mousePosition))
            {
                return false;
            }

            mousePositionAtPickup = null;
            return true;
        }

        /// <summary>
        /// Finishes the current movement and records whether a changed placement remains.
        /// Signals context-menu cancellation if no effect remains.
        /// </summary>
        /// <returns>True if the movement has completed with an effect; false otherwise.</returns>
        private bool FinishMovement()
        {
            if (grabbedObject.GrabbedGameNode != null)
            {
                AudioManagerImpl.EnqueueSoundEffect(IAudioManager.SoundEffect.DropSound,
                    grabbedObject.GrabbedGameNode, true);
            }
            activeAction = false;
            ExecuteViaContextMenu = false;
            XRSEEActions.Selected = false;
            bool wasMoved = grabbedObject.UnGrab();
            // Action is finished.
            CurrentState = wasMoved ? IReversibleAction.Progress.Completed : IReversibleAction.Progress.NoEffect;
            if (wasMoved && grabbedObject.GrabbedGameNode != null)
            {
                TracingHelperService.Instance?.TrackMoveAction(grabbedObject.GrabbedGameNode,
                    grabbedObject.GrabbedGameNode.transform.position, grabbedObject.NewParent);
            }
            else if (WasExecutedViaContextMenu)
            {
                IsCanceled = true;
            }

            return wasMoved;
        }

        /// <summary>
        /// Ends an interrupted movement whose node has been grabbed by another player
        /// in the meantime. Unlike <see cref="FinishMovement"/>, the live node is neither
        /// validated nor changed, because its placement is now controlled by the other
        /// player. Only the local interaction is released. The last placement recorded
        /// by this action before it was stopped is kept as the result of the movement
        /// and serves as the destination for <see cref="Redo"/>.
        /// </summary>
        /// <returns>True if the movement had an effect before it was stopped and is
        /// thus completed; false otherwise.</returns>
        private bool AbandonMovement()
        {
            activeAction = false;
            ExecuteViaContextMenu = false;
            XRSEEActions.Selected = false;
            grabbedObject.AbandonGrab();
            if (CurrentState == IReversibleAction.Progress.InProgress)
            {
                CurrentState = IReversibleAction.Progress.Completed;
                return true;
            }
            CurrentState = IReversibleAction.Progress.NoEffect;
            if (WasExecutedViaContextMenu)
            {
                IsCanceled = true;
            }
            return false;
        }

        /// <summary>
        /// Reports a new movement effect after the node has been moved and reparented.
        /// Redo is invalidated even if the action was already in progress before this movement.
        /// </summary>
        /// <param name="previousPosition">The node's world-space position before this movement.</param>
        /// <param name="previousParent">The node's game-object parent before this movement.</param>
        private void ReportMovement(Vector3 previousPosition, Transform previousParent)
        {
            Transform movedTransform = grabbedObject.GrabbedGameNode.transform;
            if (movedTransform.position == previousPosition && movedTransform.parent == previousParent)
            {
                return;
            }

            CurrentState = IReversibleAction.Progress.InProgress;
            GlobalActionHistory.InvalidateRedoHistory(this);
            if (!grabbedObject.HasEffect())
            {
                CurrentState = IReversibleAction.Progress.NoEffect;
            }
        }

        /// <summary>
        /// Stops this action and releases an unchanged grabbed object before the action can be discarded.
        /// An action with an effect retains its state so that it can be resumed, but its grab is
        /// no longer shown to this or other players while the action is stopped.
        /// </summary>
        public override void Stop()
        {
            base.Stop();
            if (grabbedObject.IsGrabbed)
            {
                if (CurrentState == IReversibleAction.Progress.NoEffect)
                {
                    grabbedObject.ReleaseGrab();
                    activeAction = false;
                    ExecuteViaContextMenu = false;
                    XRSEEActions.Selected = false;
                }
                else
                {
                    grabbedObject.HideGrab();
                }
            }
        }

        /// <summary>
        /// Resumes an interrupted movement by showing its grab again for this and
        /// other players. This reverses <see cref="GrabbedObject.HideGrab"/> called by
        /// <see cref="Stop"/>. Unlike <see cref="GrabbedObject.Grab"/>, the original
        /// placement memorized for <see cref="Undo"/> is kept.
        /// If another player has grabbed the node in the meantime, the movement is
        /// finished by the next <see cref="Update"/> (see <see cref="grabTakenByOtherPlayer"/>).
        /// </summary>
        public override void Start()
        {
            base.Start();
            grabTakenByOtherPlayer = grabbedObject.IsGrabbed && !grabbedObject.ShowGrab();
        }

        /// <summary>
        /// <see cref="IReversibleAction.Undo"/>.
        /// Releases the grabbed node if the move was interrupted before placement.
        /// </summary>
        public override void Undo()
        {
            base.Undo();
            grabbedObject.Undo();
            if (grabbedObject.IsGrabbed)
            {
                grabbedObject.ReleaseGrab();
                activeAction = false;
                ExecuteViaContextMenu = false;
                XRSEEActions.Selected = false;
            }
        }

        /// <summary>
        /// <see cref="IReversibleAction.Redo"/>.
        /// </summary>
        public override void Redo()
        {
            base.Redo();
            grabbedObject.Redo();
        }

        #endregion ReversibleAction

        /// <summary>
        /// Used to execute the <see cref="MoveAction"/> from the context menu.
        /// It ensures that the <see cref="Update"/> method performs the execution via context menu for
        /// the selected game object <paramref name="objToMove"/>.
        /// </summary>
        /// <param name="objToMove">The object to be moved.</param>
        /// <param name="raycastHitPosition">The hit position of the object.</param>
        public void ContextMenuExecution(GameObject objToMove, Vector3 raycastHitPosition)
        {
            ExecuteViaContextMenu = true;
            cursorOffset = raycastHitPosition - objToMove.transform.position;
            contextMenuGameNodeToMove = objToMove;
        }

        /// <summary>
        /// Data structure to manage the game object that was grabbed.
        /// Provides also the necessary capability for Undo/Redo.
        /// </summary>
        private struct GrabbedObject
        {
            /// <summary>
            /// The game node that is currently grabbed.
            /// </summary>
            public GameObject GrabbedGameNode
            {
                get;
                private set;
            }

            /// <summary>
            /// The ID of the grabbed game object.
            /// Required for undoing after a redraw.
            /// </summary>
            private string grabbedObjID;

            /// <summary>
            /// Whether an object has been grabbed.
            /// </summary>
            /// <returns>True if an object has been grabbed.</returns>
            /// <remarks>The default value for bool is false, which is exactly
            /// what we need.</remarks>
            internal bool IsGrabbed { private set; get; }

            /// <summary>
            /// Whether the grab of this player is currently shown via
            /// <see cref="InteractableObject.SetGrab"/>. It is hidden while the
            /// move action is stopped (see <see cref="HideGrab"/>).
            /// </summary>
            private bool grabShown;

            /// <summary>
            /// Whether the game objects referenced by this grab were re-created by a
            /// redraw while the node was grabbed (see <see cref="ResolveAfterRedraw"/>).
            /// </summary>
            private bool redrawn;

            /// <summary>
            /// The name of the grabbed object if any was grabbed; otherwise the empty string.
            /// The identifier is retained even after a redraw.
            /// </summary>
            internal readonly string Name => grabbedObjID ?? string.Empty;

            /// <summary>
            /// The node reference associated with the grabbed object. May be null if no
            /// node is associated with the grabbed object.
            /// </summary>
            public readonly NodeRef Node => GrabbedGameNode.TryGetNodeRef(out NodeRef result) ? result : null;

            /// <summary>
            /// Memorizes the new parent of <see cref="grabbedObject"/> after it was moved.
            /// Can be the original parent. Relevant for <see cref="Redo"/>.
            /// </summary>
            internal GameObject NewParent { private set; get; }

            /// <summary>
            /// The new parent id of <see cref="grabbedObject"/> after it was grabbed.
            /// Required for undoing after a redraw.
            /// </summary>
            public string NewParentID;

            /// <summary>
            /// The original parent of <see cref="grabbedObject"/> before it was grabbed.
            /// </summary>
            private Transform originalParent;

            /// <summary>
            /// The original parent id of <see cref="grabbedObject"/>.
            /// Required for undoing after a redraw.
            /// </summary>
            private string originalParentID;

            /// <summary>
            /// The original position of <see cref="grabbedObject"/> when it was grabbed.
            /// Required to return it to its original position when the action is undone.
            /// </summary>
            private Vector3 originalWorldPosition;

            /// <summary>
            /// The current position of <see cref="GameObject"/> in world space. More precisely, the
            /// position that was last set via <see cref="MoveTo(Vector3)"/>.
            /// </summary>
            private Vector3 currentPositionOfGrabbedObject;

            /// <summary>
            /// Whether the currently grabbed node is contained in a <see cref="SEEReflexionCity"/>.
            /// This needs to be known to interpret the re-parenting of a node properly.
            /// </summary>
            private bool withinReflexionCity;

            /// <summary>
            /// Grabs the given <paramref name="gameObject"/>.
            /// </summary>
            /// <param name="gameObject">Object to be grabbed.</param>
            /// <exception cref="ArgumentNullException">Thrown if <paramref name="gameObject"/> is null.</exception>
            public void Grab(GameObject gameObject)
            {
                if (gameObject != null)
                {
                    GrabbedGameNode = gameObject;
                    grabbedObjID = gameObject.name;
                    if (UserSetting.IsVR)
                    {
                        originalParent = XRSEEActions.OldParent;
                    }
                    else
                    {
                        originalParent = gameObject.transform.parent;
                    }
                    originalParentID = originalParent.name;
                    originalWorldPosition = gameObject.transform.position;
                    currentPositionOfGrabbedObject = originalWorldPosition;
                    NewParent = null;
                    NewParentID = null;
                    redrawn = false;
                    IsGrabbed = true;
                    if (gameObject.TryGetComponent(out InteractableObject interactableObject))
                    {
                        interactableObject.SetGrab(grab: true, isInitiator: true);
                    }
                    grabShown = true;

                    // We need to know whether we are in a reflexion city in order to
                    // interpret the re-parenting of a node properly.
                    withinReflexionCity = gameObject.ContainingCity<SEEReflexionCity>() != null;

                    if (withinReflexionCity)
                    {
                        // Beginning to drag to, e.g., create a new mapping should lead to a new version,
                        // because then changes will be highlighted relative to the state before moving.
                        NewVersion(gameObject);
                    }
                }
                else
                {
                    throw new ArgumentNullException(nameof(gameObject));
                }
            }

            /// <summary>
            /// Checks whether the grabbed node differs from its original placement.
            /// </summary>
            /// <returns>True if the node's position or actual parent differs from its original state.</returns>
            internal readonly bool HasEffect()
            {
                return GrabbedGameNode != null
                    && (GrabbedGameNode.transform.position != originalWorldPosition
                        || GrabbedGameNode.transform.parent != originalParent);
            }

            /// <summary>
            /// Ends the move action by making the new position final.
            /// <para>
            /// The grabbed object will be reset to its original position if placement at the current
            /// position is not possible.
            /// </para>
            /// </summary>
            /// <returns>True if a changed placement remains; false if unchanged or reset.</returns>
            public bool UnGrab()
            {
                if (!IsGrabbed)
                {
                    return false;
                }

                bool wasMoved = HasEffect();
                // After a redraw, the node has been placed by the layout, which is
                // not to be validated against the placement rules for dragging.
                if (NewParent != null && GrabbedGameNode != null && !redrawn && !CanBePlaced())
                {
                    // Node does not fit, resetting…
                    UnReparent();
                    XRSEEActions.OldParent = null;
                    wasMoved = false;
                }

                if (wasMoved)
                {
                    currentPositionOfGrabbedObject = GrabbedGameNode.transform.position;
                    NewParent = GrabbedGameNode.transform.parent.gameObject;
                    NewParentID = NewParent.name;
                }

                ReleaseGrab();
                // Note: We do not set grabbedObject to null because we may need its
                // value later for Undo/Redo.

                return wasMoved;
            }

            /// <summary>
            /// Releases the grabbed node and removes the interaction highlights without changing its placement.
            /// </summary>
            public void ReleaseGrab()
            {
                if (!IsGrabbed)
                {
                    return;
                }

                HideGrab();
                IsGrabbed = false;
            }

            /// <summary>
            /// Removes the visible effects of the grab for this and other players:
            /// the target highlighting, the grab state, and the label.
            /// Unlike <see cref="ReleaseGrab"/>, the object remains grabbed, so that
            /// an interrupted movement can be finished when the move action is resumed.
            /// </summary>
            public void HideGrab()
            {
                UnHighlightTarget();
                if (GrabbedGameNode != null)
                {
                    // If the grab is already hidden, the node may have been grabbed by
                    // another player in the meantime, whose grab must not be released.
                    if (grabShown && GrabbedGameNode.TryGetComponent(out InteractableObject interactableObject))
                    {
                        interactableObject.SetGrab(grab: false, isInitiator: true);
                    }
                    ShowLabel.Off(GrabbedGameNode);
                }
                grabShown = false;
            }

            /// <summary>
            /// Resolves the game objects of the grabbed node, its original parent, and its
            /// new parent by their retained IDs after they were destroyed and re-created
            /// by a redraw.
            /// </summary>
            /// <returns>False if the grabbed node or its original parent does not exist
            /// (yet), for instance, because the redraw is still in progress; true if
            /// all references could be resolved.</returns>
            internal bool ResolveAfterRedraw()
            {
                GameObject node = GrabbedGameNode != null ? GrabbedGameNode : GraphElementIDMap.Find(grabbedObjID);
                if (node == null)
                {
                    return false;
                }
                if (originalParent == null)
                {
                    GameObject parent = GraphElementIDMap.Find(originalParentID);
                    if (parent == null)
                    {
                        return false;
                    }
                    originalParent = parent.transform;
                }
                GrabbedGameNode = node;
                if (NewParent == null && !string.IsNullOrEmpty(NewParentID))
                {
                    NewParent = GraphElementIDMap.Find(NewParentID);
                }
                // The grab was shown on the destroyed game object, not on the re-created one.
                grabShown = false;
                redrawn = true;
                return true;
            }

            /// <summary>
            /// Gives up the grab locally without touching <see cref="GrabbedGameNode"/>,
            /// because another player has grabbed it in the meantime.
            /// The placement recorded so far (<see cref="currentPositionOfGrabbedObject"/>
            /// and <see cref="NewParent"/>) is kept for <see cref="Undo"/> and <see cref="Redo"/>.
            /// </summary>
            public void AbandonGrab()
            {
                UnHighlightTarget();
                grabShown = false;
                IsGrabbed = false;
            }

            /// <summary>
            /// Shows the grab hidden by <see cref="HideGrab"/> again for this and other
            /// players, without changing the placement memorized by <see cref="Grab"/>.
            /// Does nothing if the grab is shown already or the node no longer exists.
            /// </summary>
            /// <returns>False if the grab could not be shown because another player
            /// has grabbed the node in the meantime; otherwise true.</returns>
            public bool ShowGrab()
            {
                if (grabShown || GrabbedGameNode == null)
                {
                    return true;
                }
                if (GrabbedGameNode.TryGetComponent(out InteractableObject interactableObject))
                {
                    if (interactableObject.IsGrabbed)
                    {
                        return false;
                    }
                    interactableObject.SetGrab(grab: true, isInitiator: true);
                }
                grabShown = true;
                return true;
            }

            /// <summary>
            /// Checks if <see cref="grabbedObject"/> can be placed.
            /// <para>
            /// It can be placed if:
            /// <list type="bullet">
            /// <item><description><see cref="grabbedObject"/> fits in the 2D area of <see cref="NewParent"/>, and</description></item>
            /// <item><description><see cref="grabbedObject"/> does not overlap with its new siblings in <see cref="NewParent"/></description></item>
            /// </list>
            /// </para>
            /// </summary>
            /// <returns>True if <see cref="grabbedObject"/> can be placed.</returns>
            public readonly bool CanBePlaced()
            {
                Bounds2D parentBounds = new(NewParent);
                Bounds2D grabbedBounds = new(GrabbedGameNode);
                bool portalCheckPassed = true;

                if (Portal.GetPortal(GrabbedGameNode, out Vector2 leftFront, out Vector2 rightBack))
                {
                    Bounds2D portalBounds = Bounds2D.FromPortal(leftFront, rightBack);
                    portalCheckPassed = portalBounds.Contains(grabbedBounds);
                }

                return parentBounds.Contains(grabbedBounds)
                        && portalCheckPassed
                        && !OverlapsWithSiblings(GrabbedGameNode);
            }

            /// <summary>
            /// Checks if <paramref name="gameObject"/> overlaps with any other active direct child node of its parent.
            /// <para>
            /// Overlap is checked based on the <see cref="Collider"/> components. Objects with no <see cref="Collider"/>
            /// component and inactive nodes are ignored.
            /// </para>
            /// </summary>
            /// <remarks>
            /// The <paramref name="gameObject"/> must be a node, i.e., coantain a NodeRef component.
            /// </remarks>
            /// <param name="gameObject">The game object whose operator to retrieve.</param>
            /// <returns>False if <paramref name="gameObject"/> does not have a <see cref="Collider"/> component,
            /// or does not overlap with its siblings.</returns>
            /// <exception cref="InvalidOperationException">
            /// Thrown when the object the method is called on is not a node, i.e., has no <see cref="NodeRef"/>
            /// component.
            /// </exception>
            private static bool OverlapsWithSiblings(GameObject gameObject)
            {
                if (!gameObject.HasNodeRef())
                {
                    throw new InvalidOperationException("GameObject must be a node!");
                }
                if (!gameObject.TryGetComponent(out Collider collider))
                {
                    return false;
                }
                foreach (Transform sibling in gameObject.transform.parent)
                {
                    if (sibling.gameObject == gameObject || !sibling.gameObject.IsNodeAndActiveSelf()
                        || !sibling.gameObject.TryGetComponent(out Collider siblingCollider))
                    {
                        continue;
                    }

                    if (collider.bounds.Intersects(siblingCollider.bounds))
                    {
                        return true;
                    }
                }
                return false;
            }

            /// <summary>
            /// Returns the grabbed object to its original position when it was grabbed.
            /// This method will be called for Undo.
            /// </summary>
            private readonly void MoveToOrigin()
            {
                if (GrabbedGameNode == null)
                {
                    return;
                }
                MoveTo(GrabbedGameNode, originalWorldPosition);
            }

            /// <summary>
            /// Returns the grabbed object to its last position before it was returned
            /// to its origin via <see cref="MoveToOrigin"/>.
            /// This method will be called for Redo.
            /// </summary>
            private readonly void MoveToNewPosition()
            {
                if (GrabbedGameNode == null)
                {
                    return;
                }
                MoveTo(GrabbedGameNode, currentPositionOfGrabbedObject, 1);
            }

            /// <summary>
            /// Moves the grabbed game object onto <paramref name="targetGameObject"/> at the approximate position
            /// of <paramref name="targetPosition"/> in world space coordinates.
            /// The placement is immediate and without any animation.
            /// <para>
            /// The <paramref name="targetPosition"/> is adapted so that the grabbed node will appear on top of the
            /// <paramref name="targetGameObject"/>.
            /// </para><para>
            /// The <see cref="currentPositionOfGrabbedObject"/> will be updated to reflect the actual target
            /// world-space position after the move operation.
            /// </para><para>
            /// The <see cref="GrabbedGameNode"/> will NOT be reparented to the <paramref name="targetGameObject"/>.
            /// </para>
            /// </summary>
            /// <param name="targetGameObject">The game object to place the grabbed node on.</param>
            /// <param name="targetPosition">The world-space position where the grabbed node should be moved.</param>
            internal void MoveToTarget(GameObject targetGameObject, Vector3 targetPosition)
            {
                if (GrabbedGameNode == null)
                {
                    return;
                }
                currentPositionOfGrabbedObject = GameNodeMover.GetCoordinatesOn(GrabbedGameNode.WorldSpaceSize(),
                    targetPosition, targetGameObject);
                MoveTo(GrabbedGameNode, currentPositionOfGrabbedObject, 0);
            }

            #region HitColor

            /// <summary>
            /// The game node we have highlighted as a target of the move action.
            /// May be null if none has been marked.
            /// It is stored here because we need to remove the highlight later.
            /// </summary>
            private GameObject highlightedTarget;

            /// <summary>
            /// Highlights the current target, <see cref="NewParent"/>, visually and removes previous target highlight.
            /// </summary>
            private void HighlightTarget()
            {
                if (highlightedTarget == NewParent)
                {
                    return;
                }

                UnHighlightTarget();
                highlightedTarget = NewParent;

                // [Highlight Plus note] Important! If you change the hierarchy of your object
                // (change its parent or attach it to another object), you need to call effect.Refresh()
                // to make Highlight Plus update its internal data.
                Highlighter.SetHighlight(highlightedTarget, true);
                new HighlightNetAction(highlightedTarget.name, true).Execute();
            }

            /// <summary>
            /// Removes the highlight of <see cref="highlightedTarget"/> if not null.
            /// </summary>
            private void UnHighlightTarget()
            {
                if (highlightedTarget != null)
                {
                    Highlighter.SetHighlight(highlightedTarget, false);
                    new HighlightNetAction(highlightedTarget.name, false).Execute();
                    highlightedTarget = null;
                }
            }

            #endregion HitColor

            /// <summary>
            /// Restores the original state of the grabbed object just before it was grabbed.
            ///
            /// The new state of <see cref="grabbedObject"/> after this call is its inital
            /// state at the point in time when it was grabbed, i.e.
            /// <list type="number">
            /// <item><description>has its <see cref="originalWorldPosition"/></description></item>
            /// <item><description>has its <see cref="originalParent"/></description></item>
            /// <item><description>all side effects of re-parenting have been undone (e.g.,
            /// the parent of the graph node associated with <see cref="grabbedObject"/>
            /// is the graph node associated with <see cref="originalParent"/>;
            /// there may be additional side effects of re-parenting, however,
            /// triggered by the reflexion analysis; all of these are reverted).</description></item>
            /// </list>
            /// </summary>
            /// <remarks>
            /// Important note: Some of these changes do not come into effect immediately.
            /// They may be delayed by an animation.
            /// </remarks>
            internal void Undo()
            {
                if (originalParent == null)
                {
                    originalParent = GraphElementIDMap.Find(originalParentID).transform;
                }
                if (GrabbedGameNode == null)
                {
                    GrabbedGameNode = GraphElementIDMap.Find(grabbedObjID);
                }
                UnReparent();
            }

            /// <summary>
            /// Reverts <see cref="Undo"/>.
            ///
            /// <para>
            /// The new state of <see cref="GrabbedGameNode"/> after this call is its
            /// state at the point in time just before <see cref="Undo"/> was called, i.e.
            /// <list type="number">
            /// <item><description>is put on the roof of <see cref="NewParent"/> at the world-space position
            /// <see cref="currentPositionOfGrabbedObject"/></description></item>
            /// <item><description>has <see cref="NewParent"/> as its game-object parent</description></item>
            /// <item><description>all side effects of re-parenting are applied (e.g.,
            /// the parent of the graph node associated with <see cref="GrabbedGameNode"/>
            /// is the graph node associated with <see cref="NewParent"/>
            /// if both game nodes represent implementation entities; there may be other
            /// side effects of re-parenting, however, triggered by the reflexion analysis;
            /// all of these are in place).</description></item>
            /// </list>
            /// </para>
            /// <para>
            /// If the moved node or its new parent has been destroyed and recreated,
            /// its game-object reference is resolved using the retained ID before the
            /// movement is reapplied.
            /// </para>
            /// </summary>
            /// <remarks>
            /// Important note: Some of these changes do not come into effect immediately.
            /// They may be delayed by an animation.
            /// </remarks>
            /// <exception cref="KeyNotFoundException">
            /// Thrown if the moved node or its new parent cannot be found by its retained ID.
            /// </exception>
            internal void Redo()
            {
                if (GrabbedGameNode == null)
                {
                    GrabbedGameNode = GraphElementIDMap.Find(grabbedObjID, mustFindElement: true);
                }
                if (NewParent == null)
                {
                    NewParent = GraphElementIDMap.Find(NewParentID, mustFindElement: true);
                }
                MoveToNewPosition();
                if (NewParent != originalParent)
                {
                    Reparent(NewParent, false, true);
                }
            }

            /// <summary>
            /// Reparents the grabbed object to <paramref name="target"/>.
            /// <para>
            /// If the placement <paramref name="isProvisional"/>, the target node will be highlighted
            /// as well as the grabbed node. The color of the grabbed node's outline indicates if a
            /// placement is possible at the current position based available space on <paramref name="target"/>.
            /// </para><para>
            /// Also re-parents <see cref="grabbedObject"/> onto <paramref name="target"/> semantically.
            /// If <see cref="withinReflexionCity"/>, the exact semantics of the re-parenting
            /// is determined by <see cref="ReflexionMapper.SetParent"/>;
            /// otherwise by <see cref="GameNodeMover.SetParent"/>.
            /// </para>
            /// The <paramref name="grabbedObject"/> will be an immediate child of <paramref name="target"/> in the
            /// game-object hierarchy afterwards.
            /// </summary>
            /// <param name="target">The target node of the re-parenting, i.e., the new parent.</param>
            /// <param name="isProvisional">If true, the new target is considered temporary.</param>
            /// <param name="isUnOrRedo">If true, the method is executed as part of undo or redo.</param>
            internal void Reparent(GameObject target, bool isProvisional, bool isUnOrRedo = false)
            {
                // Note: If target is a descendant of the grabbed node something must be wrong with the raycast!
                bool targetChanged = NewParent != target;
                NewParent = isUnOrRedo ? NewParent : target; // continue working with target!

                if (isProvisional)
                {
                    HighlightTarget();
                    if (GrabbedGameNode.TryGetComponent(out Outline outline))
                    {
                        outline.OutlineColor = CanBePlaced() ? Color.green : Color.red;
                    }
                }

                if (!targetChanged && !isUnOrRedo)
                {
                    return;
                }

                // The mapping is only possible if we are in a reflexion city
                // and the mapping target is not the root of the graph.
                if (withinReflexionCity && !target.IsRoot())
                {
                    ReflexionMapperSetParent(GrabbedGameNode, target);
                }
                else
                {
                    GameNodeMoverSetParent(GrabbedGameNode, target);
                }
            }

            /// <summary>
            /// Reverts the parenting of the <see cref="grabbedObject"/>, i.e., unmarks the
            /// current target and restores original position of <see cref="grabbedObject"/>.
            /// If <see cref="withinReflexionCity"/>, its explicit architecture mapping will be
            /// removed; otherwise its <see cref="originalParent"/> will be restored.
            ///
            /// <para>
            /// This method is the reverse function of <see cref="Reparent(GameObject)"/>.
            /// </para>
            /// </summary>
            internal void UnReparent()
            {
                UnHighlightTarget();
                Reparent(originalParent.gameObject, false, true);
                RestoreOriginalAppearance();
            }

            #region Basic Scene Manipulators Propagated to all Clients

            /// <summary>
            /// Creates a new version in the underlying graph, marking the start of a new movement.
            /// </summary>
            /// <param name="grabbedObject">The moved object.</param>
            private static void NewVersion(GameObject grabbedObject)
            {
                GameNodeMover.NewMovementVersion(grabbedObject);
                new VersionNetAction(grabbedObject.name).Execute();
            }

            /// <summary>
            /// Moves the grabbed object to <paramref name="targetPosition"/> in world space.
            /// </summary>
            /// <param name="targetPosition">The world-space position the grabbed object should be moved to.</param>
            /// <param name="factor">The factor of the animation for moving the grabbed object.</param>
            /// <remarks>This is only a movement, not a change to any hierarchy.</remarks>
            private static void MoveTo(GameObject grabbedObject, Vector3 targetPosition, float factor = 1)
            {
                GameNodeMover.MoveTo(grabbedObject, targetPosition, factor);
                new MoveNetAction(grabbedObject.name, targetPosition, factor).Execute();
            }

            /// <summary>
            /// Runs <see cref="ReflexionMapper.SetParent"/> and propagates it to all clients.
            /// </summary>
            /// <param name="child">The child to be put on <paramref name="parent"/>.</param>
            /// <param name="parent">New parent of <paramref name="child"/>.</param>
            private static void ReflexionMapperSetParent(GameObject child, GameObject parent)
            {
                try
                {
                    ReflexionMapper.SetParent(child, parent);
                    new SetParentNetAction(child.name, parent.name, true).Execute();
                }
                catch (ArchitectureAnalysisException e)
                {
                    ShowNotification.Error("Reflexion Mapping",
                        $"Parenting {child.name} onto {parent.name} failed: {e.Message}");
                }
            }

            /// <summary>
            /// Runs <see cref="GameNodeMover.SetParent"/> and propagates it to all clients.
            ///
            /// <paramref name="child"/> will be an immediate child of <paramref name="parent"/>
            /// in the game-object hierarchy aftwards.
            /// </summary>
            /// <param name="child">The child to be put on <paramref name="parent"/>.</param>
            /// <param name="parent">New parent of <paramref name="child"/>.</param>
            private static void GameNodeMoverSetParent(GameObject child, GameObject parent)
            {
                try
                {
                    GameNodeMover.SetParent(child, parent);
                    new SetParentNetAction(child.name, parent.name, false).Execute();
                }
                catch (ArchitectureAnalysisException e)
                {
                    ShowNotification.Error("Re-parenting",
                        $"Parenting {child.name} onto {parent.name} failed: {e.Message}");
                }
            }

            #endregion Basic Scene Manipulators Propagated to all Clients

            /// <summary>
            /// Resets the marking of the target node and moves <see cref="grabbedObject"/>
            /// back to its <see cref="originalWorldPosition"/>.
            ///
            /// No changes are made to the game-node hierarchy or graph-node hierarchy.
            /// </summary>
            private void RestoreOriginalAppearance()
            {
                UnHighlightTarget();
                MoveToOrigin();
            }
        }
    }
}
