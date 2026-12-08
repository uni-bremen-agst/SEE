using NUnit.Framework;
using NUnit.Framework.Interfaces;
using SEE.Net.Util;
using SEE.Utils;
using System;
using System.Collections;
using System.IO;
using Unity.Netcode;
using UnityEngine.TestTools;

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

        /// <inheritdoc/>
        public IEnumerator AfterTest(ITest test)
        {
            if (directory == null)
            {
                yield break;
            }
            Assert.That(NetworkManager.Singleton == null, Is.True, "The network manager is still active.");
            Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.EqualTo(directory));
            FileWatcher.StopWatching();
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            finally
            {
                BackendSyncUtil.MultiplayerDataPathOverride = null;
                directory = null;
            }
        }
    }
}
