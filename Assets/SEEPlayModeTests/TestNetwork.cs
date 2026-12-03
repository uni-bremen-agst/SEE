using NUnit.Framework;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Tests for starting the network configuration.
    /// </summary>
    internal class TestNetwork : TestSEEGame
    {
        /// <summary>
        /// Tests the selection of the network configuration and starting a host.
        /// We will first start the game once (via <see cref="TestInitialStart"/>
        /// and then re-start it once more (via <see cref="TestRestart"/> in order
        /// to check that we can move from one test case to the next one without
        /// any problem. This is basically a sanity check to see whether we can
        /// move from one test case to the next one without any problem of
        /// the set-up and tear-down in <see cref="TestSEEGame"/>.
        /// </summary>
        [Test, Order(1)]
        public void TestInitialStart()
        {
            Debug.Log($"[{nameof(TestInitialStart)}] Started.\n");
            // All the checked assertions are already in SetUp. There is
            // nothing to be checked here.
            Debug.Log($"[{nameof(TestInitialStart)}] Finished.\n");

        }

        /// <summary>
        /// Tests the re-entering of the play mode.
        /// </summary>
        [Test, Order(2)]
        public void TestRestart()
        {
            // The following error message comes from the background thread of the FACSvatar
            // plugin (NetMqListener.ListenerWork in ZeroMQFACSvatar.cs), which SEENewWorld
            // starts. That thread was still trying to receive after the global NetMQ context
            // had been shut down. Each listener thread calls the global NetMQConfig.Cleanup()
            // when it ends, so a listener that is still receiving can lose its context to another.
            LogAssert.Expect(LogType.Exception, "TerminatingException: CheckContextTerminated - yes, is terminated.");

            Debug.Log($"[{nameof(TestRestart)}] Started.\n");
            // All the checked assertions are already in SetUp. There is
            // nothing to be checked here.
            Debug.Log($"[{nameof(TestRestart)}] Finished\n");
        }
    }
}
