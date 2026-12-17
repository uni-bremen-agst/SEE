using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.UI;
using SEE.UI.Notification;
using SEE.Utils;

namespace SEE.Controls.ReversibleActions
{
    /// <summary>
    /// Verifies the notifications and selection handling of <see cref="AddEdgeAction"/>.
    /// The tests call the action's life-cycle methods directly instead of going through the
    /// global history. Key presses for unselection and cancellation cannot be simulated
    /// because they are read through Unity's legacy input manager; creating an actual edge
    /// requires a rendered code city and is not exercised either.
    /// </summary>
    [TestFixture]
    internal sealed class TestAddEdgeAction : TestUI
    {
        /// <summary>
        /// Reflection flags for accessing private instance members of <see cref="AddEdgeAction"/>.
        /// </summary>
        private const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>
        /// Title of the initial instruction of the regular New Edge tool.
        /// </summary>
        private const string sourceHint = "Select source";

        /// <summary>
        /// Title of the instruction shown once a source node is selected.
        /// </summary>
        private const string targetHint = "Select target";

        /// <summary>
        /// Title of the notification shown when a selected source is cleared.
        /// </summary>
        private const string selectionCleared = "Selection cleared";

        /// <summary>
        /// The action under test; stopped during teardown so that it no longer
        /// listens to hovering events.
        /// </summary>
        private AddEdgeAction action;

        /// <summary>
        /// The source node used by the test; null if none was created.
        /// </summary>
        private GameObject source;

        /// <summary>
        /// The target node used by the test; null if none was created.
        /// </summary>
        private GameObject target;

        /// <summary>
        /// The value of <see cref="AsyncUtils.MainThreadId"/> before the test.
        /// </summary>
        private int previousMainThreadId;

        /// <summary>
        /// Declares the test thread as Unity's main thread. Notifications are shown only
        /// on the main thread, whose identifier is normally set when the network starts,
        /// which does not happen in the test scene.
        /// </summary>
        [SetUp]
        public void SetUpMainThread()
        {
            previousMainThreadId = AsyncUtils.MainThreadId;
            AsyncUtils.MainThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        /// <summary>
        /// Stops the action and destroys the test nodes, including after failed assertions.
        /// Restores the previous main-thread identifier.
        /// </summary>
        /// <returns>An enumerator waiting for Unity to destroy the objects.</returns>
        [UnityTearDown]
        public IEnumerator TearDownAction()
        {
            AsyncUtils.MainThreadId = previousMainThreadId;
            action?.Stop();
            action = null;
            if (source != null)
            {
                UnityEngine.Object.Destroy(source);
            }
            if (target != null)
            {
                UnityEngine.Object.Destroy(target);
            }
            yield return null;
        }

        /// <summary>
        /// Verifies that the regular New Edge tool asks for a source node once and
        /// does not repeat the instruction in later frames.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator RegularToolShowsSourceHintOnce()
        {
            action = StartAction(AddEdgeAction.CreateReversibleAction());

            Assert.That(action.Update(), Is.False);
            Assert.That(CountNotifications(sourceHint), Is.EqualTo(1));

            Assert.That(action.Update(), Is.False);
            Assert.That(CountNotifications(sourceHint), Is.EqualTo(1));
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            yield return null;
        }

        /// <summary>
        /// Verifies that the instance following a completed edge does not repeat the
        /// initial instruction, because the user is already working with the tool.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator FollowUpInstanceShowsNoSourceHint()
        {
            IReversibleAction completed = AddEdgeAction.CreateReversibleAction();
            action = StartAction(completed.NewInstance());

            Assert.That(action, Is.Not.SameAs(completed));
            Assert.That(action.Update(), Is.False);
            Assert.That(CountNotifications(sourceHint), Is.EqualTo(0));
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            yield return null;
        }

        /// <summary>
        /// Verifies that an edge started from the context menu asks only for the target,
        /// because its source is already given, and keeps that source while waiting.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ContextMenuExecutionShowsOnlyTargetHint()
        {
            source = new GameObject("Add Edge Test Source");
            action = StartAction(AddEdgeAction.CreateReversibleAction());

            action.ContextMenuExecution(source);
            Assert.That(action.Update(), Is.False);

            Assert.That(CountNotifications(targetHint), Is.EqualTo(1));
            Assert.That(CountNotifications(sourceHint), Is.EqualTo(0));
            Assert.That(GetField("from"), Is.SameAs(source));
            Assert.That(action.IsCanceled, Is.False);
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            yield return null;
        }

        /// <summary>
        /// Verifies that a selected source is kept without user input and that neither
        /// the initial instruction nor a cleared selection is reported.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator SelectedSourceIsKeptWithoutInput()
        {
            source = new GameObject("Add Edge Test Source");
            action = StartAction(AddEdgeAction.CreateReversibleAction());
            SetField("from", source);

            Assert.That(action.Update(), Is.False);

            Assert.That(GetField("from"), Is.SameAs(source));
            Assert.That(CountNotifications(sourceHint), Is.EqualTo(0));
            Assert.That(CountNotifications(selectionCleared), Is.EqualTo(0));
            yield return null;
        }

        /// <summary>
        /// Verifies that a failed edge creation is reported, has no effect, and clears
        /// source and target so that the user can try again with other nodes.
        /// The nodes are not contained in a code city, so the edge cannot be created.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator FailedEdgeCreationAllowsAnotherAttempt()
        {
            source = new GameObject("Add Edge Test Source");
            target = new GameObject("Add Edge Test Target");
            action = StartAction(AddEdgeAction.CreateReversibleAction());
            SetField("from", source);
            SetField("to", target);

            // The failure is reported as an error notification and logged as an exception.
            LogAssert.Expect(LogType.Error, new Regex("^New edge: An edge could not be created"));
            LogAssert.Expect(LogType.Exception, new Regex("code city for the new edge"));
            Assert.That(action.Update(), Is.False);

            Assert.That(CountNotifications("New edge"), Is.EqualTo(1));
            Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
            Assert.That(GetField("from"), Is.Null);
            Assert.That(GetField("to"), Is.Null);
            Assert.That(action.IsCanceled, Is.False);

            // The next attempt begins without a selected source and without a repeated failure.
            Assert.That(action.Update(), Is.False);
            Assert.That(CountNotifications("New edge"), Is.EqualTo(1));
            yield return null;
        }

        /// <summary>
        /// Starts the given action the way the action history does.
        /// </summary>
        /// <param name="reversibleAction">The action to be started; must be an <see cref="AddEdgeAction"/>.</param>
        /// <returns>The started action.</returns>
        private static AddEdgeAction StartAction(IReversibleAction reversibleAction)
        {
            Assert.That(reversibleAction, Is.InstanceOf<AddEdgeAction>());
            AddEdgeAction result = (AddEdgeAction)reversibleAction;
            result.Awake();
            result.Start();
            return result;
        }

        /// <summary>
        /// Returns the value of the private field <paramref name="name"/> of <see cref="action"/>.
        /// </summary>
        /// <param name="name">The name of the field.</param>
        /// <returns>The field's value.</returns>
        private object GetField(string name)
        {
            FieldInfo field = typeof(AddEdgeAction).GetField(name, privateInstance);
            Assert.That(field, Is.Not.Null);
            return field.GetValue(action);
        }

        /// <summary>
        /// Sets the private field <paramref name="name"/> of <see cref="action"/> to <paramref name="value"/>.
        /// This replaces node selection by mouse or controller input.
        /// </summary>
        /// <param name="name">The name of the field.</param>
        /// <param name="value">The value to be assigned.</param>
        private void SetField(string name, object value)
        {
            FieldInfo field = typeof(AddEdgeAction).GetField(name, privateInstance);
            Assert.That(field, Is.Not.Null);
            field.SetValue(action, value);
        }

        /// <summary>
        /// Returns the number of notifications in the scene with the given <paramref name="title"/>.
        /// </summary>
        /// <param name="title">The title of the notifications to be counted.</param>
        /// <returns>The number of matching notifications.</returns>
        private static int CountNotifications(string title)
        {
            return UnityEngine.Object.FindObjectsByType<Notification>(FindObjectsSortMode.None)
                .Count(notification => notification.Title == title);
        }
    }
}
