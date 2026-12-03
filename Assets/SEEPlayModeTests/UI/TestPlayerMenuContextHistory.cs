using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SEE.Controls.KeyActions;
using SEE.Controls.ReversibleActions;
using SEE.Game;
using SEE.Game.City;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.ReversibleActionHistory;
using SEE.UI.Menu;
using SEE.UI.PropertyDialog;
using SEE.UserSettings;
using SEE.XR;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using EditPropertyDialog = SEE.UI.PropertyDialog.PropertyDialog;

namespace SEE.UI
{
    /// <summary>
    /// PlayMode regression tests verifying how the player menu responds
    /// to undoing and redoing regular and context-menu actions.
    /// </summary>
    [TestFixture]
    internal sealed class TestPlayerMenuContextHistory : TestUI
    {
        /// <summary>
        /// The player object created for the test.
        /// </summary>
        private GameObject playerObject;

        /// <summary>
        /// The original local player.
        /// </summary>
        private GameObject previousLocalPlayer;

        /// <summary>
        /// Original state of the VR undo shortcut.
        /// </summary>
        private bool previousUndoToggle;

        /// <summary>
        /// Original state of the VR redo shortcut.
        /// </summary>
        private bool previousRedoToggle;

        /// <summary>
        /// The player menu under test.
        /// </summary>
        private PlayerMenu playerMenu;

        /// <summary>
        /// The actual selection menu managed by the player menu.
        /// </summary>
        private SelectionMenu selectionMenu;

        /// <summary>
        /// The optional event system created by the fixture.
        /// </summary>
        private GameObject createdEventSystem;

        /// <summary>
        /// The global action history used by the player menu.
        /// </summary>
        private ActionHistory history;

        /// <summary>
        /// The undo stack to restore after the test.
        /// </summary>
        private Stack<IReversibleAction> undoStack;

        /// <summary>
        /// The redo stack to restore after the test.
        /// </summary>
        private Stack<IReversibleAction> redoStack;

        /// <summary>
        /// The global entries to restore after the test.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> globalEntries;

        /// <summary>
        /// Saved undo stack entries, ordered from top to bottom.
        /// </summary>
        private IReversibleAction[] originalUndoActions;

        /// <summary>
        /// Saved redo stack entries, ordered from top to bottom.
        /// </summary>
        private IReversibleAction[] originalRedoActions;

        /// <summary>
        /// Saved global history entries.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> originalGlobalEntries;

        /// <summary>
        /// The production field controlling whether the history is synchronized over the network.
        /// </summary>
        private FieldInfo syncField;

        /// <summary>
        /// Whether the history was synchronized over the network before the test.
        /// </summary>
        private bool originalSync;

        /// <summary>
        /// Initializes the real player menu and saves the existing history
        /// so that the tests do not leave their actions behind.
        /// </summary>
        /// <returns>An enumerator waiting for Unity initialization.</returns>
        [UnitySetUp]
        public IEnumerator SetUpPlayerMenu()
        {
            FieldInfo historyField = typeof(GlobalActionHistory).GetField(
                "history",
                BindingFlags.Static | BindingFlags.NonPublic);

            Assert.That(historyField, Is.Not.Null);

            history = (ActionHistory)historyField.GetValue(null);

            undoStack = GetHistoryStack("UndoHistory");
            redoStack = GetHistoryStack("RedoHistory");

            FieldInfo globalEntriesField = typeof(ActionHistory).GetField(
                "globalHistory",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(globalEntriesField, Is.Not.Null);

            globalEntries =
                (List<ActionHistory.GlobalHistoryEntry>)
                globalEntriesField.GetValue(history);

            originalUndoActions = undoStack.ToArray();
            originalRedoActions = redoStack.ToArray();

            originalGlobalEntries =
                new List<ActionHistory.GlobalHistoryEntry>(globalEntries);

            syncField = typeof(ActionHistory).GetField(
                "syncOverNetwork",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(syncField, Is.Not.Null);

            originalSync = (bool)syncField.GetValue(history);

            // Completed test actions must not be broadcast to other clients.
            syncField.SetValue(history, false);

            previousLocalPlayer = LocalPlayer.Instance;

            previousUndoToggle = XRSEEActions.UndoToggle;
            previousRedoToggle = XRSEEActions.RedoToggle;

            // Stop the previous action before isolating the test history.
            history.CurrentAction?.Stop();
            undoStack.Clear();
            redoStack.Clear();
            globalEntries.Clear();

            EnsureUICanvas();

            if (EventSystem.current == null)
            {
                createdEventSystem = new GameObject(
                    "PlayerMenu test event system",
                    typeof(EventSystem),
                    typeof(InputSystemUIInputModule));
            }

            // The input module must be initialized before PlayerMenu
            // starts executing MoveAction.Update().
            yield return null;

            Assert.That(EventSystem.current, Is.Not.Null);

            Assert.That(
                EventSystem.current.currentInputModule,
                Is.InstanceOf<InputSystemUIInputModule>(),
                "PlayerMenu tests require an active InputSystemUIInputModule.");

            playerObject = new GameObject("PlayerMenu test player");
            LocalPlayer.Instance = playerObject;

            playerMenu = playerObject.AddComponent<PlayerMenu>();

            yield return null;

            playerMenu.enabled = false;

            selectionMenu = playerObject.GetComponent<SelectionMenu>();

            Assert.That(selectionMenu, Is.Not.Null);
            Assert.That(selectionMenu.ActiveEntry, Is.Not.Null);

            selectionMenu.ShowMenu = false;

            Assert.That(
                selectionMenu.ActiveEntry.Title,
                Is.EqualTo(ActionStateTypes.Move.Name));
        }

        /// <summary>
        /// Restores the original player and history after each test.
        /// </summary>
        /// <returns>An enumerator waiting for Unity object destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDownPlayerMenu()
        {
            XRSEEActions.UndoToggle = previousUndoToggle;
            XRSEEActions.RedoToggle = previousRedoToggle;

            if (playerMenu != null)
            {
                playerMenu.enabled = false;
            }

            if (history != null && undoStack != null && redoStack != null)
            {
                history.CurrentAction?.Stop();

                RestoreStack(undoStack, originalUndoActions);
                RestoreStack(redoStack, originalRedoActions);

                globalEntries.Clear();
                globalEntries.AddRange(originalGlobalEntries);
            }

            syncField?.SetValue(history, originalSync);

            LocalPlayer.Instance = previousLocalPlayer;

            if (playerObject != null)
            {
                UnityEngine.Object.Destroy(playerObject);
            }

            if (createdEventSystem != null)
            {
                UnityEngine.Object.Destroy(createdEventSystem);
            }

            if (history != null && undoStack != null)
            {
                history.CurrentAction?.Start();
            }

            yield return null;
        }

        /// <summary>
        /// Verifies that undoing and redoing a completed context-menu action preserves the selected Move tool.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ContextMenuUndoRedoPreservesSelectedTool()
        {
            SimulatedAction action = PrepareAction(fromContextMenu: true);

            AssertSelectedTool(ActionStateTypes.Move);
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.Completed));

            InvokeHistoryShortcut(undo: true);

            Assert.That(action.IsUndone, Is.True);
            AssertSelectedTool(ActionStateTypes.Move);
            Assert.That(redoStack.Count, Is.EqualTo(1));
            Assert.That(redoStack.Peek(), Is.SameAs(action));

            InvokeHistoryShortcut(undo: false);

            Assert.That(action.IsUndone, Is.False);
            Assert.That(history.CurrentAction, Is.Not.SameAs(action));
            Assert.That(redoStack.Count, Is.EqualTo(0));
            AssertSelectedTool(ActionStateTypes.Move);

            yield return null;
        }

        /// <summary>
        /// Verifies that undoing a still running context-menu action cancels it, restores the tool
        /// that was active before the context menu was used, and does not make the action redoable.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UndoOfRunningContextActionRestoresToolBeforeContextMenu()
        {
            GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
            playerMenu.UpdateActiveEntry();

            GlobalActionHistory.Execute(CreateSimulatedType());
            SimulatedAction action = (SimulatedAction)GlobalActionHistory.CurrentAction();
            action.WasExecutedViaContextMenu = true;
            action.ActionStateBeforeContextMenu = ActionStateTypes.NewEdge;
            action.SimulateEffect();

            bool previousIndicatorChange = RadialSelection.IndicatorChange;
            try
            {
                // The context menu shows the running context-menu action in the player menu.
                // UpdateActiveEntry cannot be used here because selecting the menu entry
                // would execute the real Delete action and replace the simulated one.
                RadialSelection.IndicatorChange = true;
                InvokeHistoryShortcut(undo: null);

                Assert.That(GlobalActionHistory.CurrentAction(), Is.SameAs(action));
                Assert.That(selectionMenu.ActiveEntry.Title, Is.EqualTo(ActionStateTypes.Delete.Name));

                InvokeHistoryShortcut(undo: true);

                Assert.That(action.IsUndone, Is.True);
                Assert.That(redoStack.Count, Is.Zero);
                AssertSelectedTool(ActionStateTypes.NewEdge);

                InvokeHistoryShortcut(undo: false);

                Assert.That(action.IsUndone, Is.True);
                AssertSelectedTool(ActionStateTypes.NewEdge);
            }
            finally
            {
                RadialSelection.IndicatorChange = previousIndicatorChange;
            }

            yield return null;
        }

        /// <summary>
        /// Verifies that redoing a completed regular action activates a fresh instance of its tool.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator RegularActionRedoActivatesRedoneTool()
        {
            SimulatedAction action = PrepareAction(fromContextMenu: false);

            AssertSelectedTool(ActionStateTypes.Move);

            InvokeHistoryShortcut(undo: true);

            Assert.That(action.IsUndone, Is.True);
            Assert.That(redoStack.Count, Is.EqualTo(1));
            Assert.That(redoStack.Peek(), Is.SameAs(action));

            InvokeHistoryShortcut(undo: false);

            Assert.That(action.IsUndone, Is.False);
            Assert.That(redoStack.Count, Is.EqualTo(0));
            Assert.That(GlobalActionHistory.CurrentAction(), Is.InstanceOf<SimulatedAction>());

            SimulatedAction restarted = (SimulatedAction)GlobalActionHistory.CurrentAction();
            Assert.That(restarted, Is.Not.SameAs(action));
            Assert.That(restarted.IsUndone, Is.False);
            Assert.That(restarted.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            AssertSelectedTool(ActionStateTypes.Delete);

            yield return null;
        }

        /// <summary>
        /// Verifies that a radial tool selection synchronizes the player menu without restarting the action.
        /// Undo and Redo of a context-menu action must preserve the synchronized selection.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator RadialSelectionSynchronizesSelectedTool()
        {
            SimulatedAction action = PrepareAction(fromContextMenu: true);
            bool previousIndicatorChange = RadialSelection.IndicatorChange;
            try
            {
                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                RadialSelection.IndicatorChange = true;
                IReversibleAction selectedAction = GlobalActionHistory.CurrentAction();

                Assert.That(selectionMenu.ActiveEntry.Title, Is.EqualTo(ActionStateTypes.Move.Name));
                InvokeHistoryShortcut(undo: null);

                AssertSelectedTool(ActionStateTypes.NewEdge);
                Assert.That(GlobalActionHistory.CurrentAction(), Is.SameAs(selectedAction));
                Assert.That(RadialSelection.IndicatorChange, Is.False);

                InvokeHistoryShortcut(undo: true);

                Assert.That(action.IsUndone, Is.True);
                Assert.That(history.NextRedoAction, Is.SameAs(action));
                AssertSelectedTool(ActionStateTypes.NewEdge);

                InvokeHistoryShortcut(undo: false);

                Assert.That(redoStack.Count, Is.Zero);
                AssertSelectedTool(ActionStateTypes.NewEdge);
            }
            finally
            {
                RadialSelection.IndicatorChange = previousIndicatorChange;
            }
            yield return null;
        }

        /// <summary>
        /// Verifies that pending radial selections are considered before Undo and Redo in the same update.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator RadialSelectionBeforeHistoryShortcutPreservesTool()
        {
            SimulatedAction action = PrepareAction(fromContextMenu: true);
            bool previousIndicatorChange = RadialSelection.IndicatorChange;
            try
            {
                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                RadialSelection.IndicatorChange = true;

                Assert.That(selectionMenu.ActiveEntry.Title, Is.EqualTo(ActionStateTypes.Move.Name));
                InvokeHistoryShortcut(undo: true);

                Assert.That(action.IsUndone, Is.True);
                Assert.That(history.NextRedoAction, Is.SameAs(action));
                AssertSelectedTool(ActionStateTypes.NewEdge);
                Assert.That(RadialSelection.IndicatorChange, Is.False);

                GlobalActionHistory.Execute(ActionStateTypes.Move);
                RadialSelection.IndicatorChange = true;

                Assert.That(selectionMenu.ActiveEntry.Title, Is.EqualTo(ActionStateTypes.NewEdge.Name));
                InvokeHistoryShortcut(undo: false);

                Assert.That(redoStack.Count, Is.Zero);
                AssertSelectedTool(ActionStateTypes.Move);
                Assert.That(RadialSelection.IndicatorChange, Is.False);
            }
            finally
            {
                RadialSelection.IndicatorChange = previousIndicatorChange;
            }
            yield return null;
        }

        /// <summary>
        /// Verifies that Undo and Redo of a completed context-menu action preserve the radial tool selection.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator CompletedContextActionPreservesRadialTool()
        {
            FieldInfo syncField = typeof(ActionHistory).GetField(
                "syncOverNetwork", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(syncField, Is.Not.Null);

            bool previousSync = (bool)syncField.GetValue(history);
            bool previousIndicatorChange = RadialSelection.IndicatorChange;

            try
            {
                // Exercise completed actions without broadcasting test entries to other clients.
                syncField.SetValue(history, false);
                Assert.That(syncField.GetValue(history), Is.EqualTo(false));

                SimulatedAction action = new SimulatedAction();
                history.Execute(action);
                action.WasExecutedViaContextMenu = true;
                action.SimulateCompletion();
                history.Update();

                GlobalActionHistory.Execute(ActionStateTypes.Move);
                playerMenu.UpdateActiveEntry();

                AssertSelectedTool(ActionStateTypes.Move);
                Assert.That(globalEntries.Count, Is.EqualTo(1));
                Assert.That(globalEntries[0].ActionID, Is.EqualTo(action.GetId()));
                Assert.That(globalEntries[0].ActionType, Is.EqualTo(ActionHistory.HistoryType.Action));

                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                RadialSelection.IndicatorChange = true;
                InvokeHistoryShortcut(undo: true);

                Assert.That(action.IsUndone, Is.True);
                Assert.That(history.NextRedoAction, Is.SameAs(action));
                Assert.That(globalEntries.Count, Is.EqualTo(1));
                Assert.That(globalEntries[0].ActionID, Is.EqualTo(action.GetId()));
                Assert.That(globalEntries[0].ActionType, Is.EqualTo(ActionHistory.HistoryType.UndoneAction));
                AssertSelectedTool(ActionStateTypes.NewEdge);

                InvokeHistoryShortcut(undo: false);

                Assert.That(action.IsUndone, Is.False);
                Assert.That(redoStack.Count, Is.Zero);
                Assert.That(globalEntries.Count, Is.EqualTo(1));
                Assert.That(globalEntries[0].ActionID, Is.EqualTo(action.GetId()));
                Assert.That(globalEntries[0].ActionType, Is.EqualTo(ActionHistory.HistoryType.Action));
                AssertSelectedTool(ActionStateTypes.NewEdge);
            }
            finally
            {
                syncField.SetValue(history, previousSync);
                RadialSelection.IndicatorChange = previousIndicatorChange;
            }
            yield return null;
        }

        /// <summary>
        /// Verifies that a late cancellation cannot restore an obsolete tool after undoing a regular action.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator AbandonedContextCancellationDoesNotRestoreToolAfterUndo()
        {
            FieldInfo syncField = typeof(ActionHistory).GetField(
                "syncOverNetwork", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(syncField, Is.Not.Null);
            bool previousSync = (bool)syncField.GetValue(history);

            try
            {
                syncField.SetValue(history, false);
                SimulatedAction completedAction = new SimulatedAction();
                history.Execute(completedAction);
                completedAction.SimulateCompletion();
                history.Update();

                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                playerMenu.UpdateActiveEntry();

                SimulatedAction abandonedAction = new SimulatedAction();
                history.Execute(abandonedAction);
                Task restoration = BeginContextRestoration(abandonedAction, ActionStateTypes.NewEdge);

                InvokeHistoryShortcut(undo: true);
                ActionStateType toolAfterUndo = GlobalActionHistory.Current();

                abandonedAction.SimulateCancellation();
                yield return null;
                yield return null;

                Assert.That(restoration.IsCompleted, Is.True);
                restoration.GetAwaiter().GetResult();
                Assert.That(completedAction.IsUndone, Is.True);
                Assert.That(history.NextRedoAction, Is.SameAs(completedAction));
                Assert.That(toolAfterUndo, Is.EqualTo(ActionStateTypes.Move));
                AssertSelectedTool(ActionStateTypes.Move);
            }
            finally
            {
                syncField.SetValue(history, previousSync);
            }
        }

        /// <summary>
        /// Verifies that a late cancellation cannot overwrite a subsequently selected tool.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator AbandonedContextCancellationDoesNotRestoreToolAfterSelection()
        {
            GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
            playerMenu.UpdateActiveEntry();

            SimulatedAction abandonedAction = new SimulatedAction();
            history.Execute(abandonedAction);
            Task restoration = BeginContextRestoration(abandonedAction, ActionStateTypes.NewEdge);

            GlobalActionHistory.Execute(ActionStateTypes.Move);
            playerMenu.UpdateActiveEntry();

            IReversibleAction selectedAction = GlobalActionHistory.CurrentAction();

            abandonedAction.SimulateCancellation();
            yield return null;
            yield return null;

            Assert.That(restoration.IsCompleted, Is.True);
            restoration.GetAwaiter().GetResult();
            AssertSelectedTool(ActionStateTypes.Move);
            Assert.That(GlobalActionHistory.CurrentAction(), Is.SameAs(selectedAction));
        }

        /// <summary>
        /// Verifies that Undo closes an abandoned edit dialog and prevents late dialog callbacks.
        /// </summary>
        /// <returns>An enumerator waiting for dialog initialization and destruction.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UndoClosesAbandonedEditDialog()
        {
            bool previousShortcuts = SEEInput.KeyboardShortcutsEnabled;
            GameObject dialogOwner = null;
            EditNodeAction editAction = null;

            try
            {
                SEEInput.KeyboardShortcutsEnabled = true;
                SimulatedAction previousAction = PrepareAction(fromContextMenu: false);

                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                playerMenu.UpdateActiveEntry();
                GlobalActionHistory.Execute(ActionStateTypes.EditNode);
                playerMenu.UpdateActiveEntry();

                editAction = (EditNodeAction)GlobalActionHistory.CurrentAction();

                Node node = new Node { ID = Guid.NewGuid().ToString(), SourceName = "Original name" };
                // A root node needs no city-specific type selection.
                node.SetToggle(Graph.RootToggle);
                editAction.ContextMenuExecution(node);

                EditPropertyDialog propertyDialog = UnityEngine.Object.FindAnyObjectByType<EditPropertyDialog>();
                Assert.That(propertyDialog, Is.Not.Null);
                dialogOwner = propertyDialog.gameObject;

                Task restoration = BeginContextRestoration(editAction, ActionStateTypes.NewEdge);

                yield return null;
                yield return null;

                StringProperty nameProperty = dialogOwner.GetComponent<StringProperty>();
                Assert.That(nameProperty, Is.Not.Null);
                Assert.That(nameProperty.InputFieldObject, Is.Not.Null);
                nameProperty.Value = "Late modification";

                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.False);

                InvokeHistoryShortcut(undo: true);

                Assert.That(previousAction.IsUndone, Is.True);
                AssertSelectedTool(ActionStateTypes.Move);
                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.True);

                bool canceledAfterStop = editAction.IsCanceled;

                // Unity destroys the dialog only at the end of the frame.
                propertyDialog.OnConfirm.Invoke();
                propertyDialog.OnCancel.Invoke();

                Assert.That(node.SourceName, Is.EqualTo("Original name"));
                Assert.That(editAction.IsCanceled, Is.EqualTo(canceledAfterStop));
                Assert.That(editAction.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));

                yield return null;
                yield return null;

                Assert.That(dialogOwner == null, Is.True);
                Assert.That(restoration.IsCompleted, Is.True);
                restoration.GetAwaiter().GetResult();
                AssertSelectedTool(ActionStateTypes.Move);
            }
            finally
            {
                if (editAction != null && ReferenceEquals(history.CurrentAction, editAction))
                {
                    GlobalActionHistory.Execute(ActionStateTypes.Move);
                }
                if (dialogOwner != null)
                {
                    UnityEngine.Object.Destroy(dialogOwner);
                }
                SEEInput.KeyboardShortcutsEnabled = previousShortcuts;
            }
        }

        /// <summary>
        /// Verifies that Undo closes an abandoned add-node dialog, removes the temporarily
        /// added node, and prevents late dialog callbacks from completing the addition.
        /// </summary>
        /// <returns>An enumerator waiting for dialog initialization and destruction.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UndoClosesAbandonedAddNodeDialog()
        {
            const string nodeType = "Test node type";
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

            bool previousShortcuts = SEEInput.KeyboardShortcutsEnabled;
            GameObject cityObject = null;
            GameObject nodeObject = null;
            GameObject dialogOwner = null;
            GameObject networkManagerObject = null;
            AddNodeAction addAction = null;

            try
            {
                SEEInput.KeyboardShortcutsEnabled = true;
                SimulatedAction previousAction = PrepareAction(fromContextMenu: false);

                // Removing the node constructs a network action, which requires a NetworkManager.
                if (NetworkManager.Singleton == null)
                {
                    networkManagerObject = new GameObject("NetworkManager");
                    networkManagerObject.AddComponent<NetworkManager>();
                }

                // A minimal city containing the node that AddNodeAction would have added.
                cityObject = new GameObject("Add-node test city") { tag = Tags.CodeCity };
                SEECity city = cityObject.AddComponent<SEECity>();
                // Prevent Start from loading city data; the test only needs the node types.
                city.enabled = false;
                city.NodeTypes[nodeType] = new VisualNodeAttributes();

                Graph graph = new("Add-node test graph");
                Node root = new() { ID = Guid.NewGuid().ToString(), Type = nodeType };
                Node node = new() { ID = Guid.NewGuid().ToString(), SourceName = "Original name", Type = nodeType };
                graph.AddNode(root);
                graph.AddNode(node);
                root.AddChild(node);

                // The deletion fades the node out, which requires a renderer with a material.
                nodeObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                nodeObject.name = node.ID;
                nodeObject.tag = Tags.Node;
                nodeObject.transform.SetParent(cityObject.transform, false);
                nodeObject.AddComponent<NodeRef>().Value = node;
                GraphElementIDMap.Add(nodeObject);

                GlobalActionHistory.Execute(ActionStateTypes.NewNode);
                playerMenu.UpdateActiveEntry();
                // Selecting the menu entry restarts the tool, so retrieve the action afterward.
                addAction = (AddNodeAction)GlobalActionHistory.CurrentAction();

                // Simulate the state after AddNode: the node exists and the dialog awaits input.
                FieldInfo addedGameNodeField = typeof(AddNodeAction).GetField("addedGameNode", privateInstance);
                FieldInfo progressField = typeof(AddNodeAction).GetField("progress", privateInstance);
                MethodInfo openDialog = typeof(AddNodeAction).GetMethod("OpenDialog", privateInstance);
                Assert.That(addedGameNodeField, Is.Not.Null);
                Assert.That(progressField, Is.Not.Null);
                Assert.That(openDialog, Is.Not.Null);

                addedGameNodeField.SetValue(addAction, nodeObject);
                progressField.SetValue(addAction, Enum.Parse(progressField.FieldType, "WaitingForInput"));
                openDialog.Invoke(addAction, new object[] { nodeObject });

                EditPropertyDialog propertyDialog = UnityEngine.Object.FindAnyObjectByType<EditPropertyDialog>();
                Assert.That(propertyDialog, Is.Not.Null);
                dialogOwner = propertyDialog.gameObject;

                yield return null;
                yield return null;

                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.False);

                // The network is not running, so broadcasting the deletion only logs an error.
                if (!Network.ActionNetworkInst.IsValueCreated)
                {
                    LogAssert.Expect(LogType.Error, new Regex("There is no game object named Server"));
                }
                else if (Network.ActionNetworkInst.Value != null)
                {
                    LogAssert.Expect(LogType.Error, "Rpc methods can only be invoked after starting the NetworkManager!");
                }

                InvokeHistoryShortcut(undo: true);

                Assert.That(previousAction.IsUndone, Is.True);
                AssertSelectedTool(ActionStateTypes.Move);
                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.True);
                Assert.That(graph.ContainsNode(node), Is.False, "The temporarily added node must be removed.");
                Assert.That(addedGameNodeField.GetValue(addAction), Is.Null);
                Assert.That(progressField.GetValue(addAction).ToString(), Is.EqualTo("NoNodeSelected"));
                Assert.That(undoStack.Contains(addAction), Is.False);

                // Unity destroys the dialog only at the end of the frame.
                propertyDialog.OnConfirm.Invoke();
                propertyDialog.OnCancel.Invoke();

                Assert.That(node.SourceName, Is.EqualTo("Original name"));
                Assert.That(progressField.GetValue(addAction).ToString(), Is.EqualTo("NoNodeSelected"));
                Assert.That(addAction.IsCanceled, Is.False);
                Assert.That(addAction.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));

                yield return null;
                yield return null;

                Assert.That(dialogOwner == null, Is.True);
                AssertSelectedTool(ActionStateTypes.Move);
            }
            finally
            {
                if (addAction != null && ReferenceEquals(history.CurrentAction, addAction))
                {
                    GlobalActionHistory.Execute(ActionStateTypes.Move);
                }
                if (dialogOwner != null)
                {
                    UnityEngine.Object.Destroy(dialogOwner);
                }
                if (nodeObject != null && GraphElementIDMap.Find(nodeObject.name) == nodeObject)
                {
                    GraphElementIDMap.Remove(nodeObject);
                }
                if (cityObject != null)
                {
                    UnityEngine.Object.Destroy(cityObject);
                }
                if (networkManagerObject != null)
                {
                    UnityEngine.Object.Destroy(networkManagerObject);
                }
                SEEInput.KeyboardShortcutsEnabled = previousShortcuts;
            }
        }

        /// <summary>
        /// Verifies that a normally completed context action restores the previous tool and remains undoable.
        /// </summary>
        /// <returns>An enumerator waiting for asynchronous tool restoration.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator CompletedContextActionRestoresPreviousTool()
        {
            FieldInfo syncField = typeof(ActionHistory).GetField(
                "syncOverNetwork", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(syncField, Is.Not.Null);
            bool previousSync = (bool)syncField.GetValue(history);

            try
            {
                syncField.SetValue(history, false);
                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                playerMenu.UpdateActiveEntry();

                SimulatedAction action = new SimulatedAction();
                history.Execute(action);
                Task restoration = BeginContextRestoration(action, ActionStateTypes.NewEdge);

                action.SimulateCompletion();
                history.Update();

                yield return null;
                yield return null;

                Assert.That(restoration.IsCompleted, Is.True);
                restoration.GetAwaiter().GetResult();
                AssertSelectedTool(ActionStateTypes.NewEdge);
                Assert.That(undoStack.Contains(action), Is.True);
                Assert.That(globalEntries.Count, Is.EqualTo(1));
                Assert.That(globalEntries[0].ActionID, Is.EqualTo(action.GetId()));
                Assert.That(globalEntries[0].ActionType, Is.EqualTo(ActionHistory.HistoryType.Action));
            }
            finally
            {
                syncField.SetValue(history, previousSync);
            }
        }

        /// <summary>
        /// Verifies that canceling an active edit dialog leaves the node unchanged and restores the previous tool.
        /// </summary>
        /// <returns>An enumerator waiting for dialog initialization, destruction, and tool restoration.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator CanceledEditDialogRestoresPreviousTool()
        {
            bool previousShortcuts = SEEInput.KeyboardShortcutsEnabled;
            GameObject dialogOwner = null;
            EditNodeAction editAction = null;

            try
            {
                SEEInput.KeyboardShortcutsEnabled = true;
                GlobalActionHistory.Execute(ActionStateTypes.NewEdge);
                playerMenu.UpdateActiveEntry();
                GlobalActionHistory.Execute(ActionStateTypes.EditNode);
                playerMenu.UpdateActiveEntry();

                editAction = (EditNodeAction)GlobalActionHistory.CurrentAction();

                Node node = new Node { ID = Guid.NewGuid().ToString(), SourceName = "Original name" };
                node.SetToggle(Graph.RootToggle);
                editAction.ContextMenuExecution(node);

                EditPropertyDialog propertyDialog = UnityEngine.Object.FindAnyObjectByType<EditPropertyDialog>();
                Assert.That(propertyDialog, Is.Not.Null);
                dialogOwner = propertyDialog.gameObject;

                Task restoration = BeginContextRestoration(editAction, ActionStateTypes.NewEdge);

                yield return null;
                yield return null;

                StringProperty nameProperty = dialogOwner.GetComponent<StringProperty>();
                Assert.That(nameProperty, Is.Not.Null);
                Assert.That(nameProperty.InputFieldObject, Is.Not.Null);
                nameProperty.Value = "Discarded name";

                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.False);
                propertyDialog.OnCancel.Invoke();

                yield return null;
                yield return null;

                Assert.That(restoration.IsCompleted, Is.True);
                restoration.GetAwaiter().GetResult();
                Assert.That(editAction.IsCanceled, Is.True);
                Assert.That(node.SourceName, Is.EqualTo("Original name"));
                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.True);
                Assert.That(dialogOwner == null, Is.True);
                Assert.That(undoStack.Contains(editAction), Is.False);
                Assert.That(globalEntries, Is.Empty);
                AssertSelectedTool(ActionStateTypes.NewEdge);
            }
            finally
            {
                if (editAction != null && ReferenceEquals(history.CurrentAction, editAction))
                {
                    GlobalActionHistory.Execute(ActionStateTypes.Move);
                }
                if (dialogOwner != null)
                {
                    UnityEngine.Object.Destroy(dialogOwner);
                }
                SEEInput.KeyboardShortcutsEnabled = previousShortcuts;
            }
        }

        /// <summary>
        /// Starts the production context-menu restoration task for the supplied action.
        /// </summary>
        /// <param name="action">The action initiated through the context menu.</param>
        /// <param name="previousAction">The tool to restore after normal completion or cancellation.</param>
        /// <returns>The task representing the pending restoration.</returns>
        private static Task BeginContextRestoration(IReversibleAction action, ActionStateType previousAction)
        {
            MethodInfo method = typeof(ContextMenu).GetMethod(
                "ExecutePreviousActionAsync", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);

            UniTask restoration = (UniTask)method.Invoke(null, new object[] { action, previousAction });
            return restoration.AsTask();
        }

        /// <summary>
        /// Creates an unregistered action state type named like Delete whose factory
        /// produces simulated actions.
        /// </summary>
        /// <returns>The simulated action state type.</returns>
        private static ActionStateType CreateSimulatedType()
        {
            return new(
                name: ActionStateTypes.Delete.Name,
                description: "Simulated reversible action",
                color: Color.white,
                icon: ' ',
                createReversible: () => new SimulatedAction(),
                register: false);
        }

        /// <summary>
        /// Creates a completed simulated Delete action and selects Move afterward.
        /// The completed action can be undone and redone.
        /// </summary>
        /// <param name="fromContextMenu">Whether the simulated action originates from the context menu.</param>
        /// <returns>The original simulated action retained in the undo history.</returns>
        private SimulatedAction PrepareAction(bool fromContextMenu)
        {
            GlobalActionHistory.Execute(CreateSimulatedType());

            SimulatedAction action = (SimulatedAction)GlobalActionHistory.CurrentAction();
            action.WasExecutedViaContextMenu = fromContextMenu;
            action.SimulateCompletion();
            history.Update();

            GlobalActionHistory.Execute(ActionStateTypes.Move);
            playerMenu.UpdateActiveEntry();

            return action;
        }

        /// <summary>
        /// Invokes the actual player-menu update using SEE's existing VR input toggles.
        /// </summary>
        /// <param name="undo">True for Undo, false for Redo, or null for neither shortcut.</param>
        private void InvokeHistoryShortcut(bool? undo)
        {
            MethodInfo updateMethod = typeof(PlayerMenu).GetMethod(
                "Update", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(updateMethod, Is.Not.Null);

            PlayerInputType originalInputType = UserSetting.Instance.InputType;

            try
            {
                UserSetting.Instance.InputType = PlayerInputType.VRPlayer;

                XRSEEActions.UndoToggle = undo == true;
                XRSEEActions.RedoToggle = undo == false;

                updateMethod.Invoke(playerMenu, null);
            }
            finally
            {
                XRSEEActions.UndoToggle = false;
                XRSEEActions.RedoToggle = false;

                UserSetting.Instance.InputType = originalInputType;
            }
        }

        /// <summary>
        /// Checks both the visible menu selection and the current
        /// action represented by the history.
        /// </summary>
        /// <param name="expected">The expected action type.</param>
        private void AssertSelectedTool(ActionStateType expected)
        {
            Assert.That(selectionMenu.ActiveEntry, Is.Not.Null);

            Assert.That(
                selectionMenu.ActiveEntry.Title,
                Is.EqualTo(expected.Name));

            Assert.That(
                GlobalActionHistory.Current(),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// Retrieves one of the action-history stacks.
        /// </summary>
        /// <param name="propertyName">The private stack property name.</param>
        /// <returns>The requested stack.</returns>
        private Stack<IReversibleAction> GetHistoryStack(string propertyName)
        {
            PropertyInfo property = typeof(ActionHistory).GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(property, Is.Not.Null);

            return (Stack<IReversibleAction>)property.GetValue(history);
        }

        /// <summary>
        /// Restores the original content and order of a history stack.
        /// </summary>
        /// <param name="stack">The stack to restore.</param>
        /// <param name="entries">The original entries, topmost first.</param>
        private static void RestoreStack(
            Stack<IReversibleAction> stack,
            IReversibleAction[] entries)
        {
            stack.Clear();

            for (int i = entries.Length - 1; i >= 0; i--)
            {
                stack.Push(entries[i]);
            }
        }

        /// <summary>
        /// A reversible test action representing an ongoing modification.
        /// It has no scene or network effects.
        /// </summary>
        private sealed class SimulatedAction : AbstractPlayerAction
        {
            /// <summary>
            /// Whether this action has been undone.
            /// </summary>
            public bool IsUndone { get; private set; }

            /// <summary>
            /// Initializes the simulated action without any preliminary effect.
            /// </summary>
            public override void Awake()
            {
                CurrentState = IReversibleAction.Progress.NoEffect;
            }

            /// <summary>
            /// Simulates the first modification without completing the action.
            /// </summary>
            public void SimulateEffect()
            {
                CurrentState = IReversibleAction.Progress.InProgress;
            }

            /// <summary>
            /// Simulates a completed modification.
            /// </summary>
            public void SimulateCompletion()
            {
                CurrentState = IReversibleAction.Progress.Completed;
            }

            /// <summary>
            /// Simulates a cancellation notification arriving from an open dialog.
            /// </summary>
            public void SimulateCancellation()
            {
                IsCanceled = true;
            }

            /// <summary>
            /// Reports completion once the simulated modification has been completed.
            /// </summary>
            /// <returns>True if the action is completed; false otherwise.</returns>
            public override bool Update()
            {
                return CurrentState == IReversibleAction.Progress.Completed;
            }

            /// <summary>
            /// Creates a fresh simulated action.
            /// </summary>
            /// <returns>A new simulated action.</returns>
            public override IReversibleAction NewInstance()
            {
                return new SimulatedAction();
            }

            /// <summary>
            /// Returns the Delete action type represented by this test action.
            /// </summary>
            /// <returns>The Delete action type.</returns>
            public override ActionStateType GetActionStateType()
            {
                return ActionStateTypes.Delete;
            }

            /// <summary>
            /// Reverts the simulated modification.
            /// </summary>
            public override void Undo()
            {
                base.Undo();
                IsUndone = true;
            }

            /// <summary>
            /// Reapplies a completed simulated modification and validates the base action contract.
            /// </summary>
            public override void Redo()
            {
                base.Redo();
                IsUndone = false;
            }

            /// <summary>
            /// Returns the identifiers of modified objects.
            /// </summary>
            /// <returns>An empty set because no scene objects are modified.</returns>
            public override HashSet<string> GetChangedObjects()
            {
                return new HashSet<string>();
            }
        }
    }
}
