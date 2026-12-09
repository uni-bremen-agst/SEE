using NUnit.Framework;
using SEE.Cities;
using SEE.Game;
using SEE.UserSettings;
using SEE.Utils;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Regression tests for dedicated server startup, shutdown and restart without local player input.
    /// </summary>
    internal class TestDedicatedServer : TestSEEGame
    {
        /// <inheritdoc/>
        protected override bool StartAsDedicatedServer => true;

        /// <summary>
        /// Verifies that a dedicated server has no local player, supports GUI queries without an event system,
        /// and releases its network state before restarting.
        /// </summary>
        /// <returns>An enumerator that runs and verifies two independent server sessions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDedicatedServerRestart()
        {
            yield return AssertServerReady();
            NetworkManager previousManager = NetworkManager.Singleton;
            ActionNetwork previousActionNetwork = Network.ActionNetworkInst;

            yield return TearDown();

            Assert.That(previousManager == null, Is.True, "The previous network manager survived teardown.");
            Assert.That(previousActionNetwork == null, Is.True, "The previous action network survived teardown.");
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True,
                        "The previous action network reference was not cleared.");
            Assert.That(Network.NetworkActionList, Is.Empty, "The previous action history was not cleared.");
            Assert.That(LocalPlayer.Instance == null, Is.True, "A local player remains after shutdown.");

            yield return SetUp();
            yield return AssertServerReady();
            Assert.That(ReferenceEquals(NetworkManager.Singleton, previousManager), Is.False);
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, previousActionNetwork), Is.False);
        }

        /// <summary>
        /// Verifies the server role, spawned network objects and absence of local player input.
        /// Exercises the GUI query with desktop input and no event system to cover the original exception.
        /// </summary>
        /// <returns>An enumerator that waits for server initialization and verifies its state.</returns>
        private static IEnumerator AssertServerReady()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null, Is.True, "The network manager is missing.");
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }

            Assert.That(manager.IsServer && !manager.IsClient && !manager.IsHost, Is.True);
            Assert.That(manager.IsListening && !manager.ShutdownInProgress, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.Zero, "The test requires an isolated server.");
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);
            Assert.That(Network.ActionNetworkInst.NetworkManager, Is.SameAs(manager));
            Assert.That(UserSetting.Instance.InputType, Is.EqualTo(PlayerInputType.None));
            Assert.That(LocalPlayer.Instance == null, Is.True, "The server spawned a local player.");
            foreach (NetworkObject networkObject in Object.FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            {
                Assert.That(networkObject.IsSpawned && networkObject.IsPlayerObject, Is.False,
                            "A player object was spawned without a client.");
            }
            Assert.That(Object.FindObjectsByType<CitySelectionManager>(FindObjectsSortMode.None), Is.Not.Empty);
            Assert.That(EventSystem.current == null, Is.True, "The test requires no event system.");

            UserSetting settings = UserSetting.Instance;
            PlayerInputType previousInputType = settings.InputType;
            try
            {
                settings.InputType = PlayerInputType.DesktopPlayer;
                Assert.That(Raycasting.IsMouseOverGUI(), Is.False);
            }
            finally
            {
                settings.InputType = previousInputType;
            }

            // Allow the city selection components to run their regular updates without a local player.
            float observationDeadline = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < observationDeadline)
            {
                yield return null;
            }
            Assert.That(LocalPlayer.Instance == null, Is.True);
            Assert.That(manager.IsListening, Is.True);
            // The test runner must still fail on unexpected errors, assertions and exceptions.
            Assert.That(LogAssert.ignoreFailingMessages, Is.False);
        }
    }
}
