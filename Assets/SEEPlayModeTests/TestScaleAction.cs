using NUnit.Framework;
using SEE.Controls.ReversibleActions;
using SEE.Controls.ReversibleActions.Drawable;
using SEE.Game;
using SEE.Game.Drawable;
using SEE.Game.Drawable.Configurations;
using SEE.Game.Drawable.Line;
using SEE.Game.Drawable.ValueHolders;
using SEE.Net.Actions.Drawable;
using SEE.UI.Drawable;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Regression tests for the scale and position restored by drawable scaling operations.
    /// </summary>
    internal class TestScaleAction : TestSEEGame
    {
        /// <summary>
        /// Verifies that undo and redo restore the scale and position after a border correction.
        /// </summary>
        /// <returns>An enumerator that completes after checking both transform values.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestUndoRedoWithBorderCorrection()
        {
            yield return VerifyScale(changeScale: true, correctPosition: true, collision: false, stop: false);
        }

        /// <summary>
        /// Verifies that undo and redo restore only the scale when the operation did not change the position.
        /// </summary>
        /// <returns>An enumerator that completes after checking the scale and the preserved position.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestUndoRedoWithoutBorderCorrection()
        {
            yield return VerifyScale(changeScale: true, correctPosition: false, collision: false, stop: false);
        }

        /// <summary>
        /// Verifies that a border correction remains undoable when the initial scale is restored before completion.
        /// </summary>
        /// <returns>An enumerator that completes after checking the position changes.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestUndoRedoPositionOnly()
        {
            yield return VerifyScale(changeScale: false, correctPosition: true, collision: false, stop: false);
        }

        /// <summary>
        /// Verifies that a scaling operation cannot complete until the border collision has been resolved.
        /// </summary>
        /// <returns>An enumerator that completes after checking completion, undo and redo.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestFinishAfterBorderCollision()
        {
            yield return VerifyScale(changeScale: true, correctPosition: true, collision: true, stop: false);
        }

        /// <summary>
        /// Verifies that stopping an unfinished scaling operation restores its original scale and position.
        /// </summary>
        /// <returns>An enumerator that completes after checking the restored transform.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestStopDuringBorderCollision()
        {
            yield return VerifyScale(changeScale: true, correctPosition: true, collision: true, stop: true);
        }

        /// <summary>
        /// Verifies that an operation without a final scale or position change does not complete.
        /// </summary>
        /// <returns>An enumerator that completes after checking the unchanged action state.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestNoChange()
        {
            yield return VerifyScale(changeScale: false, correctPosition: false, collision: false, stop: false);
        }

        /// <summary>
        /// Exercises the production finish, undo, redo and stop logic on an actual drawable line.
        /// Simulates selection and collision state independently of mouse input and physics timing.
        /// </summary>
        /// <param name="changeScale">Whether the final scale differs from the original scale.</param>
        /// <param name="correctPosition">Whether to apply a border correction.</param>
        /// <param name="collision">Whether a collision prevents the first completion attempt.</param>
        /// <param name="stop">Whether to stop the operation instead of resolving that collision.</param>
        /// <returns>An enumerator that completes after checking the action and object state.</returns>
        private static IEnumerator VerifyScale(bool changeScale, bool correctPosition, bool collision, bool stop)
        {
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null);
            Assert.That(surface != null, Is.True, "No initialized drawable surface was found.");
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            GameObject line = null;
            GameObject border = null;
            try
            {
                line = CreateLine(surface);
                Vector3 initialScale = line.transform.localScale;
                Vector3 initialPosition = line.transform.localPosition;
                ScaleAction action = new();

                // Simulate the selection and the initial state captured by ScaleAction.SelectObject.
                SetField(action, "selectedObj", line);
                SetField(action, "surface", surface);
                SetField(action, "oldScale", initialScale);
                SetField(action, "oldPosition", initialPosition);
                FieldInfo progress = typeof(ScaleAction).GetField("progressState",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.That(progress, Is.Not.Null);
                progress.SetValue(action, System.Enum.Parse(progress.FieldType, "Finish"));
                CollisionController controller = line.AddComponent<CollisionController>();

                GameScaler.SetScale(line, new Vector3(2f, 2f, 1f));
                if (correctPosition)
                {
                    border = new GameObject("TestScaleBorder") { tag = Tags.Right };
                    BorderTriggerController borderController = border.AddComponent<BorderTriggerController>();
                    MethodInfo moveBack = typeof(BorderTriggerController).GetMethod("MoveBack",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.That(moveBack, Is.Not.Null);
                    moveBack.Invoke(borderController, new object[]
                    {
                        line, surface, GameFinder.GetDrawableSurfaceParentName(surface)
                    });
                    Assert.That(line.transform.localPosition, Is.Not.EqualTo(initialPosition));
                }
                if (!changeScale)
                {
                    GameScaler.SetScale(line, initialScale);
                }

                MethodInfo finish = typeof(ScaleAction).GetMethod("Finish",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(finish, Is.Not.Null);

                if (collision)
                {
                    SetField(controller, "isInCollision", true);
                    Assert.That((bool)finish.Invoke(action, null), Is.False);
                    Assert.That(action.CurrentProgress(), Is.Not.EqualTo(IReversibleAction.Progress.Completed));
                    if (!stop)
                    {
                        controller.SetCollisionToFalse();
                    }
                }

                // Capture the state that must be restored by redo.
                Vector3 finalScale = line.transform.localScale;
                Vector3 finalPosition = line.transform.localPosition;
                bool changed = changeScale || correctPosition;
                if (stop)
                {
                    action.Stop();
                    Assert.That(line.transform.localScale, Is.EqualTo(initialScale));
                    Assert.That(line.transform.localPosition, Is.EqualTo(initialPosition));
                    Assert.That(progress.GetValue(action).ToString(), Is.EqualTo("SelectObject"));
                }
                else
                {
                    Assert.That((bool)finish.Invoke(action, null), Is.EqualTo(changed));
                    if (changed)
                    {
                        Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.Completed));
                        action.Stop();
                        Assert.That(line.transform.localScale, Is.EqualTo(finalScale));
                        Assert.That(line.transform.localPosition, Is.EqualTo(finalPosition));

                        if (!correctPosition)
                        {
                            // A later position change is not part of this scale action.
                            finalPosition += Vector3.right * 0.02f;
                            GameMoveRotator.SetPosition(line, finalPosition, false);
                            initialPosition = finalPosition;
                        }

                        for (int i = 0; i < 2; i++)
                        {
                            action.Undo();
                            Assert.That(line.transform.localScale, Is.EqualTo(initialScale));
                            Assert.That(line.transform.localPosition, Is.EqualTo(initialPosition));
                            action.Redo();
                            Assert.That(line.transform.localScale, Is.EqualTo(finalScale));
                            Assert.That(line.transform.localPosition, Is.EqualTo(finalPosition));
                        }
                    }
                    else
                    {
                        Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
                        Assert.That(line.transform.localScale, Is.EqualTo(initialScale));
                        Assert.That(line.transform.localPosition, Is.EqualTo(initialPosition));
                        Assert.That(progress.GetValue(action).ToString(), Is.EqualTo("SelectObject"));
                    }
                }

                yield return null;
                Assert.That(line.GetComponent<CollisionController>() == null, Is.True);
            }
            finally
            {
                Object.Destroy(border);
                Object.Destroy(line);
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
                ScaleAction.Reset();
            }
        }

        /// <summary>
        /// Creates a line on the initialized drawable surface using the normal network action implementation.
        /// </summary>
        /// <param name="surface">The drawable surface on which the line is created.</param>
        /// <returns>The created line.</returns>
        private static GameObject CreateLine(GameObject surface)
        {
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            Vector3[] positions = { Vector3.zero, new(0.1f, 0f, 0f), new(0.1f, 0.1f, 0f) };
            LineConf configuration = new()
            {
                ID = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N"),
                Position = Vector3.zero,
                EulerAngles = Vector3.zero,
                Scale = Vector3.one,
                OrderInLayer = holder.OrderInLayer,
                AssociatedPage = holder.CurrentPage,
                RendererPositions = positions,
                OriginalStartAnchor = positions[0],
                OriginalEndAnchor = positions[2],
                ColorKind = ColorKind.Monochrome,
                PrimaryColor = Color.red,
                Thickness = 0.005f,
                LineKind = LineKind.Solid,
                Tiling = 1f,
                LineCapStart = LineCapConf.CreateNone(),
                LineCapEnd = LineCapConf.CreateNone()
            };
            new DrawNetAction(surface.name, GameFinder.GetDrawableSurfaceParentName(surface), configuration)
                .ExecuteOnClient();
            GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID);
            Assert.That(line != null, Is.True, "The test line was not created.");
            return line;
        }

        /// <summary>
        /// Sets a private field to simulate user selection or collision state in a deterministic test.
        /// </summary>
        /// <param name="target">The instance containing the field.</param>
        /// <param name="name">The name of the private field.</param>
        /// <param name="value">The value to assign.</param>
        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"The field {name} is missing.");
            field.SetValue(target, value);
        }
    }
}
