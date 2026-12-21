using NUnit.Framework;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>
/// Tests for SEE networking.
/// </summary>
namespace SEE.Net
{
    /// <summary>
    /// Checks failures before transport startup and Unicode connection approval without starting a session.
    /// </summary>
    internal class TestNetwork
    {
        /// <summary>
        /// Reports a preparation failure exactly once for each startup mode instead of leaving a pending menu.
        /// </summary>
        /// <param name="mode">The startup mode: zero for host, one for server, or two for client.</param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void PreparationFailureCompletesCallback(int mode)
        {
            Assert.That(NetworkManager.Singleton, Is.Null, "This test requires an inactive network.");
            Network network = new();
            int callbacks = 0;
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: There is no network manager"));
            Network.CallBack completed = (success, message) =>
            {
                callbacks++;
                Assert.That(success, Is.False);
                Assert.That(message, Is.EqualTo("There is no network manager available."));
            };
            switch (mode)
            {
                case 0:
                    network.StartHost(completed);
                    break;
                case 1:
                    network.StartServer(completed);
                    break;
                default:
                    network.StartClient(completed);
                    break;
            }
            Assert.That(callbacks, Is.EqualTo(1));
            network.CancelStartup();
            Assert.That(callbacks, Is.EqualTo(1));
        }

        /// <summary>
        /// Accepts UTF-8 room passwords containing non-ASCII characters and rejects mismatches.
        /// </summary>
        /// <param name="payload">The password sent by the client.</param>
        /// <param name="approved">Whether approval is expected.</param>
        [TestCase("Grüße 🔒", true)]
        [TestCase("Gr??e ?", false)]
        public void ApprovesUnicodePasswords(string payload, bool approved)
        {
            Network network = new() { RoomPassword = "Grüße 🔒" };
            NetworkManager.ConnectionApprovalRequest request = new() { Payload = Encoding.UTF8.GetBytes(payload) };
            NetworkManager.ConnectionApprovalResponse response = new();
            typeof(Network).GetMethod("ApprovalCheck", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(network, new object[] { request, response });
            Assert.That(response.Approved, Is.EqualTo(approved));
        }
    }
}
