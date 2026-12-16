using Dissonance;
using Dissonance.Networking;
using NUnit.Framework;
using SEE.Game.Avatars;
using SEE.Net.Actions;
using SEE.Net.Actions.Table;
using SEE.Tools.MeetingSecretary;
using SEE.UserSettings;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Tests for starting, shutting down and restarting the network configuration.
    /// </summary>
    internal class TestNetwork : TestSEEGame
    {
        /// <summary>
        /// Tests the selection of the network configuration and starting a host.
        /// Verifies the local player, its registered name and the current action network.
        /// </summary>
        /// <returns>An enumerator that completes when the initial host state has been verified.</returns>
        [UnityTest, Order(1)]
        public IEnumerator TestInitialStart()
        {
            Debug.Log($"[{nameof(TestInitialStart)}] Started.\n");
            yield return AssertHostReady();
            Debug.Log($"[{nameof(TestInitialStart)}] Finished.\n");
        }

        /// <summary>
        /// Tests a complete shutdown and restart within the same play-mode test.
        /// Verifies that the old session is cleaned up before a new host is started.
        /// </summary>
        /// <returns>An enumerator that completes when the restarted host state has been verified.</returns>
        [UnityTest, Order(2)]
        public IEnumerator TestRestart()
        {
            Debug.Log($"[{nameof(TestRestart)}] Started.\n");
            yield return AssertHostReady();

            NetworkManager previousManager = NetworkManager.Singleton;
            NetworkObject previousPlayer = previousManager.LocalClient.PlayerObject;
            ulong previousPlayerId = previousPlayer.NetworkObjectId;
            ActionNetwork previousActionNetwork = Network.ActionNetworkInst;
            Dictionary<string, List<Fragment>> previousFragments = previousActionNetwork.fragmentsGatherer;
            GameObject previousDispatcher = GameObject.Find("UnityMainThreadDispatcher");
            GameObject previousVoice = GameObject.Find("RTVoice");
            string actionName = "TestRestart-" + System.Guid.NewGuid().ToString("N");
            string packetId = System.Guid.NewGuid().ToString("N");

            // Send a replayable action without creating a local table.
            new SpawnTableNetAction(actionName, Vector3.zero, Vector3.one).Execute();
            previousActionNetwork.BroadcastActionServerRpc(packetId, 2, 0, "Incomplete", null);

            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (!Network.NetworkActionList.Exists(action => action.Contains(actionName))
                       || !previousFragments.ContainsKey(packetId)))
            {
                yield return null;
            }
            Assert.That(Network.NetworkActionList.Exists(action => action.Contains(actionName)), Is.True,
                        "The server did not store the test action.");
            Assert.That(previousFragments.ContainsKey(packetId), Is.True, "The incomplete packet was not stored.");
            Assert.That(previousFragments[packetId].Count, Is.EqualTo(1), "Expected one incomplete packet fragment.");

            // Complete the first session before the automatic teardown of this test.
            yield return TearDown();

            Assert.That(previousManager == null, Is.True, "The previous NetworkManager survived scene unloading.");
            Assert.That(previousPlayer == null, Is.True, "The previous player survived scene unloading.");
            Assert.That(previousActionNetwork == null, Is.True, "The previous ActionNetwork survived scene unloading.");
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True,
                        "The static ActionNetwork reference was not cleared.");
            Assert.That(Network.NetworkActionList, Is.Empty, "The previous action history was not cleared.");
            Assert.That(previousFragments, Is.Empty, "The previous message fragments were not cleared.");
            Assert.That(GetPlayerNames().ContainsKey(previousPlayerId), Is.False,
                        "The old player name remains stored.");
            Assert.That(previousDispatcher == null, Is.True, "The FACSvatar dispatcher survived scene unloading.");
            Assert.That(previousVoice == null, Is.True, "RTVoice survived scene unloading.");

            yield return SetUp();
            yield return AssertHostReady();

            Assert.That(ReferenceEquals(NetworkManager.Singleton, previousManager), Is.False,
                        "The restarted host reused the previous NetworkManager.");
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, previousActionNetwork), Is.False,
                        "The restarted host reused the previous ActionNetwork.");
            Assert.That(Network.NetworkActionList.Exists(action => action.Contains(actionName)), Is.False,
                        "An action from the previous session remains stored.");
            Assert.That(Network.ActionNetworkInst.fragmentsGatherer.ContainsKey(packetId), Is.False,
                        "A fragment from the previous session remains stored.");
            Debug.Log($"[{nameof(TestRestart)}] Finished.\n");
        }

        /// <summary>
        /// Cancels a queued client start while its previous host is still shutting down.
        /// </summary>
        /// <returns>An enumerator waiting for shutdown and the cancelled continuation.</returns>
        [UnityTest, Order(3)]
        public IEnumerator CancellingDuringShutdownDoesNotStartClient()
        {
            Network network = UserSetting.Instance.Network;
            NetworkManager manager = NetworkManager.Singleton;
            int callbacks = 0;
            network.StartClient((success, _) =>
            {
                callbacks++;
                Assert.That(success, Is.False);
            });
            network.CancelStartup();
            float deadline = Time.realtimeSinceStartup + 10;
            while (manager.ShutdownInProgress && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            yield return null;
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(manager.IsClient || manager.IsServer || manager.ShutdownInProgress, Is.False);
        }

        /// <summary>
        /// Cancels an actual client transport retry and encodes its password as UTF-8.
        /// </summary>
        /// <returns>An enumerator waiting for the client attempt and cancellation shutdown.</returns>
        [UnityTest, Order(4)]
        public IEnumerator CancellingPendingClientStopsTransport()
        {
            Network network = UserSetting.Instance.Network;
            NetworkManager manager = NetworkManager.Singleton;
            network.ServerPort = 9;
            network.RoomPassword = "Grüße 🔒";
            int callbacks = 0;
            network.StartClient((success, _) =>
            {
                callbacks++;
                Assert.That(success, Is.False);
            });
            float deadline = Time.realtimeSinceStartup + 10;
            while ((!manager.IsClient || manager.IsServer || manager.ShutdownInProgress)
                   && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(manager.IsClient && !manager.IsServer, Is.True);
            Assert.That(Encoding.UTF8.GetString(manager.NetworkConfig.ConnectionData),
                        Is.EqualTo(network.RoomPassword));
            network.CancelStartup();
            while (manager.ShutdownInProgress && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            yield return null;
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(manager.IsClient || manager.ShutdownInProgress, Is.False);
        }

        /// <summary>
        /// Verifies that a host shutdown and restart raise the session notifications exactly once and in order.
        /// </summary>
        /// <returns>An enumerator that completes when the session notifications have been verified.</returns>
        [UnityTest]
        public IEnumerator TestSessionNotificationsDuringRestart()
        {
            yield return AssertHostReady();

            List<string> notifications = new();
            Network.OnSessionStarting += RecordStarting;
            Network.OnSessionEnded += RecordEnded;
            try
            {
                NetworkManager manager = NetworkManager.Singleton;
                manager.Shutdown();

                float deadline = Time.realtimeSinceStartup + 10f;
                while (manager.ShutdownInProgress && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(manager.ShutdownInProgress || manager.IsListening, Is.False,
                            "The network did not shut down.");
                Assert.That(notifications, Is.EqualTo(new string[] { nameof(Network.OnSessionEnded) }));

                yield return TearDown();
                Assert.That(notifications, Is.EqualTo(new string[] { nameof(Network.OnSessionEnded) }),
                            "Scene unloading must not report the same session end again.");

                yield return SetUp();
                yield return AssertHostReady();
                string[] expected = { nameof(Network.OnSessionEnded), nameof(Network.OnSessionStarting) };
                Assert.That(notifications, Is.EqualTo(expected),
                            "Restart must report exactly one new session start after the previous session end.");
            }
            finally
            {
                Network.OnSessionStarting -= RecordStarting;
                Network.OnSessionEnded -= RecordEnded;
            }

            /// <summary>
            /// Records a notification that a network session is starting.
            /// </summary>
            void RecordStarting()
            {
                notifications.Add(nameof(Network.OnSessionStarting));
            }

            /// <summary>
            /// Records a notification that a network session has ended.
            /// </summary>
            void RecordEnded()
            {
                notifications.Add(nameof(Network.OnSessionEnded));
            }
        }

        /// <summary>
        /// Verifies that cancelling startup before transport initialization ends its session.
        /// </summary>
        /// <returns>An enumerator that completes after checking cleanup and a subsequent restart.</returns>
        [UnityTest]
        public IEnumerator TestSessionNotificationsAfterUnsuccessfulStartup()
        {
            yield return VerifyUnsuccessfulStartup(false);
        }

        /// <summary>
        /// Verifies that an exception during startup ends the session and unregisters its callbacks.
        /// </summary>
        /// <returns>An enumerator that completes after checking cleanup and a subsequent restart.</returns>
        [UnityTest]
        public IEnumerator TestSessionNotificationsAfterStartupException()
        {
            yield return VerifyUnsuccessfulStartup(true);
        }

        /// <summary>
        /// Exercises the production startup path with a controlled cancellation or startup exception.
        /// Verifies the event sequence, callback cleanup and the ability to start a new session afterwards.
        /// </summary>
        /// <param name="throwException">Whether startup throws an exception instead of being cancelled.</param>
        /// <returns>An enumerator that completes after checking both sessions and restarting the host.</returns>
        private IEnumerator VerifyUnsuccessfulStartup(bool throwException)
        {
            yield return AssertHostReady();
            Network network = UserSetting.Instance.Network;
            NetworkManager manager = NetworkManager.Singleton;
            FieldInfo registeredManager = typeof(Network).GetField("registeredNetworkManager",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(registeredManager, Is.Not.Null);
            List<string> notifications = new();
            int startupCalls = 0;
            int callbacks = 0;
            bool? startupSucceeded = null;
            string failureMessage = null;

            Network.OnSessionStarting += RecordStarting;
            Network.OnSessionEnded += RecordEnded;
            if (throwException)
            {
                manager.OnServerStarted += SimulateUnsuccessfulStartup;
                LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: Simulated startup failure"));
                LogAssert.Expect(LogType.Exception, new Regex("CannotStartServer: Could not start at"));
            }
            else
            {
                Network.OnSessionStarting += SimulateUnsuccessfulStartup;
            }

            try
            {
                network.StartHost((success, message) =>
                {
                    callbacks++;
                    startupSucceeded = success;
                    failureMessage = message;
                });

                float deadline = Time.realtimeSinceStartup + 10f;
                while ((callbacks == 0 || manager.ShutdownInProgress) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                yield return null;

                manager.OnServerStarted -= SimulateUnsuccessfulStartup;
                Network.OnSessionStarting -= SimulateUnsuccessfulStartup;

                Assert.That(startupCalls, Is.EqualTo(1), "The simulated startup must run exactly once.");
                Assert.That(callbacks, Is.EqualTo(1), "The startup callback must run exactly once.");
                Assert.That(startupSucceeded, Is.False);
                if (throwException)
                {
                    Assert.That(failureMessage, Does.StartWith("Could not start at "));
                }
                else
                {
                    Assert.That(failureMessage, Is.EqualTo("Connection cancelled."));
                }
                string[] expected =
                {
                    nameof(Network.OnSessionEnded),
                    nameof(Network.OnSessionStarting),
                    nameof(Network.OnSessionEnded)
                };
                Assert.That(notifications, Is.EqualTo(expected));
                Assert.That(manager != null, Is.True);
                Assert.That(manager.IsListening || manager.ShutdownInProgress, Is.False);
                Assert.That(ReferenceEquals(registeredManager.GetValue(network), null), Is.True,
                            "The failed startup left its callbacks registered.");
                Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True);

                yield return TearDown();
                Assert.That(notifications, Is.EqualTo(expected), "Scene unloading reported another session end.");
                yield return SetUp();
                yield return AssertHostReady();
                string[] expectedAfterRestart =
                {
                    nameof(Network.OnSessionEnded),
                    nameof(Network.OnSessionStarting),
                    nameof(Network.OnSessionEnded),
                    nameof(Network.OnSessionStarting)
                };
                Assert.That(notifications, Is.EqualTo(expectedAfterRestart));
            }
            finally
            {
                manager.OnServerStarted -= SimulateUnsuccessfulStartup;
                Network.OnSessionStarting -= SimulateUnsuccessfulStartup;
                Network.OnSessionStarting -= RecordStarting;
                Network.OnSessionEnded -= RecordEnded;
            }

            /// <summary>
            /// Cancels startup before starting the transport or throws during Netcode's server startup.
            /// </summary>
            /// <exception cref="System.InvalidOperationException">The simulated startup failure.</exception>
            void SimulateUnsuccessfulStartup()
            {
                startupCalls++;
                if (throwException)
                {
                    throw new System.InvalidOperationException("Simulated startup failure.");
                }
                network.CancelStartup();
            }

            /// <summary>
            /// Records a session start notification.
            /// </summary>
            void RecordStarting()
            {
                notifications.Add(nameof(Network.OnSessionStarting));
            }

            /// <summary>
            /// Records a session end notification.
            /// </summary>
            void RecordEnded()
            {
                notifications.Add(nameof(Network.OnSessionEnded));
            }
        }

        /// <summary>
        /// Verifies that Dissonance is suspended before Netcode releases its messaging infrastructure.
        /// Also verifies that the surviving network component can be restored.
        /// </summary>
        /// <returns>An enumerator that completes after shutdown and restoration have been verified.</returns>
        [UnityTest]
        public IEnumerator TestDissonanceNetworkShutdown()
        {
            yield return AssertHostReady();

            NetworkManager manager = NetworkManager.Singleton;
            DissonanceComms comms = UnityEngine.Object.FindAnyObjectByType<DissonanceComms>();
            Assert.That(comms != null, Is.True, "The Dissonance component is missing.");
            Behaviour voiceNetwork = comms.GetComponent<ICommsNetwork>() as Behaviour;
            Assert.That(voiceNetwork != null && voiceNetwork.isActiveAndEnabled, Is.True,
                        "The Dissonance network component is not active.");

            bool preShutdownObserved = false;
            bool messagingAvailable = false;
            bool voiceNetworkSuspended = false;
            manager.OnPreShutdown += ObservePreShutdown;
            try
            {
                manager.Shutdown();
                float deadline = Time.realtimeSinceStartup + 10f;
                while (manager.ShutdownInProgress && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.That(manager.ShutdownInProgress || manager.IsListening, Is.False,
                            "The network did not shut down.");
                Assert.That(preShutdownObserved, Is.True, "The pre-shutdown callback was not invoked.");
                Assert.That(messagingAvailable, Is.True, "The messaging infrastructure was already released.");
                Assert.That(voiceNetworkSuspended, Is.True, "Dissonance was not suspended before shutdown.");
                Assert.That(voiceNetwork != null && !voiceNetwork.enabled, Is.True,
                            "The Dissonance network component did not remain suspended.");

                VoiceChat.ResumeNetwork();
                Assert.That(voiceNetwork.isActiveAndEnabled, Is.True,
                            "The surviving Dissonance network component was not restored.");
            }
            finally
            {
                manager.OnPreShutdown -= ObservePreShutdown;
            }

            /// <summary>
            /// Records the state after the production pre-shutdown callback has run.
            /// </summary>
            void ObservePreShutdown()
            {
                preShutdownObserved = true;
                messagingAvailable = manager.CustomMessagingManager != null;
                voiceNetworkSuspended = voiceNetwork != null && !voiceNetwork.enabled;
            }
        }

        /// <summary>
        /// Verifies server completion and cleanup of a fragmented transcript action sent by the local host.
        /// Checks that a falsely claimed requester cannot cause the host to receive its own transcript again.
        /// </summary>
        /// <returns>An enumerator that completes after the fragments have been processed.</returns>
        [UnityTest]
        public IEnumerator TestFragmentedTranscriptCompletion()
        {
            yield return AssertHostReady();
            NetworkManager manager = NetworkManager.Singleton;
            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            string marker = System.Guid.NewGuid().ToString("N");
            string text = marker + new string('x', Network.MaxPacketSize);
            TranscriptNetAction action = new(new TranscriptEntry("IncorrectSpeaker", text,
                System.DateTime.UtcNow, TranscriptEntryKind.Speech))
            { Requester = ulong.MaxValue };
            string serialized = ActionSerializer.Serialize(action);
            List<string> fragments = Network.SplitString(serialized, Network.MaxPacketSize);
            Assert.That(fragments.Count, Is.GreaterThan(1));

            // Verify the exact serialization produced by the server's completion helper.
            MethodInfo complete = typeof(ActionNetwork).GetMethod("CompleteOnServer",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(complete, Is.Not.Null);
            object[] arguments = { ActionSerializer.Deserialize(serialized), manager.LocalClientId, serialized };
            Assert.That(complete.Invoke(null, arguments), Is.EqualTo(ServerCompletion.Changed));
            TranscriptNetAction corrected = (TranscriptNetAction)ActionSerializer.Deserialize((string)arguments[2]);
            Assert.That(corrected.Requester, Is.EqualTo(manager.LocalClientId));
            Assert.That(corrected.Speaker, Is.EqualTo(UserSetting.Instance.Player.PlayerName));
            Assert.That(corrected.Text, Is.EqualTo(text));
            Assert.That(corrected.Kind, Is.EqualTo(action.Kind));
            Assert.That(corrected.TimeUtcTicks, Is.EqualTo(action.TimeUtcTicks));

            // Send the original, uncorrected fragments through the production server RPC.
            int entryCount = TranscriptLog.Entries.Count;
            string packetId = System.Guid.NewGuid().ToString("N");
            actionNetwork.BroadcastActionServerRpc(packetId, fragments.Count, 0, fragments[0], null);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (!actionNetwork.fragmentsGatherer.ContainsKey(packetId) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(actionNetwork.fragmentsGatherer.ContainsKey(packetId), Is.True);
            Assert.That(actionNetwork.fragmentsGatherer[packetId].Count, Is.EqualTo(1));
            Assert.That(TranscriptLog.Entries.Count, Is.EqualTo(entryCount));

            for (int i = 1; i < fragments.Count; i++)
            {
                actionNetwork.BroadcastActionServerRpc(packetId, fragments.Count, i, fragments[i], null);
            }
            deadline = Time.realtimeSinceStartup + 10f;
            while (actionNetwork.fragmentsGatherer.ContainsKey(packetId) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(actionNetwork.fragmentsGatherer.ContainsKey(packetId), Is.False);
            Assert.That(TranscriptLog.Entries.Count, Is.EqualTo(entryCount),
                        "The host must not receive its own transcript again.");
            Assert.That(Network.NetworkActionList.Exists(entry => entry.Contains(marker)), Is.False,
                        "Transcript entries must not be stored for late-joining clients.");
        }

        /// <summary>
        /// Waits for the local player and action network to be spawned and verifies the host state.
        /// </summary>
        /// <returns>An enumerator that completes when the host state has been verified.</returns>
        private static IEnumerator AssertHostReady()
        {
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
            Assert.That(UserSetting.Instance.Network.ServerPort, Is.Zero,
                        "Starting the host ignored the runtime port override.");
            Assert.That(manager.GetComponent<UnityTransport>().ConnectionData.ServerListenAddress,
                        Is.EqualTo("0.0.0.0"));
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1), "The test requires an isolated host.");
            NetworkObject player = manager.LocalClient.PlayerObject;
            Assert.That(player != null, Is.True, "The local player was not spawned.");
            Assert.That(player.IsSpawned && player.IsLocalPlayer, Is.True, "The local player is not spawned or local.");
            Assert.That(player.OwnerClientId, Is.EqualTo(manager.LocalClientId), "The player has an incorrect owner.");
            Assert.That(PlayerNameMap.GetPlayerName(player.NetworkObjectId),
                        Is.EqualTo(UserSetting.Instance.Player.PlayerName), "The player name is not registered.");

            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            Assert.That(actionNetwork != null && actionNetwork.IsSpawned, Is.True,
                        "The action network is not spawned.");
            Assert.That(actionNetwork.NetworkManager, Is.SameAs(manager),
                        "The action network belongs to another host.");
            Scene gameScene = SceneManager.GetActiveScene();
            Assert.That(actionNetwork.gameObject.scene, Is.EqualTo(gameScene),
                        "The action network is in another scene.");
            AssertSceneObject("UnityMainThreadDispatcher", gameScene);
            AssertSceneObject("RTVoice", gameScene);
        }

        /// <summary>
        /// Verifies that a required game object belongs to the active game scene.
        /// </summary>
        /// <param name="objectName">The name of the required game object.</param>
        /// <param name="scene">The expected scene.</param>
        private static void AssertSceneObject(string objectName, Scene scene)
        {
            GameObject sceneObject = GameObject.Find(objectName);
            Assert.That(sceneObject != null, Is.True, $"The game object {objectName} is missing.");
            Assert.That(sceneObject.scene, Is.EqualTo(scene), $"The game object {objectName} is in another scene.");
        }

        /// <summary>
        /// Retrieves the server's player name map for read-only inspection without changing production code.
        /// </summary>
        /// <returns>The dictionary containing the registered player names.</returns>
        private static Dictionary<ulong, string> GetPlayerNames()
        {
            FieldInfo field =
                typeof(PlayerNameMap).GetField("playerNames", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, "The player name map field was not found.");
            Dictionary<ulong, string> names = (Dictionary<ulong, string>)field.GetValue(null);
            Assert.That(names, Is.Not.Null, "The player name map is missing.");
            return names;
        }
    }
}
