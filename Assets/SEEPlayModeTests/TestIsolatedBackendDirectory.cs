using NUnit.Framework;
using SEE.Net.Util;
using System.Collections;
using System.IO;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Net
{
    /// <summary>
    /// Verifies that failed isolation teardown does not contaminate subsequent tests.
    /// </summary>
    internal sealed class TestIsolatedBackendDirectory
    {
        /// <summary>
        /// Verifies that an unexpected multiplayer directory override causes teardown to fail
        /// without leaving the owned temporary directory or the override behind.
        /// </summary>
        [Test]
        public void TeardownFailureReleasesDirectoryOverride()
        {
            Assert.That(NetworkManager.Singleton == null, Is.True);
            Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Null);

            IsolatedBackendDirectoryAttribute isolation = new();
            string directory = null;
            try
            {
                Assert.That(isolation.BeforeTest(null).MoveNext(), Is.False);
                directory = BackendSyncUtil.MultiplayerDataPathOverride;
                Assert.That(directory, Is.Not.Null);
                Assert.That(Directory.Exists(directory), Is.True);

                BackendSyncUtil.MultiplayerDataPathOverride = Path.Combine(directory, "UnexpectedOverride");
                Assert.Throws<AssertionException>(() => isolation.AfterTest(null).MoveNext());

                Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Null,
                            "Failed teardown retained the multiplayer directory override.");
                Assert.That(Directory.Exists(directory), Is.False,
                            "Failed teardown retained the owned temporary directory.");
            }
            finally
            {
                BackendSyncUtil.MultiplayerDataPathOverride = null;
                if (directory != null && Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        /// <summary>
        /// Verifies that a remaining network manager is destroyed before the isolated directory is deleted.
        /// The teardown violation must still be reported after cleanup.
        /// </summary>
        /// <returns>An enumerator waiting for deferred destruction of the network manager.</returns>
        [UnityTest]
        public IEnumerator TeardownFailureDestroysRemainingNetworkManager()
        {
            Assert.That(NetworkManager.Singleton == null, Is.True);
            Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Null);

            IsolatedBackendDirectoryAttribute isolation = new();
            string directory = null;
            GameObject managerObject = null;
            try
            {
                Assert.That(isolation.BeforeTest(null).MoveNext(), Is.False);
                directory = BackendSyncUtil.MultiplayerDataPathOverride;
                Assert.That(Directory.Exists(directory), Is.True);

                managerObject = new GameObject("Remaining NetworkManager");
                NetworkManager manager = managerObject.AddComponent<NetworkManager>();
                Assert.That(manager != null, Is.True);
                Assert.That(NetworkManager.Singleton, Is.SameAs(manager));

                IEnumerator cleanup = isolation.AfterTest(null);
                AssertionException failure = null;
                while (true)
                {
                    bool moved;
                    try
                    {
                        moved = cleanup.MoveNext();
                    }
                    catch (AssertionException exception)
                    {
                        failure = exception;
                        break;
                    }

                    if (!moved)
                    {
                        break;
                    }
                    yield return cleanup.Current;
                }

                Assert.That(failure, Is.Not.Null, "The remaining network manager was not reported.");
                Assert.That(failure.Message, Does.Contain("The network manager is still active."));
                Assert.That(manager == null, Is.True);
                Assert.That(NetworkManager.Singleton == null, Is.True);
                Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Null);
                Assert.That(Directory.Exists(directory), Is.False);
                Assert.That(isolation.AfterTest(null).MoveNext(), Is.False);
            }
            finally
            {
                if (managerObject != null)
                {
                    Object.Destroy(managerObject);
                }
                BackendSyncUtil.MultiplayerDataPathOverride = null;
                if (directory != null && Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }
    }
}
