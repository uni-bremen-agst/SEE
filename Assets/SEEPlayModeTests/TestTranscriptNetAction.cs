using NUnit.Framework;
using SEE.Net.Actions;
using SEE.Tools.MeetingSecretary;
using System;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Tests for <see cref="TranscriptNetAction"/>.
    /// </summary>
    internal class TestTranscriptNetAction
    {
        /// <summary>
        /// The time used for the entries; its value does not matter.
        /// </summary>
        private static readonly DateTime time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        /// <summary>
        /// Game object providing the <see cref="NetworkManager"/> required for constructing network actions.
        /// </summary>
        private GameObject networkManagerObject;

        /// <summary>
        /// Creates the <see cref="NetworkManager"/> required by <see cref="AbstractNetAction"/>.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            networkManagerObject = new GameObject("NetworkManager");
            networkManagerObject.AddComponent<NetworkManager>();
        }

        /// <summary>
        /// Destroys the <see cref="NetworkManager"/> created for the test.
        /// </summary>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            UnityEngine.Object.Destroy(networkManagerObject);
            yield return null;
        }

        /// <summary>
        /// All fields have the same values after the action was serialized and
        /// deserialized the way it is done for sending it over the network.
        /// </summary>
        [TestCase(TranscriptEntryKind.Speech, "Hello; this is \"a test\" with umlauts: äöüß.")]
        [TestCase(TranscriptEntryKind.Started, "")]
        [TestCase(TranscriptEntryKind.Stopped, "")]
        public void TestRoundTrip(TranscriptEntryKind kind, string text)
        {
            TranscriptNetAction original = new(new TranscriptEntry("Steve", text, time, kind));

            string serialized = ActionSerializer.Serialize(original);
            TranscriptNetAction deserialized = (TranscriptNetAction)ActionSerializer.Deserialize(serialized);

            Assert.That(deserialized.Speaker, Is.EqualTo("Steve"));
            Assert.That(deserialized.Text, Is.EqualTo(text));
            Assert.That(deserialized.Kind, Is.EqualTo(kind));
            Assert.That(deserialized.TimeUtcTicks, Is.EqualTo(time.Ticks));
            Assert.That(deserialized.Requester, Is.EqualTo(original.Requester));
        }

        /// <summary>
        /// The transcript must not be replayed to players who join later.
        /// </summary>
        [Test]
        public void TestIsNotSentToNewClients()
        {
            TranscriptNetAction action = new(new TranscriptEntry("Steve", "Hello.", time, TranscriptEntryKind.Speech));
            Assert.That(action.ShouldBeSentToNewClient, Is.False);
        }

        /// <summary>
        /// The server replaces the speaker and the requester claimed by the sender by
        /// the name and the ID of the client that actually sent the action, and the
        /// changed action survives the serialization with which it is relayed.
        /// </summary>
        [Test]
        public void TestServerReplacesSpeaker()
        {
            TranscriptNetAction action = new(new TranscriptEntry("Mallory", "", time, TranscriptEntryKind.Started));

            Assert.That(action.CompleteWith(7, "Alice"), Is.EqualTo(ServerCompletion.Changed));
            Assert.That(action.Speaker, Is.EqualTo("Alice"));
            Assert.That(action.Requester, Is.EqualTo(7));

            TranscriptNetAction relayed = (TranscriptNetAction)ActionSerializer.Deserialize(ActionSerializer.Serialize(action));
            Assert.That(relayed.Speaker, Is.EqualTo("Alice"));
            Assert.That(relayed.Requester, Is.EqualTo(7));
            Assert.That(relayed.Kind, Is.EqualTo(TranscriptEntryKind.Started));
        }

        /// <summary>
        /// An entry of a client without a player is rejected and not changed.
        /// </summary>
        [Test]
        public void TestServerRejectsClientWithoutPlayer()
        {
            TranscriptNetAction action = new(new TranscriptEntry("Mallory", "Hello.", time, TranscriptEntryKind.Speech));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("client 7.*dropped"));

            Assert.That(action.CompleteWith(7, null), Is.EqualTo(ServerCompletion.Rejected));
            Assert.That(action.Speaker, Is.EqualTo("Mallory"));
        }

        /// <summary>
        /// Other actions are relayed unchanged by default.
        /// </summary>
        [Test]
        public void TestOtherActionsAreUnchanged()
        {
            Assert.That(new DummyNetAction().CompleteOnServer(7), Is.EqualTo(ServerCompletion.Unchanged));
        }

        /// <summary>
        /// An action that does not override <see cref="AbstractNetAction.CompleteOnServer(ulong)"/>.
        /// </summary>
        private class DummyNetAction : AbstractNetAction
        {
            public override void ExecuteOnClient()
            {
                // Nothing to be done.
            }
        }
    }
}
