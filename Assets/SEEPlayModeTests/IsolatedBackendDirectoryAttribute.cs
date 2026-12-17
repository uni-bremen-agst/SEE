using NUnit.Framework;
using NUnit.Framework.Interfaces;
using System;
using System.Collections;
using System.IO;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.Net.Util;
using SEE.Utils;

namespace SEE.Net
{
    /// <summary>
    /// Isolates multiplayer files for a backend test before host startup and after network teardown.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class IsolatedBackendDirectoryAttribute : NUnitAttribute, IOuterUnityTestAction
    {
        /// <summary>
        /// The temporary multiplayer directory owned by the test.
        /// </summary>
        private string directory;

        /// <inheritdoc/>
        public IEnumerator BeforeTest(ITest test)
        {
            Assert.That(NetworkManager.Singleton == null, Is.True, "A network manager is already active.");
            Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Null, "A multiplayer override remains active.");
            directory = Path.GetFullPath(
                Path.Combine(Path.GetTempPath(), "SEE-BackendTest-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(directory);
            BackendSyncUtil.MultiplayerDataPathOverride = directory;
            yield break;
        }

        /// <summary>
        /// Cleans up the isolated multiplayer directory, even if the test's teardown was incomplete.
        /// Reports the original teardown contract violations after releasing the directory.
        /// </summary>
        /// <param name="test">The completed test.</param>
        /// <returns>An enumerator waiting for any remaining network manager to be shut down and destroyed.</returns>
        public IEnumerator AfterTest(ITest test)
        {
            if (directory == null)
            {
                yield break;
            }

            try
            {
                NetworkManager manager = NetworkManager.Singleton;
                bool managerRemained = manager != null;
                bool overrideMatches = BackendSyncUtil.MultiplayerDataPathOverride == directory;
                try
                {
                    if (manager != null)
                    {
                        if (manager.IsListening && !manager.ShutdownInProgress)
                        {
                            manager.Shutdown();
                        }

                        float deadline = Time.realtimeSinceStartup + 10f;
                        while (manager != null && manager.ShutdownInProgress && Time.realtimeSinceStartup < deadline)
                        {
                            yield return null;
                        }

                        if (manager != null)
                        {
                            UnityEngine.Object.Destroy(manager.gameObject);
                            yield return null;
                        }
                    }
                }
                finally
                {
                    FileWatcher.StopWatching();
                }

                Assert.That(manager == null && NetworkManager.Singleton == null, Is.True,
                            $"Network cleanup failed. Retaining the temporary directory: {directory}");

                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }

                Assert.That(managerRemained, Is.False, "The network manager is still active.");
                Assert.That(overrideMatches, Is.True, "The multiplayer directory override was changed.");
            }
            finally
            {
                BackendSyncUtil.MultiplayerDataPathOverride = null;
                directory = null;
            }
        }
    }
}
