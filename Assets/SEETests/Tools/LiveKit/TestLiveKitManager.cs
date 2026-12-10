using NUnit.Framework;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;

/// <summary>
/// LiveKit media integration and its tests.
/// </summary>
namespace SEE.Tools.LiveKit
{
    /// <summary>
    /// Checks audio session ownership without native tracks, microphone capture, or a server.
    /// </summary>
    internal class TestLiveKitManager
    {
        /// <summary>The inactive object that prevents automatic room connection.</summary>
        private GameObject managerObject;

        /// <summary>The manager whose parent coroutines are advanced manually.</summary>
        private LiveKitManager manager;

        /// <summary>Creates a manager without starting its update loop.</summary>
        [SetUp]
        public void SetUp()
        {
            managerObject = new("LiveKit session test");
            managerObject.SetActive(false);
            manager = managerObject.AddComponent<LiveKitManager>();
        }

        /// <summary>Removes identity-only SDK placeholders before destroying the manager.</summary>
        [TearDown]
        public void TearDown()
        {
            GetField("room").SetValue(manager, null);
            GetField("publishedAudioTrack").SetValue(manager, null);
            Object.DestroyImmediate(managerObject);
        }

        /// <summary>
        /// Completes an old unpublish after disconnect and a new session's audio operation.
        /// The yielded native unpublish is deliberately skipped to control this interleaving.
        /// </summary>
        /// <param name="methodName">The parent audio coroutine to resume after disconnect.</param>
        [TestCase("RefreshMicrophoneCapture")]
        [TestCase("ToggleAudio")]
        public void DisconnectInvalidatesPendingAudioOperation(string methodName)
        {
            FieldInfo trackField = GetField("publishedAudioTrack");
            // Only identity is used. Do not construct SDK handles or record microphone audio.
            trackField.SetValue(manager, FormatterServices.GetUninitializedObject(trackField.FieldType));
            IEnumerator operation = (IEnumerator)typeof(LiveKitManager)
                .GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null);
            try
            {
                Assert.That(operation.MoveNext(), Is.True, "The active microphone must first be unpublished.");
                Assert.That(operation.Current, Is.InstanceOf<IEnumerator>());
                GetField("microphoneRefreshRequested").SetValue(manager, true);

                manager.Disconnect();
                Assert.That(GetField("audioOperationInProgress").GetValue(manager), Is.False);
                Assert.That(GetField("microphoneRefreshRequested").GetValue(manager), Is.False);

                FieldInfo roomField = GetField("room");
                roomField.SetValue(manager, FormatterServices.GetUninitializedObject(roomField.FieldType));
                GetField("audioOperationInProgress").SetValue(manager, true);

                Assert.That(operation.MoveNext(), Is.False, "An old operation must not republish in the new room.");
                Assert.That(GetField("audioOperationInProgress").GetValue(manager), Is.True,
                    "An old operation must not release the new session's audio-operation lock.");
            }
            finally
            {
                (operation as System.IDisposable)?.Dispose();
            }
        }

        /// <summary>A device refresh must leave an inactive microphone switched off.</summary>
        [Test]
        public void RefreshDoesNotEnableInactiveMicrophone()
        {
            GetField("microphoneRefreshRequested").SetValue(manager, true);
            IEnumerator operation = (IEnumerator)typeof(LiveKitManager)
                .GetMethod("RefreshMicrophoneCapture", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null);
            Assert.That(operation.MoveNext(), Is.False);
            Assert.That(GetField("audioOperationInProgress").GetValue(manager), Is.False);
            Assert.That(GetField("microphoneRefreshRequested").GetValue(manager), Is.False);
        }

        /// <summary>Looks up private session state without changing the production API.</summary>
        /// <param name="name">The name of an existing manager field.</param>
        /// <returns>The field used by the controlled coroutine interleaving.</returns>
        private static FieldInfo GetField(string name)
        {
            return typeof(LiveKitManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        }
    }
}
