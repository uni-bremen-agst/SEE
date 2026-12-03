using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using SEE.ReversibleActionHistory;
using SEE.UI;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Verifies that resize drag notifications affect the real global history before mouse release.
    /// Tests use the production resize action but invoke its drag callback directly to avoid input timing.
    /// </summary>
    [TestFixture]
    internal sealed class TestResizeNodeDragHistory : TestUI
    {
        /// <summary>
        /// Reflection flags for private instance members used to simulate resize callbacks.
        /// </summary>
        private const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// The production history shared with the resize action.
        /// </summary>
        private ActionHistory history;

        /// <summary>
        /// The original undo history, preserved for test isolation.
        /// </summary>
        private IReversibleAction[] previousUndoActions;

        /// <summary>
        /// The original redo history, preserved for test isolation.
        /// </summary>
        private IReversibleAction[] previousRedoActions;

        /// <summary>
        /// The original global entries, preserved for test isolation.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> previousGlobalEntries;

        /// <summary>
        /// The actual undo stack in the global history.
        /// </summary>
        private Stack<IReversibleAction> undoStack;

        /// <summary>
        /// The actual redo stack in the global history.
        /// </summary>
        private Stack<IReversibleAction> redoStack;

        /// <summary>
        /// The actual network-synchronized history entries.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> globalEntries;

        /// <summary>
        /// The production field controlling whether the history is synchronized over the network.
        /// </summary>
        private FieldInfo syncField;

        /// <summary>
        /// Whether the history was synchronized over the network before the test.
        /// </summary>
        private bool previousSync;

        /// <summary>
        /// Node whose transform is modified during each simulated drag.
        /// </summary>
        private GameObject node;

        /// <summary>
        /// Isolates global history state and creates a node for transform comparisons.
        /// </summary>
        /// <returns>An enumerator waiting for Unity test initialization.</returns>
        [UnitySetUp]
        public IEnumerator SetUpHistory()
        {
            FieldInfo historyField = typeof(GlobalActionHistory).GetField(
                "history", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(historyField, Is.Not.Null);
            history = (ActionHistory)historyField.GetValue(null);

            undoStack = GetHistoryStack("UndoHistory");
            redoStack = GetHistoryStack("RedoHistory");
            FieldInfo entriesField = typeof(ActionHistory).GetField("globalHistory", privateInstance);
            Assert.That(entriesField, Is.Not.Null);
            globalEntries = (List<ActionHistory.GlobalHistoryEntry>)entriesField.GetValue(history);

            previousUndoActions = undoStack.ToArray();
            previousRedoActions = redoStack.ToArray();
            previousGlobalEntries = new List<ActionHistory.GlobalHistoryEntry>(globalEntries);

            syncField = typeof(ActionHistory).GetField("syncOverNetwork", privateInstance);
            Assert.That(syncField, Is.Not.Null);
            previousSync = (bool)syncField.GetValue(history);
            // Completed test actions must not be broadcast to other clients.
            syncField.SetValue(history, false);

            history.CurrentAction?.Stop();
            undoStack.Clear();
            redoStack.Clear();
            globalEntries.Clear();

            node = new GameObject("Resize History Test Node");
            yield return null;
        }

        /// <summary>
        /// Restores the original history and destroys the test node even if an assertion fails.
        /// </summary>
        /// <returns>An enumerator waiting for the test node's destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDownHistory()
        {
            history.CurrentAction?.Stop();
            RestoreStack(undoStack, previousUndoActions);
            RestoreStack(redoStack, previousRedoActions);
            globalEntries.Clear();
            globalEntries.AddRange(previousGlobalEntries);
            syncField?.SetValue(history, previousSync);

            if (node != null)
            {
                UnityEngine.Object.Destroy(node);
            }

            history.CurrentAction?.Start();
            yield return null;
        }

        /// <summary>
        /// Verifies that an unchanged resize notification does not discard a previously undone action.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UnchangedResizePreservesRedo()
        {
            SimulatedAction undoneAction = PrepareRedo();
            ResizeNodeAction resize = PrepareResize();

            NotifyResizeChanging(resize);

            Assert.That(resize.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(history.NextRedoAction, Is.SameAs(undoneAction));
            Assert.That(resize.GetChangedObjects(), Is.Empty);
            yield return null;
        }

        /// <summary>
        /// Verifies that the first actual drag invalidates redo before the resize step is finalized.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator DragInvalidatesRedoBeforeMouseRelease()
        {
            PrepareRedo();
            ResizeNodeAction resize = PrepareResize();

            node.transform.localScale = new Vector3(1.5f, 1f, 1f);
            NotifyResizeChanging(resize);

            Assert.That(resize.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(resize.GetChangedObjects(), Does.Contain(node.name));
            yield return null;
        }

        /// <summary>
        /// Verifies that another actual change invalidates redo after an interrupted resize is resumed.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResumedResizeInvalidatesRedoOnFurtherChange()
        {
            ResizeNodeAction resize = PrepareResize();
            node.transform.localScale = new Vector3(1.5f, 1f, 1f);
            NotifyResizeChanging(resize);

            SimulatedAction secondAction = PrepareRedo();

            Assert.That(history.CurrentAction, Is.SameAs(resize));
            Assert.That(history.NextRedoAction, Is.SameAs(secondAction));

            node.transform.localScale = new Vector3(2f, 1f, 1f);
            NotifyResizeChanging(resize);

            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(resize.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            yield return null;
        }

        /// <summary>
        /// Creates a redoable completed action without modifying real scene objects.
        /// Interrupted actions cannot serve this purpose because they are not redoable.
        /// </summary>
        /// <returns>The action retained at the top of the redo stack.</returns>
        private SimulatedAction PrepareRedo()
        {
            SimulatedAction action = new SimulatedAction();
            history.Execute(action);
            action.SimulateCompletion();
            history.Update();
            history.Undo();
            Assert.That(history.NextRedoAction, Is.SameAs(action));
            return action;
        }

        /// <summary>
        /// Starts the real resize action and initializes its original transform snapshot.
        /// The gizmo's mouse input is intentionally replaced by direct notification in these tests.
        /// </summary>
        /// <returns>The active resize action.</returns>
        private ResizeNodeAction PrepareResize()
        {
            ResizeNodeAction action = new ResizeNodeAction();
            history.Execute(action);

            Type mementoType = typeof(ResizeNodeAction).GetNestedType("Memento", BindingFlags.NonPublic);
            Assert.That(mementoType, Is.Not.Null);
            object memento = Activator.CreateInstance(mementoType, new object[] { node });
            FieldInfo mementoField = typeof(ResizeNodeAction).GetField("memento", privateInstance);
            Assert.That(mementoField, Is.Not.Null);
            mementoField.SetValue(action, memento);
            return action;
        }

        /// <summary>
        /// Invokes the production drag callback with the node's current transform.
        /// </summary>
        /// <param name="action">The active resize action.</param>
        private void NotifyResizeChanging(ResizeNodeAction action)
        {
            MethodInfo method = typeof(ResizeNodeAction).GetMethod("OnResizeChanging", privateInstance);
            Assert.That(method, Is.Not.Null);
            method.Invoke(action, new object[] { node.transform.localScale, node.transform.position });
        }

        /// <summary>
        /// Reads one of the two private history stacks.
        /// </summary>
        /// <param name="name">The history property name.</param>
        /// <returns>The requested stack.</returns>
        private Stack<IReversibleAction> GetHistoryStack(string name)
        {
            PropertyInfo property = typeof(ActionHistory).GetProperty(name, privateInstance);
            Assert.That(property, Is.Not.Null);
            return (Stack<IReversibleAction>)property.GetValue(history);
        }

        /// <summary>
        /// Restores a history stack without changing the previously stored action order.
        /// </summary>
        /// <param name="stack">The stack to restore.</param>
        /// <param name="snapshot">Actions saved from top to bottom.</param>
        private static void RestoreStack(Stack<IReversibleAction> stack, IReversibleAction[] snapshot)
        {
            stack.Clear();
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                stack.Push(snapshot[i]);
            }
        }

        /// <summary>
        /// Provides a completable reversible action for constructing redo history entries.
        /// </summary>
        private sealed class SimulatedAction : AbstractPlayerAction
        {
            /// <summary>
            /// Initializes the action without an effect.
            /// </summary>
            public override void Awake()
            {
                CurrentState = IReversibleAction.Progress.NoEffect;
            }

            /// <summary>
            /// Simulates a completed effect that can be undone and redone.
            /// </summary>
            public void SimulateCompletion()
            {
                CurrentState = IReversibleAction.Progress.Completed;
            }

            /// <summary>
            /// Reports completion once the simulated effect has been completed.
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
            /// Returns the simulated action's type.
            /// </summary>
            /// <returns>The Delete action type.</returns>
            public override ActionStateType GetActionStateType()
            {
                return ActionStateTypes.Delete;
            }

            /// <summary>
            /// Reports no changed scene objects because this action has no real effect.
            /// </summary>
            /// <returns>An empty set of object identifiers.</returns>
            public override HashSet<string> GetChangedObjects()
            {
                return new HashSet<string>();
            }
        }
    }
}
