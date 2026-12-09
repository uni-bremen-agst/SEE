using NUnit.Framework;
using Unity.Netcode;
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
        /// Checks that the requested host is listening and owns its spawned local avatar.
        /// </summary>
        private static void AssertLocalHostStarted()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True, "The host is not listening.");
            Assert.That(UserSetting.Instance.Network.ServerPort, Is.Zero, "Starting the host ignored the runtime port override.");
            NetworkObject avatar = manager.LocalClient.PlayerObject;
            Assert.That(avatar != null && avatar.IsSpawned, Is.True, "The host did not spawn a local avatar.");
            Assert.That(avatar.OwnerClientId, Is.EqualTo(manager.LocalClientId));
        }
    }
}
