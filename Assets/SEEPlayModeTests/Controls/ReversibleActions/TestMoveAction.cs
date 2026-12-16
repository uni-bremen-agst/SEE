using NUnit.Framework;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.CityRendering;
using SEE.Game.Operator;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.ReversibleActionHistory;
using SEE.UI;
using SEE.Utils;
using SEE.XR;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Verifies the history effects of the production move action without requiring mouse input or a network host.
    /// Transform changes simulate the result of moving a node; raycasting and graph reparenting are not exercised.
    /// </summary>
    [TestFixture]
    internal sealed class TestMoveAction : TestUI
    {
        /// <summary>
        /// Reflection flags for accessing private instance members of the production actions and history.
        /// </summary>
        private const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// The production history used by GlobalActionHistory.
        /// </summary>
        private ActionHistory history;

        /// <summary>
        /// The production undo stack.
        /// </summary>
        private Stack<IReversibleAction> undoStack;

        /// <summary>
        /// The production redo stack.
        /// </summary>
        private Stack<IReversibleAction> redoStack;

        /// <summary>
        /// The production global history entries.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> globalEntries;

        /// <summary>
        /// The original undo stack entries in top-to-bottom order.
        /// </summary>
        private IReversibleAction[] previousUndoActions;

        /// <summary>
        /// The original redo stack entries in top-to-bottom order.
        /// </summary>
        private IReversibleAction[] previousRedoActions;

        /// <summary>
        /// The original global history entries.
        /// </summary>
        private List<ActionHistory.GlobalHistoryEntry> previousGlobalEntries;

        /// <summary>
        /// The production field controlling whether the history is synchronized over the network.
        /// </summary>
        private FieldInfo syncField;

        /// <summary>
        /// Whether the history was synchronized over the network before the test.
        /// </summary>
        private bool previousSync;

        /// <summary>
        /// Whether the original history has been captured.
        /// </summary>
        private bool historyCaptured;

        /// <summary>
        /// The VR selection flag before the test.
        /// </summary>
        private bool previousSelection;

        /// <summary>
        /// The original parent of the simulated node.
        /// </summary>
        private GameObject parent;

        /// <summary>
        /// The alternative parent used to simulate movement onto another node.
        /// </summary>
        private GameObject otherParent;

        /// <summary>
        /// The object whose placement is changed by the tests.
        /// </summary>
        private GameObject node;

        /// <summary>
        /// Preserves the global history and creates a node with a nonzero initial position.
        /// </summary>
        /// <returns>An enumerator waiting for Unity initialization.</returns>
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
            previousSelection = XRSEEActions.Selected;
            syncField = typeof(ActionHistory).GetField("syncOverNetwork", privateInstance);
            Assert.That(syncField, Is.Not.Null);
            previousSync = (bool)syncField.GetValue(history);
            // Completed test actions must not be broadcast to other clients.
            syncField.SetValue(history, false);
            historyCaptured = true;
            history.CurrentAction?.Stop();
            undoStack.Clear();
            redoStack.Clear();
            globalEntries.Clear();

            parent = new GameObject("Move History Test Parent");
            otherParent = new GameObject("Move History Test Other Parent");
            node = new GameObject("Move History Test Node");
            node.transform.SetParent(parent.transform);
            node.transform.position = new Vector3(1f, 2f, 3f);
            yield return null;
        }

        /// <summary>
        /// Restores the global history and destroys the test objects, including after failed assertions.
        /// </summary>
        /// <returns>An enumerator waiting for Unity to destroy the objects.</returns>
        [UnityTearDown]
        public IEnumerator TearDownHistory()
        {
            if (historyCaptured)
            {
                history.CurrentAction?.Stop();
                RestoreStack(undoStack, previousUndoActions);
                RestoreStack(redoStack, previousRedoActions);
                globalEntries.Clear();
                globalEntries.AddRange(previousGlobalEntries);
                history.CurrentAction?.Start();
                XRSEEActions.Selected = previousSelection;
                syncField.SetValue(history, previousSync);
                historyCaptured = false;
            }

            UnityEngine.Object.Destroy(node);
            UnityEngine.Object.Destroy(parent);
            UnityEngine.Object.Destroy(otherParent);
            yield return null;
        }

        /// <summary>
        /// Verifies that picking up a node does not invalidate Redo or report a changed object.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UnchangedPickupPreservesRedo()
        {
            SimulatedAction undone = PrepareRedo();
            MoveAction move = PrepareMove();

            Assert.That(IsGrabbed(move), Is.True);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(move.GetChangedObjects(), Is.Empty);
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            yield return null;
        }

        /// <summary>
        /// Verifies that placing an unchanged node leaves no undoable move behind.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UnchangedDropDoesNotCreateUndoEntry()
        {
            SimulatedAction undone = PrepareRedo();
            MoveAction move = PrepareMove();
            Vector3 position = node.transform.position;

            Assert.That(FinishMovement(move), Is.False);
            Assert.That(IsGrabbed(move), Is.False);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(node.transform.position, Is.EqualTo(position));
            Assert.That(node.transform.parent, Is.SameAs(parent.transform));
            history.Execute(new SimulatedAction());
            Assert.That(history.UndoCount(), Is.EqualTo(1));
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            yield return null;
        }

        /// <summary>
        /// Verifies that switching tools releases an unchanged grabbed node without discarding Redo.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator UnchangedPickupIsReleasedWhenStopped()
        {
            SimulatedAction undone = PrepareRedo();
            MoveAction move = PrepareMove();
            history.Execute(new SimulatedAction());

            Assert.That(IsGrabbed(move), Is.False);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(history.UndoCount(), Is.EqualTo(1));
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            yield return null;
        }

        /// <summary>
        /// Verifies that an actual transform change immediately invalidates Redo before placement.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator MovementInvalidatesRedo()
        {
            PrepareRedo();
            MoveAction move = PrepareMove();
            MoveNode(move, node.transform.position + Vector3.right, parent.transform);

            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(move.GetChangedObjects(), Does.Contain(node.name));
            yield return null;
        }

        /// <summary>
        /// Verifies that moving a node onto a different parent invalidates Redo and retains the placement on drop.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator MoveToDifferentParentInvalidatesRedo()
        {
            PrepareRedo();
            MoveAction move = PrepareMove();
            Vector3 target = node.transform.position + Vector3.forward;
            MoveNode(move, target, otherParent.transform);

            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.NextRedoAction, Is.Null);
            Assert.That(FinishMovement(move), Is.True);
            Assert.That(node.transform.parent, Is.SameAs(otherParent.transform));
            Assert.That(node.transform.position, Is.EqualTo(target));
            yield return null;
        }

        /// <summary>
        /// Verifies that resuming a move without a further transform change preserves Redo.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResumedMovePreservesRedoWithoutFurtherChange()
        {
            MoveAction move = PrepareMove();
            MoveNode(move, node.transform.position + Vector3.right, parent.transform);
            SimulatedAction undone = InterruptAndResume(move);
            MoveNode(move, node.transform.position, parent.transform);

            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            yield return null;
        }

        /// <summary>
        /// Verifies that a further movement after resumption invalidates the newly available Redo.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ResumedMoveInvalidatesRedoOnFurtherChange()
        {
            MoveAction move = PrepareMove();
            MoveNode(move, node.transform.position + Vector3.right, parent.transform);
            InterruptAndResume(move);
            MoveNode(move, node.transform.position + Vector3.forward, parent.transform);

            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.InProgress));
            Assert.That(history.NextRedoAction, Is.Null);
            yield return null;
        }

        /// <summary>
        /// Verifies that a completed move reports the changed object even after releasing it.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator CompletedMoveReportsChangedObject()
        {
            MoveAction move = PrepareMove();
            MoveNode(move, node.transform.position + Vector3.right, parent.transform);

            Assert.That(FinishMovement(move), Is.True);
            Assert.That(IsGrabbed(move), Is.False);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.Completed));
            Assert.That(move.GetChangedObjects(), Is.EquivalentTo(new[] { node.name }));
            yield return null;
        }

        /// <summary>
        /// Verifies that returning to the original placement leaves no undoable move and does not restore Redo.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ReturningToOriginalPlacementHasNoEffect()
        {
            PrepareRedo();
            MoveAction move = PrepareMove();
            Vector3 originalPosition = node.transform.position;
            MoveNode(move, originalPosition + Vector3.right, parent.transform);
            MoveNode(move, originalPosition, parent.transform);

            Assert.That(FinishMovement(move), Is.False);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(move.GetChangedObjects(), Is.Empty);
            Assert.That(history.NextRedoAction, Is.Null);
            yield return null;
        }

        /// <summary>
        /// Verifies that an unchanged mouse position does not permit the first desktop movement step.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator StationaryPointerDoesNotStartMovement()
        {
            SimulatedAction undone = PrepareRedo();
            Vector2 pickupPosition = Input.mousePosition;
            MoveAction move = PrepareMove();

            Assert.That((bool)InvokeMoveMethod(move, "HasMovementInput", pickupPosition), Is.False);
            Assert.That((bool)InvokeMoveMethod(move, "HasMovementInput", pickupPosition), Is.False);
            Assert.That(FinishMovement(move), Is.False);
            Assert.That(move.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            yield return null;
        }

        /// <summary>
        /// Verifies that mouse movement enables dragging and that returning the pointer does not block it again.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator MovingPointerEnablesMovement()
        {
            SimulatedAction undone = PrepareRedo();
            Vector2 pickupPosition = Input.mousePosition;
            MoveAction move = PrepareMove();

            Assert.That((bool)InvokeMoveMethod(move, "HasMovementInput", pickupPosition), Is.False);
            Assert.That((bool)InvokeMoveMethod(move, "HasMovementInput", pickupPosition + Vector2.right), Is.True);
            Assert.That((bool)InvokeMoveMethod(move, "HasMovementInput", pickupPosition), Is.True);
            Assert.That(history.NextRedoAction, Is.SameAs(undone));
            MoveNode(move, node.transform.position + Vector3.right, parent.transform);
            Assert.That(history.NextRedoAction, Is.Null);
            yield return null;
        }

        /// <summary>
        /// Verifies that Redo moves a recreated node to the recorded position and parent.
        /// </summary>
        /// <returns>An enumerator waiting for destruction and movement.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator RedoMovesRecreatedNode()
        {
            node.name = System.Guid.NewGuid().ToString();
            Vector3 originalPosition = node.transform.position;
            Vector3 targetPosition = originalPosition + Vector3.right;
            string nodeID = node.name;

            MoveAction move = PrepareMove();
            MoveNode(move, targetPosition, otherParent.transform);
            Assert.That(FinishMovement(move), Is.True);

            GameObject cityObject = null;
            GameObject networkManagerObject = null;
            try
            {
                UnityEngine.Object.Destroy(node);
                yield return null;
                Assert.That(node == null, Is.True);

                const string nodeType = "Class";
                cityObject = new GameObject("Move redo test city") { tag = Tags.CodeCity };
                SEECity city = cityObject.AddComponent<SEECity>();
                city.NodeTypes[nodeType] = new VisualNodeAttributes();
                city.EdgeLayoutSettings.Kind = EdgeLayoutKind.None;
                city.BaseAnimationDuration = 0.1f;
                yield return null;

                Graph graph = new("", "Move redo test graph");
                Node root = new() { ID = System.Guid.NewGuid().ToString(), Type = Graph.RootType };
                Node source = new() { ID = parent.name, Type = nodeType };
                Node target = new() { ID = otherParent.name, Type = nodeType };
                Node recreated = new() { ID = nodeID, Type = nodeType, SourceName = "Recreated node" };
                graph.AddNode(root);
                graph.AddNode(source);
                graph.AddNode(target);
                graph.AddNode(recreated);
                root.AddChild(source);
                root.AddChild(target);
                source.AddChild(recreated);
                graph.FinalizeNodeHierarchy();

                parent.tag = Tags.Node;
                parent.AddComponent<NodeRef>().Value = source;
                parent.transform.SetParent(cityObject.transform, false);
                otherParent.tag = Tags.Node;
                otherParent.AddComponent<NodeRef>().Value = target;
                otherParent.transform.SetParent(cityObject.transform, false);

                GraphRenderer renderer = new(city, graph);
                node = renderer.DrawNode(recreated);
                node.transform.SetParent(parent.transform, false);
                node.transform.position = originalPosition;
                Portal.SetInfinitePortal(node);
                yield return null;

                if (NetworkManager.Singleton == null)
                {
                    networkManagerObject = new GameObject("NetworkManager");
                    networkManagerObject.AddComponent<NetworkManager>();
                }

                // On master, an offline action may log an expected error when broadcasting.
                if (!Network.ActionNetworkInst.IsValueCreated)
                {
                    LogAssert.Expect(LogType.Error, new Regex("There is no game object named Server"));
                }
                else if (Network.ActionNetworkInst.Value != null)
                {
                    const string message = "Rpc methods can only be invoked after starting the NetworkManager!";
                    LogAssert.Expect(LogType.Error, message);
                    LogAssert.Expect(LogType.Error, message);
                }

                move.Redo();

                Assert.That(node.GetComponent<NodeOperator>().TargetPosition, Is.EqualTo(targetPosition));
                Assert.That(node.transform.parent, Is.SameAs(otherParent.transform));
                Assert.That(recreated.Parent, Is.SameAs(target));
                yield return new WaitForSeconds(0.3f);
                Assert.That(Vector3.Distance(node.transform.position, targetPosition), Is.LessThan(0.001f));
            }
            finally
            {
                if (node != null)
                {
                    Destroyer.Destroy(node);
                    node = null;
                }
                UnityEngine.Object.Destroy(cityObject);
                UnityEngine.Object.Destroy(networkManagerObject);
            }
        }

        /// <summary>
        /// Creates a completed action and undoes it to provide a redo entry.
        /// Interrupted actions cannot serve this purpose because they are not redoable.
        /// </summary>
        /// <returns>The action at the top of the redo stack.</returns>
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
        /// Activates the production move action and invokes its normal pickup logic.
        /// </summary>
        /// <returns>The active move action.</returns>
        private MoveAction PrepareMove()
        {
            MoveAction move = new MoveAction();
            history.Execute(move);
            InvokeMoveMethod(move, "BeginMovement", node);
            return move;
        }

        /// <summary>
        /// Simulates the result of a movement and invokes the production effect reporting logic.
        /// </summary>
        /// <param name="move">The active move action.</param>
        /// <param name="position">The resulting world-space position.</param>
        /// <param name="targetParent">The resulting game-object parent.</param>
        private void MoveNode(MoveAction move, Vector3 position, Transform targetParent)
        {
            Vector3 previousPosition = node.transform.position;
            Transform previousParent = node.transform.parent;
            node.transform.SetParent(targetParent);
            node.transform.position = position;
            InvokeMoveMethod(move, "ReportMovement", previousPosition, previousParent);
        }

        /// <summary>
        /// Interrupts a move with another action and resumes it by undoing that action.
        /// </summary>
        /// <param name="move">The move action to resume.</param>
        /// <returns>The newly undone action.</returns>
        private SimulatedAction InterruptAndResume(MoveAction move)
        {
            SimulatedAction undone = PrepareRedo();
            Assert.That(history.CurrentAction, Is.SameAs(move));
            Assert.That(IsGrabbed(move), Is.True);
            return undone;
        }

        /// <summary>
        /// Invokes the production placement logic without relying on mouse release timing.
        /// </summary>
        /// <param name="move">The active move action.</param>
        /// <returns>True if the move has completed with an effect.</returns>
        private static bool FinishMovement(MoveAction move)
        {
            return (bool)InvokeMoveMethod(move, "FinishMovement");
        }

        /// <summary>
        /// Reads the actual grab flag of the production move action.
        /// </summary>
        /// <param name="move">The action whose grab flag is queried.</param>
        /// <returns>True if the action is holding an object.</returns>
        private static bool IsGrabbed(MoveAction move)
        {
            FieldInfo field = typeof(MoveAction).GetField("grabbedObject", privateInstance);
            Assert.That(field, Is.Not.Null);
            object grabbed = field.GetValue(move);
            PropertyInfo property = grabbed.GetType().GetProperty("IsGrabbed", privateInstance);
            Assert.That(property, Is.Not.Null);
            return (bool)property.GetValue(grabbed);
        }

        /// <summary>
        /// Invokes a private production method without modifying its accessibility for tests.
        /// </summary>
        /// <param name="move">The production move action.</param>
        /// <param name="name">The name of the method to invoke.</param>
        /// <param name="arguments">The arguments passed to the production method.</param>
        /// <returns>The method result, or null for a void method.</returns>
        private static object InvokeMoveMethod(MoveAction move, string name, params object[] arguments)
        {
            MethodInfo method = typeof(MoveAction).GetMethod(name, privateInstance);
            Assert.That(method, Is.Not.Null, name);
            return method.Invoke(move, arguments);
        }

        /// <summary>
        /// Retrieves one of the private stacks of the production action history.
        /// </summary>
        /// <param name="name">The name of the history property.</param>
        /// <returns>The requested history stack.</returns>
        private Stack<IReversibleAction> GetHistoryStack(string name)
        {
            PropertyInfo property = typeof(ActionHistory).GetProperty(name, privateInstance);
            Assert.That(property, Is.Not.Null);
            return (Stack<IReversibleAction>)property.GetValue(history);
        }

        /// <summary>
        /// Restores a history stack from a snapshot stored in top-to-bottom order.
        /// </summary>
        /// <param name="stack">The stack to restore.</param>
        /// <param name="snapshot">The previously stored entries.</param>
        private static void RestoreStack(Stack<IReversibleAction> stack, IReversibleAction[] snapshot)
        {
            stack.Clear();
            for (int i = snapshot.Length - 1; i >= 0; i--)
            {
                stack.Push(snapshot[i]);
            }
        }

        /// <summary>
        /// A completable action used to construct redo entries without changing scene objects.
        /// </summary>
        private sealed class SimulatedAction : AbstractPlayerAction
        {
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
            public override bool Update() => CurrentState == IReversibleAction.Progress.Completed;

            /// <inheritdoc/>
            public override IReversibleAction NewInstance() => new SimulatedAction();

            /// <inheritdoc/>
            public override ActionStateType GetActionStateType() => ActionStateTypes.Delete;

            /// <inheritdoc/>
            public override HashSet<string> GetChangedObjects() => new HashSet<string>();
        }
    }
}
