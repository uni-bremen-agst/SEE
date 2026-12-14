using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using SEE.Controls;
using SEE.Controls.Interactables;
using SEE.Factories;
using SEE.Game;
using SEE.Game.City;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.ReversibleActionHistory;
using SEE.UI;
using Unity.Netcode;
using UnityEngine.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Tests interrupted and completed resize steps using a real node, gizmo, operator, and action history.
    /// Resize events are raised directly to avoid timing-dependent mouse input; the network host is real.
    /// </summary>
    [TestFixture]
    internal sealed class TestResizeNodeIntegration : TestSEEGame
    {
        /// <summary>
        /// Flags used to access the private resize event backing fields and history state.
        /// </summary>
        private const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// The global action history used by production resize actions.
        /// </summary>
        private ActionHistory history;

        /// <summary>
        /// The undo stack whose previous contents must be restored.
        /// </summary>
        private Stack<IReversibleAction> undoStack;

        /// <summary>
        /// The redo stack whose previous contents must be restored.
        /// </summary>
        private Stack<IReversibleAction> redoStack;

        /// <summary>
        /// The global entries whose previous contents must be restored.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> globalEntries;

        /// <summary>
        /// The saved undo stack, ordered from top to bottom.
        /// </summary>
        private IReversibleAction[] savedUndoActions;

        /// <summary>
        /// The saved redo stack, ordered from top to bottom.
        /// </summary>
        private IReversibleAction[] savedRedoActions;

        /// <summary>
        /// The saved global history entries.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> savedGlobalEntries;

        /// <summary>
        /// The temporary city containing the test node.
        /// </summary>
        private GameObject cityObject;

        /// <summary>
        /// The node whose transform is changed by the tests.
        /// </summary>
        private GameObject nodeObject;

        /// <summary>
        /// The node's real selection component.
        /// </summary>
        private InteractableGraphElement interactable;

        /// <summary>
        /// The player menu that is paused to prevent its regular update from interfering with the tests.
        /// </summary>
        private PlayerMenu playerMenu;

        /// <summary>
        /// The menu's enabled state before the test.
        /// </summary>
        private bool savedMenuEnabled;

        /// <summary>
        /// The multi-selection setting before the test.
        /// </summary>
        private bool savedMultiSelectionAllowed;

        /// <summary>
        /// Creates a real node in an isolated city after the network host and its local player are ready.
        /// Saves the shared history and prevents regular menu updates during the test.
        /// </summary>
        /// <returns>An enumerator waiting for network initialization and test node creation.</returns>
        [UnitySetUp]
        public IEnumerator SetUpResize()
        {
            savedMultiSelectionAllowed = InteractableObject.MultiSelectionAllowed;
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null, Is.True, "There is no NetworkManager.");
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (manager.LocalClient.PlayerObject == null || Network.ActionNetworkInst == null
                       || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }

            Assert.That(manager.IsHost && manager.IsListening && !manager.ShutdownInProgress, Is.True,
                        "The host is not ready.");
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1), "The test requires an isolated host.");
            NetworkObject player = manager.LocalClient.PlayerObject;
            Assert.That(player != null && player.IsSpawned, Is.True, "The local player was not spawned.");
            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            Assert.That(actionNetwork != null && actionNetwork.IsSpawned, Is.True,
                        "The action network is not spawned.");
            Assert.That(actionNetwork.NetworkManager, Is.SameAs(manager));
            Assert.That(actionNetwork.gameObject.scene, Is.EqualTo(SceneManager.GetActiveScene()));

            playerMenu = UnityEngine.Object.FindAnyObjectByType<PlayerMenu>();
            if (playerMenu != null)
            {
                savedMenuEnabled = playerMenu.enabled;
                playerMenu.enabled = false;
            }

            FieldInfo historyField = typeof(GlobalActionHistory).GetField(
                "history", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(historyField, Is.Not.Null);
            history = (ActionHistory)historyField.GetValue(null);
            undoStack = GetHistoryStack("UndoHistory");
            redoStack = GetHistoryStack("RedoHistory");

            FieldInfo entriesField = typeof(ActionHistory).GetField("globalHistory", privateInstance);
            Assert.That(entriesField, Is.Not.Null);
            globalEntries = (List<ActionHistory.GlobalHistoryEntry>)entriesField.GetValue(history);

            savedUndoActions = undoStack.ToArray();
            savedRedoActions = redoStack.ToArray();
            savedGlobalEntries = new List<ActionHistory.GlobalHistoryEntry>(globalEntries);

            history.CurrentAction?.Stop();
            InteractableObject.UnselectAll(false);
            undoStack.Clear();
            redoStack.Clear();
            globalEntries.Clear();

            cityObject = new GameObject("Resize Integration City")
            {
                tag = Tags.CodeCity
            };

            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 0f;
            city.NodeTypes["ResizeIntegration"] = new VisualNodeAttributes
            {
                AllowManualResize = true,
                AllowManualHeightResize = false
            };

            Graph graph = new("ResizeIntegrationGraph");
            Node graphNode = new()
            {
                ID = "ResizeIntegrationNode",
                Type = "ResizeIntegration"
            };
            graph.AddNode(graphNode);

            nodeObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            nodeObject.name = graphNode.ID;
            nodeObject.tag = Tags.Node;
            nodeObject.transform.SetParent(cityObject.transform, false);

            NodeRef nodeRef = nodeObject.AddComponent<NodeRef>();
            nodeRef.Value = graphNode;

            Renderer renderer = nodeObject.GetComponent<Renderer>();
            renderer.material = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(nodeObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));

            interactable = nodeObject.AddComponent<InteractableGraphElement>();
        }

        /// <summary>
        /// Stops the test action, restores the shared history and menu state, and destroys the test city.
        /// </summary>
        /// <returns>An enumerator waiting for Unity destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDownResize()
        {
            if (history != null)
            {
                history.CurrentAction?.Stop();
            }

            if (interactable != null && interactable.IsSelected)
            {
                interactable.SetSelect(false, false);
            }

            if (undoStack != null && redoStack != null && globalEntries != null
                && savedUndoActions != null && savedRedoActions != null && savedGlobalEntries != null)
            {
                RestoreStack(undoStack, savedUndoActions);
                RestoreStack(redoStack, savedRedoActions);
                globalEntries.Clear();
                globalEntries.AddRange(savedGlobalEntries);
                history.CurrentAction?.Start();
            }

            InteractableObject.MultiSelectionAllowed = savedMultiSelectionAllowed;

            if (playerMenu != null)
            {
                playerMenu.enabled = savedMenuEnabled;
            }

            if (cityObject != null)
            {
                UnityEngine.Object.Destroy(cityObject);
            }

            yield return null;
        }

        /// <summary>
        /// Verifies that Undo finalizes an unfinished resize before restoring the original transform.
        /// The interrupted action is discarded rather than added to the redo history.
        /// </summary>
        /// <returns>An enumerator waiting for gizmo destruction.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator UndoDuringDragRestoresOriginalTransform()
        {
            ResizeNodeAction action = StartResize();
            yield return null;
            MonoBehaviour gizmo = GetGizmo(action);
            Vector3 changedScale = new(1.6f, 1f, 1f);
            Vector3 changedPosition = new(0.2f, 0f, 0f);

            nodeObject.transform.localScale = changedScale;
            nodeObject.transform.position = changedPosition;
            RaiseResizeEvent(gizmo, "OnSizeChanging");

            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.Undo(), Is.SameAs(action));

            Assert.That(nodeObject.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(nodeObject.transform.position, Is.EqualTo(Vector3.zero));
            Assert.That(GetMementoVector(action, "NewLocalScale"), Is.EqualTo(changedScale));
            Assert.That(GetMementoVector(action, "NewPosition"), Is.EqualTo(changedPosition));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(history.UndoCount(), Is.Zero);
            Assert.That(history.RedoCount(), Is.Zero);
            Assert.Throws<RedoImpossible>(() => history.Redo());
            Assert.That(gizmo.enabled, Is.False);

            yield return null;
            Assert.That(gizmo == null, Is.True);
        }

        /// <summary>
        /// Verifies that switching tools finalizes an unfinished resize step without changing the visible result.
        /// Undo discards the unused Move action and reverts the interrupted resize without making it redoable.
        /// </summary>
        /// <returns>An enumerator waiting for gizmo destruction.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ToolSwitchFinalizesDragAndPreservesUndo()
        {
            ResizeNodeAction action = StartResize();
            yield return null;
            MonoBehaviour gizmo = GetGizmo(action);
            Vector3 changedScale = new(1.7f, 1f, 1f);

            nodeObject.transform.localScale = changedScale;
            RaiseResizeEvent(gizmo, "OnSizeChanging");

            history.Execute(new MoveAction());

            Assert.That(nodeObject.transform.localScale, Is.EqualTo(changedScale));
            Assert.That(GetMementoVector(action, "NewLocalScale"), Is.EqualTo(changedScale));
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.CurrentAction, Is.InstanceOf<MoveAction>());
            Assert.That(gizmo.enabled, Is.False);

            Assert.That(history.Undo(), Is.SameAs(action));

            Assert.That(nodeObject.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(history.UndoCount(), Is.Zero);
            Assert.That(history.RedoCount(), Is.Zero);
            Assert.Throws<RedoImpossible>(() => history.Redo());

            yield return null;
            Assert.That(gizmo == null, Is.True);
        }

        /// <summary>
        /// Verifies that two released resize steps share one memento and one Undo operation.
        /// Releasing the resize handle does not complete the action or make an interrupted action redoable.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator MultipleReleasedStepsUndoTogether()
        {
            ResizeNodeAction action = StartResize();
            yield return null;
            MonoBehaviour gizmo = GetGizmo(action);

            nodeObject.transform.localScale = new Vector3(1.5f, 1f, 1f);
            RaiseResizeEvent(gizmo, "OnSizeChanging");
            RaiseResizeEvent(gizmo, "OnSizeChanged");

            nodeObject.transform.localScale = new Vector3(2f, 1f, 1f);
            RaiseResizeEvent(gizmo, "OnSizeChanging");
            RaiseResizeEvent(gizmo, "OnSizeChanged");

            Assert.That(GetMementoVector(action, "OriginalLocalScale"), Is.EqualTo(Vector3.one));
            Assert.That(GetMementoVector(action, "NewLocalScale"), Is.EqualTo(new Vector3(2f, 1f, 1f)));
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));

            Assert.That(history.Undo(), Is.SameAs(action));

            Assert.That(nodeObject.transform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(history.UndoCount(), Is.Zero);
            Assert.That(history.RedoCount(), Is.Zero);
            Assert.Throws<RedoImpossible>(() => history.Redo());
            yield return null;
        }

        /// <summary>
        /// Verifies that a drag returning to its original transform leaves no undoable resize effect.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ReturningToOriginalTransformHasNoUndoEffect()
        {
            ResizeNodeAction action = StartResize();
            yield return null;
            MonoBehaviour gizmo = GetGizmo(action);

            nodeObject.transform.localScale = new Vector3(1.5f, 1f, 1f);
            RaiseResizeEvent(gizmo, "OnSizeChanging");

            nodeObject.transform.localScale = Vector3.one;
            RaiseResizeEvent(gizmo, "OnSizeChanging");
            RaiseResizeEvent(gizmo, "OnSizeChanged");

            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(action.GetChangedObjects(), Is.Empty);

            history.Execute(new MoveAction());

            Assert.That(undoStack.Count, Is.EqualTo(1));
            Assert.That(history.CurrentAction, Is.InstanceOf<MoveAction>());
            yield return null;
        }

        /// <summary>
        /// Starts a real resize action and selects its test node through the production selection events.
        /// </summary>
        /// <returns>The action whose gizmo is attached to the selected node.</returns>
        private ResizeNodeAction StartResize()
        {
            ResizeNodeAction action = new ResizeNodeAction();
            history.Execute(action);
            interactable.SetSelect(true, true);

            Assert.That(history.CurrentAction, Is.SameAs(action));
            Assert.That(GetGizmo(action), Is.Not.Null);
            return action;
        }

        /// <summary>
        /// Retrieves the real resize gizmo attached to the action.
        /// </summary>
        /// <param name="action">The action owning the gizmo.</param>
        /// <returns>The attached gizmo component.</returns>
        private static MonoBehaviour GetGizmo(ResizeNodeAction action)
        {
            FieldInfo field = typeof(ResizeNodeAction).GetField("gizmo", privateInstance);
            Assert.That(field, Is.Not.Null);

            MonoBehaviour gizmo = (MonoBehaviour)field.GetValue(action);
            Assert.That(gizmo, Is.Not.Null);
            return gizmo;
        }

        /// <summary>
        /// Delivers a resize event through the gizmo's registered production handlers.
        /// </summary>
        /// <param name="gizmo">The gizmo publishing the event.</param>
        /// <param name="eventName">Name of the resize event's backing field.</param>
        private void RaiseResizeEvent(MonoBehaviour gizmo, string eventName)
        {
            FieldInfo eventField = gizmo.GetType().GetField(eventName, privateInstance);
            Assert.That(eventField, Is.Not.Null);

            Action<Vector3, Vector3> callback = (Action<Vector3, Vector3>)eventField.GetValue(gizmo);
            Assert.That(callback, Is.Not.Null);
            callback(nodeObject.transform.localScale, nodeObject.transform.position);
        }

        /// <summary>
        /// Reads an original or updated transform value from the resize memento.
        /// </summary>
        /// <param name="action">The action owning the memento.</param>
        /// <param name="fieldName">The name of the stored vector field.</param>
        /// <returns>The stored vector.</returns>
        private static Vector3 GetMementoVector(ResizeNodeAction action, string fieldName)
        {
            FieldInfo mementoField = typeof(ResizeNodeAction).GetField("memento", privateInstance);
            Assert.That(mementoField, Is.Not.Null);

            object memento = mementoField.GetValue(action);
            FieldInfo vectorField = memento.GetType().GetField(
                fieldName, BindingFlags.Instance | BindingFlags.Public);
            Assert.That(vectorField, Is.Not.Null);
            return (Vector3)vectorField.GetValue(memento);
        }

        /// <summary>
        /// Retrieves the production history stack identified by its property name.
        /// </summary>
        /// <param name="propertyName">The name of the stack property.</param>
        /// <returns>The requested history stack.</returns>
        private Stack<IReversibleAction> GetHistoryStack(string propertyName)
        {
            PropertyInfo property = typeof(ActionHistory).GetProperty(propertyName, privateInstance);
            Assert.That(property, Is.Not.Null);
            return (Stack<IReversibleAction>)property.GetValue(history);
        }

        /// <summary>
        /// Restores a stack from a snapshot whose first element was originally at the top.
        /// </summary>
        /// <param name="stack">The stack to restore.</param>
        /// <param name="snapshot">The saved elements from top to bottom.</param>
        private static void RestoreStack(Stack<IReversibleAction> stack, IReversibleAction[] snapshot)
        {
            stack.Clear();
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                stack.Push(snapshot[i]);
            }
        }
    }
}
