using NUnit.Framework;
using System.Collections;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.UserSettings;

/// <summary>
/// Tests for SEE networking.
/// </summary>
namespace SEE.Net
{
    /// <summary>
    /// Tests for starting the network configuration.
    /// </summary>
    internal class TestNetwork : TestSEEGame
    {
        /// <summary>
        /// Checks that the opening menu starts a local host on the requested ephemeral port
        /// and spawns an avatar owned by its local client.
        /// </summary>
        [Test, Order(1)]
        public void TestInitialStart()
        {
            AssertLocalHostStarted();
        }

        /// <summary>
        /// Starts a second host through the menu in the same Play Mode session without cached scene objects.
        /// </summary>
        /// <returns>An enumerator waiting for shutdown and the second host startup.</returns>
        [UnityTest, Order(2)]
        public IEnumerator TestRestart()
        {
            ActionNetwork firstSession = Network.ActionNetworkInst.Value;
            Assert.That(firstSession, Is.Not.Null);
            yield return TearDown();
            yield return SetUp();
            AssertLocalHostStarted();
            Assert.That(Network.ActionNetworkInst.Value, Is.Not.Null);
            Assert.That(Network.ActionNetworkInst.Value, Is.Not.SameAs(firstSession));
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
            while ((!manager.IsClient || manager.IsServer || manager.ShutdownInProgress) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(manager.IsClient && !manager.IsServer, Is.True);
            Assert.That(Encoding.UTF8.GetString(manager.NetworkConfig.ConnectionData), Is.EqualTo(network.RoomPassword));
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
        /// Checks that the requested host is listening and owns its spawned local avatar.
        /// </summary>
        private static void AssertLocalHostStarted()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True, "The host is not listening.");
            Assert.That(UserSetting.Instance.Network.ServerPort, Is.Zero, "Starting the host ignored the runtime port override.");
            Assert.That(manager.GetComponent<UnityTransport>().ConnectionData.ServerListenAddress, Is.EqualTo("0.0.0.0"));
            NetworkObject avatar = manager.LocalClient.PlayerObject;
            Assert.That(avatar != null && avatar.IsSpawned, Is.True, "The host did not spawn a local avatar.");
            Assert.That(avatar.OwnerClientId, Is.EqualTo(manager.LocalClientId));
        }
    }
}
