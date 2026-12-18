using Cysharp.Threading.Tasks;
using NUnit.Framework;
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.Net.Util;
using SEE.UserSettings;
using SEE.Utils;
using System.Collections.Concurrent;
using System.Linq;
using SEE.Net.Util.FileSync;

namespace SEE.Net
{
    /// <summary>
    /// Tests backend login requests against a local HTTP endpoint and verifies cancellation on network shutdown.
    /// Requires an isolated host without a configured backend server ID.
    /// </summary>
    internal class TestBackendSync : TestSEEGame
    {
        /// <summary>
        /// Restores the resources and backend settings owned by the current file synchronization test.
        /// </summary>
        private Action fileSyncCleanup;

        /// <summary>
        /// The currently accepted HTTP client owned by the file synchronization test, or null.
        /// </summary>
        private TcpClient fileSyncClient;

        /// <summary>
        /// Releases file synchronization test resources even if a nested test enumerator fails.
        /// </summary>
        /// <returns>An enumerator that completes after cleanup.</returns>
        [UnityTearDown]
        public IEnumerator TearDownFileChangeSynchronization()
        {
            CleanupFileChangeSynchronization();
            yield break;
        }

        /// <summary>
        /// Runs the registered cleanup once and clears it before invocation.
        /// </summary>
        private void CleanupFileChangeSynchronization()
        {
            Action cleanup = fileSyncCleanup;
            fileSyncCleanup = null;
            cleanup?.Invoke();
        }

        /// <summary>
        /// Verifies that a successful HTTP response completes the backend login successfully.
        /// </summary>
        /// <returns>An enumerator that waits for the login to complete.</returns>
        [UnityTest]
        public IEnumerator TestLoginSuccess()
        {
            yield return RunLoginTest(false);
        }

        /// <summary>
        /// Verifies that shutting down the network cancels a login with an outstanding HTTP response.
        /// </summary>
        /// <returns>An enumerator that waits for the cancellation of the login.</returns>
        [UnityTest]
        public IEnumerator TestLoginCancelledOnShutdown()
        {
            yield return RunLoginTest(true);
        }

        /// <summary>
        /// Sends a login request to a temporary local HTTP endpoint and either responds or shuts down the network.
        /// Restores the original backend settings and releases the test server even if an assertion fails.
        /// </summary>
        /// <param name="shutdown">Whether to shut down the network instead of responding to the request.</param>
        /// <returns>An enumerator that waits for the login result.</returns>
        private static IEnumerator RunLoginTest(bool shutdown)
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost, Is.True, "The host is not ready.");
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            CancellationToken sessionToken = GetSessionToken();
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            TcpListener listener = new(IPAddress.Loopback, 0);
            TcpClient client = null;
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "TestBackend";

                Task<bool> login = BackendSyncUtil.LogInAsync(cancellation.Token).AsTask();
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!listener.Pending() && !login.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(listener.Pending(), Is.True, "The login did not reach the local HTTP endpoint.");
                client = listener.AcceptTcpClient();
                using NetworkStream stream = client.GetStream();
                StringBuilder request = new();
                byte[] buffer = new byte[4096];
                while (!request.ToString().Contains("\r\n\r\n") && Time.realtimeSinceStartup < deadline)
                {
                    if (stream.DataAvailable)
                    {
                        int count = stream.Read(buffer, 0, buffer.Length);
                        request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                    }
                    else
                    {
                        yield return null;
                    }
                }
                Assert.That(request.ToString(), Does.Contain("\r\n\r\n"), "Incomplete HTTP request headers.");
                Assert.That(request.ToString(), Does.StartWith("POST /api/v1/user/signin HTTP/"));
                Assert.That(login.IsCompleted, Is.False, "The login completed before receiving a response.");

                if (shutdown)
                {
                    manager.Shutdown();
                }
                else
                {
                    byte[] response = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                    stream.Write(response, 0, response.Length);
                }

                deadline = Time.realtimeSinceStartup + 10f;
                while (!login.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(login.IsCompleted, Is.True, "The login did not complete after the response or shutdown.");
                if (shutdown)
                {
                    Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session token was not cancelled.");
                    Assert.Catch<OperationCanceledException>(() => login.GetAwaiter().GetResult());
                }
                else
                {
                    Assert.That(login.GetAwaiter().GetResult(), Is.True, "The backend login failed.");
                    Assert.That(sessionToken.IsCancellationRequested, Is.False, "The active session was cancelled.");
                }
            }
            finally
            {
                cancellation.Cancel();
                client?.Dispose();
                listener.Stop();
                settings.BackendServerAPI = previousApi;
                settings.RoomPassword = previousPassword;
                Network.ServerId = previousServerId;
            }
        }

        /// <summary>
        /// Verifies that a complete download stores the exact response body in the target file.
        /// </summary>
        /// <returns>An enumerator that waits for the download to complete.</returns>
        [UnityTest]
        public IEnumerator TestDownloadSuccess()
        {
            yield return RunDownloadTest(false);
        }

        /// <summary>
        /// Verifies that network shutdown cancels a download and removes its incomplete target file.
        /// </summary>
        /// <returns>An enumerator that waits for cancellation and file removal.</returns>
        [UnityTest]
        public IEnumerator TestDownloadCancelledOnShutdown()
        {
            yield return RunDownloadTest(true);
        }

        /// <summary>
        /// Downloads a file from a local HTTP endpoint and either completes or interrupts the response.
        /// Restores the backend settings and removes temporary files even if an assertion fails.
        /// </summary>
        /// <param name="shutdown">Whether to shut down the network during the download.</param>
        /// <returns>An enumerator that waits for the download result.</returns>
        private static IEnumerator RunDownloadTest(bool shutdown)
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost, Is.True, "The host is not ready.");
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            CancellationToken sessionToken = GetSessionToken();
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            string directory = Path.Combine(Path.GetTempPath(), "SEE-Backend-" + Guid.NewGuid().ToString("N"));
            string targetPath = Path.Combine(directory, "download.bin");
            TcpListener listener = new(IPAddress.Loopback, 0);
            TcpClient client = null;
            try
            {
                Directory.CreateDirectory(directory);
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";

                MethodInfo method = typeof(BackendSyncUtil).GetMethod("DownloadFileAsync",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(method, Is.Not.Null, "The backend download method was not found.");
                UniTask<bool> operation = (UniTask<bool>)method.Invoke(null,
                    new object[] { "TestFile", targetPath, cancellation.Token });
                Task<bool> download = operation.AsTask();
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!listener.Pending() && !download.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(listener.Pending(), Is.True, "The download did not reach the local HTTP endpoint.");
                client = listener.AcceptTcpClient();
                client.SendTimeout = 2000;
                using NetworkStream stream = client.GetStream();
                StringBuilder request = new();
                byte[] buffer = new byte[4096];
                deadline = Time.realtimeSinceStartup + 10f;
                while (!request.ToString().Contains("\r\n\r\n") && Time.realtimeSinceStartup < deadline)
                {
                    if (stream.DataAvailable)
                    {
                        int count = stream.Read(buffer, 0, buffer.Length);
                        request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                    }
                    else
                    {
                        yield return null;
                    }
                }
                Assert.That(request.ToString(), Does.Contain("\r\n\r\n"), "Incomplete HTTP request headers.");
                Assert.That(request.ToString(), Does.StartWith("GET /api/v1/file/download?id=TestFile HTTP/"));

                byte[] content = new byte[128 * 1024];
                for (int i = 0; i < content.Length; i++)
                {
                    content[i] = (byte)(i % 251);
                }
                string headers = $"HTTP/1.1 200 OK\r\nContent-Length: {content.Length}\r\n"
                    + "Content-Type: application/octet-stream\r\nConnection: close\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                stream.Write(headerBytes, 0, headerBytes.Length);
                int bytesToSend = shutdown ? content.Length / 2 : content.Length;
                stream.Write(content, 0, bytesToSend);

                if (shutdown)
                {
                    deadline = Time.realtimeSinceStartup + 10f;
                    while (!HasPartialFile() && !download.IsCompleted && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(HasPartialFile(), Is.True, "No partial download was written to disk.");
                    Assert.That(download.IsCompleted, Is.False, "The incomplete download completed unexpectedly.");
                    manager.Shutdown();
                }

                deadline = Time.realtimeSinceStartup + 10f;
                while (!download.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(download.IsCompleted, Is.True, "The download did not complete after response or shutdown.");
                if (shutdown)
                {
                    Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session token was not cancelled.");
                    Assert.Catch<OperationCanceledException>(() => download.GetAwaiter().GetResult());
                    deadline = Time.realtimeSinceStartup + 5f;
                    while (File.Exists(targetPath) && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(File.Exists(targetPath), Is.False, "The incomplete download was not removed.");
                }
                else
                {
                    Assert.That(download.GetAwaiter().GetResult(), Is.True, "The backend download failed.");
                    Assert.That(File.Exists(targetPath), Is.True, "The downloaded file is missing.");
                    CollectionAssert.AreEqual(content, File.ReadAllBytes(targetPath));
                    Assert.That(sessionToken.IsCancellationRequested, Is.False, "The active session was cancelled.");
                }
            }
            finally
            {
                cancellation.Cancel();
                client?.Dispose();
                listener.Stop();
                settings.BackendServerAPI = previousApi;
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }

            /// <summary>
            /// Checks whether the download has written at least one byte to the target file.
            /// </summary>
            /// <returns>True if the file exists and contains downloaded data; otherwise, false.</returns>
            bool HasPartialFile()
            {
                return File.Exists(targetPath) && new FileInfo(targetPath).Length > 0;
            }
        }

        /// <summary>
        /// Verifies that a file update sends the expected path and file content to the backend.
        /// </summary>
        /// <returns>An enumerator that waits for the upload to complete.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestUploadSuccess()
        {
            yield return RunUploadTest(false);
        }

        /// <summary>
        /// Verifies that shutdown cancels an outstanding file update and prevents subsequent updates
        /// using the cancelled session token.
        /// </summary>
        /// <returns>An enumerator that waits for cancellation and verifies rejection of a later upload.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestUploadCancelledOnShutdown()
        {
            yield return RunUploadTest(true);
        }

        /// <summary>
        /// Sends a file update to an isolated local HTTP endpoint and either responds or stops the network.
        /// Restores the backend settings and removes only the directory created for this test.
        /// </summary>
        /// <param name="shutdown">Whether to stop the network while the HTTP response is outstanding.</param>
        /// <returns>An enumerator that waits for the upload and checks the expected outcome.</returns>
        private static IEnumerator RunUploadTest(bool shutdown)
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost, Is.True, "The host is not ready.");
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousServerId = Network.ServerId;
            CancellationToken sessionToken = GetSessionToken();
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            string projectType = "SEE-UploadTest-" + Guid.NewGuid().ToString("N");
            string directory = Path.Combine(BackendSyncUtil.MultiplayerDataPath, projectType);
            string path = Path.Combine(directory, "upload.txt");
            const string content = "SEE backend upload test";
            TcpListener listener = new(IPAddress.Loopback, 0);
            TcpClient client = null;
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(path, Encoding.ASCII.GetBytes(content));
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                Network.ServerId = "TestBackend";

                Task upload = BackendSyncUtil.SendFileChangeToServerAsync(path, cancellation.Token).AsTask();
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!listener.Pending() && !upload.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(listener.Pending(), Is.True, "The upload did not reach the local HTTP endpoint.");
                client = listener.AcceptTcpClient();
                client.SendTimeout = 2000;
                using NetworkStream stream = client.GetStream();
                StringBuilder request = new();
                byte[] buffer = new byte[4096];
                int headerEnd = -1;
                deadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < deadline)
                {
                    if (stream.DataAvailable)
                    {
                        int count = stream.Read(buffer, 0, buffer.Length);
                        request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                        headerEnd = request.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        if (headerEnd >= 0 && request.Length >= headerEnd + 4 + content.Length)
                        {
                            break;
                        }
                    }
                    else
                    {
                        yield return null;
                    }
                }
                Assert.That(headerEnd, Is.GreaterThanOrEqualTo(0), "Incomplete HTTP request headers.");
                string expectedRequest = "POST /api/v1/server/updateProjectFile?id=TestBackend"
                    + $"&projectType={projectType}&filePath=upload.txt HTTP/";
                Assert.That(request.ToString(), Does.StartWith(expectedRequest));
                Assert.That(request.ToString().Substring(headerEnd + 4), Is.EqualTo(content),
                            "The uploaded file content differs from the original.");
                Assert.That(upload.IsCompleted, Is.False, "The upload completed before receiving a response.");

                if (shutdown)
                {
                    manager.Shutdown();
                }
                else
                {
                    byte[] response = Encoding.ASCII.GetBytes(
                        "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                    stream.Write(response, 0, response.Length);
                }

                deadline = Time.realtimeSinceStartup + 10f;
                while (!upload.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(upload.IsCompleted, Is.True, "The upload did not complete after response or shutdown.");
                if (shutdown)
                {
                    Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session token was not cancelled.");
                    Assert.Catch<OperationCanceledException>(() => upload.GetAwaiter().GetResult());

                    // An old token must reject a later upload before accessing the file or sending a request.
                    string missingPath = Path.Combine(directory, "missing.txt");
                    Task lateUpload = BackendSyncUtil.SendFileChangeToServerAsync(missingPath, sessionToken).AsTask();
                    deadline = Time.realtimeSinceStartup + 5f;
                    while (!lateUpload.IsCompleted && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(lateUpload.IsCompleted, Is.True, "The late upload did not finish.");
                    Assert.Catch<OperationCanceledException>(() => lateUpload.GetAwaiter().GetResult());
                    Assert.That(listener.Pending(), Is.False, "The cancelled session opened another connection.");
                }
                else
                {
                    upload.GetAwaiter().GetResult();
                    Assert.That(sessionToken.IsCancellationRequested, Is.False, "The active session was cancelled.");
                }
            }
            finally
            {
                cancellation.Cancel();
                client?.Dispose();
                listener.Stop();
                settings.BackendServerAPI = previousApi;
                Network.ServerId = previousServerId;
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        /// <summary>
        /// Verifies that consecutive local writes, deletion and recreation are sent to the backend without an echo.
        /// </summary>
        /// <returns>An enumerator waiting for the local file operations and their HTTP requests.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestConsecutiveLocalFileChanges()
        {
            yield return VerifyFileChangeSynchronization(false);
        }

        /// <summary>
        /// Verifies that incoming backend changes are not uploaded again and do not suppress subsequent local changes.
        /// </summary>
        /// <returns>An enumerator waiting for the incoming changes and subsequent local HTTP requests.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestRemoteFileChangesDoNotUpload()
        {
            yield return VerifyFileChangeSynchronization(true);
        }

        /// <summary>
        /// Initializes file synchronization against a local HTTP endpoint with one existing project file.
        /// Exercises consecutive local changes or incoming backend changes followed by genuine local changes.
        /// Registers cleanup before starting asynchronous work so failed test enumerators cannot leak test state.
        /// </summary>
        /// <param name="remoteChanges">Whether to exercise changes received from the backend.</param>
        /// <returns>An enumerator waiting for initialization and the expected file synchronization requests.</returns>
        private IEnumerator VerifyFileChangeSynchronization(bool remoteChanges)
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            Assert.That(GetActiveWatcher(), Is.Null, "A watcher is already active.");
            Assert.That(fileSyncCleanup, Is.Null, "A previous file synchronization test was not cleaned up.");
            Assert.That(BackendSyncUtil.MultiplayerDataPathOverride, Is.Not.Null);
            string directory = BackendSyncUtil.MultiplayerDataPath;
            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty);
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(GetSessionToken());
            string projectType = "SEE-FileSync-" + Guid.NewGuid().ToString("N");
            const string fileName = "payload.txt";
            const string renamedFileName = "renamed.txt";
            string projectDirectory = Path.Combine(directory, projectType);
            string path = Path.Combine(projectDirectory, fileName);
            string renamedPath = Path.Combine(projectDirectory, renamedFileName);
            string metadata = "[{\"id\":\"TestFile\",\"name\":\"" + projectType + "/" + fileName
                + "\",\"contentType\":\"application/octet-stream\",\"projectType\":\"" + projectType + "\"}]";
            TcpListener listener = new(IPAddress.Loopback, 0);
            fileSyncCleanup = () =>
            {
                try
                {
                    cancellation.Cancel();
                    FileWatcher.StopWatching();
                }
                finally
                {
                    settings.BackendServerAPI = previousApi;
                    settings.RoomPassword = previousPassword;
                    Network.ServerId = previousServerId;
                    fileSyncClient?.Dispose();
                    fileSyncClient = null;
                    listener.Stop();
                    cancellation.Dispose();
                    if (Directory.Exists(projectDirectory))
                    {
                        Directory.Delete(projectDirectory, true);
                    }
                }
            };

            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "TestBackend";
                Task initialization = BackendSyncUtil.InitializeCitiesAsync(cancellation.Token).AsTask();
                yield return RespondToFileSyncRequest(listener, "POST /api/v1/user/signin HTTP/");
                Directory.CreateDirectory(projectDirectory);
                yield return RespondToFileSyncRequest(
                    listener, "GET /api/v1/server/files?id=TestBackend HTTP/", metadata, "application/json");
                yield return RespondToFileSyncRequest(
                    listener, "GET /api/v1/file/download?id=TestFile HTTP/", "Original", "application/octet-stream");

                float deadline = Time.realtimeSinceStartup + 10f;
                while (!initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(initialization.IsCompleted, Is.True, "Backend initialization did not complete.");
                initialization.GetAwaiter().GetResult();
                FileSystemWatcher watcher = GetActiveWatcher();
                Assert.That(watcher != null && watcher.EnableRaisingEvents, Is.True);
                Assert.That(File.ReadAllText(path), Is.EqualTo("Original"));

                if (!remoteChanges)
                {
                    yield return WriteLocalFileAndExpectUpload(listener, projectType, path, "First local change");
                    yield return WriteLocalFileAndExpectUpload(listener, projectType, path, "Second local change");

                    File.Delete(path);
                    string deletionRequest = "POST /api/v1/server/deleteProjectFile?id=TestBackend"
                        + $"&projectType={projectType}&filePath={fileName} HTTP/";
                    yield return RespondToFileSyncRequest(listener, deletionRequest);
                    yield return AssertNoFileSyncRequest(listener, "The local deletion was uploaded more than once.");
                    yield return WriteLocalFileAndExpectUpload(listener, projectType, path, "Locally recreated file");
                }
                else
                {
                    ConcurrentQueue<FileSystemEventArgs> observedEvents = new();
                    watcher.Changed += (_, e) => observedEvents.Enqueue(e);
                    watcher.Created += (_, e) => observedEvents.Enqueue(e);
                    watcher.Renamed += (_, e) => observedEvents.Enqueue(e);
                    watcher.Deleted += (_, e) => observedEvents.Enqueue(e);

                    BackendSyncUtil.UpdateFileInProject(new FileUpdateEvent
                    {
                        ProjectType = projectType,
                        FileName = fileName,
                        FileContent = "Remote update"
                    });
                    Assert.That(File.ReadAllText(path), Is.EqualTo("Remote update"));
                    yield return AssertRemoteChangeNotUploaded(listener, observedEvents, path);
                    yield return WriteLocalFileAndExpectUpload(
                        listener, projectType, path, "Local after remote update");

                    observedEvents.Clear();
                    BackendSyncUtil.RenameFileInProject(new FileRenameEvent
                    {
                        ProjectType = projectType,
                        FileName = fileName,
                        NewFileName = renamedFileName
                    });
                    Assert.That(File.Exists(path), Is.False);
                    Assert.That(File.Exists(renamedPath), Is.True);
                    yield return AssertRemoteChangeNotUploaded(listener, observedEvents, renamedPath);
                    yield return WriteLocalFileAndExpectUpload(
                        listener, projectType, renamedPath, "Local after remote rename");

                    observedEvents.Clear();
                    BackendSyncUtil.DeleteFileInProject(new FileEvent
                    {
                        ProjectType = projectType,
                        FileName = renamedFileName
                    });
                    Assert.That(File.Exists(renamedPath), Is.False);
                    yield return AssertRemoteChangeNotUploaded(listener, observedEvents, renamedPath);
                    yield return WriteLocalFileAndExpectUpload(
                        listener, projectType, renamedPath, "Local after remote deletion");
                }
            }
            finally
            {
                CleanupFileChangeSynchronization();
            }
        }

        /// <summary>
        /// Verifies that shutdown cancels the metadata request before downloading files or registering a watcher.
        /// Uses the download pipeline directly to avoid clearing the local multiplayer directory.
        /// </summary>
        /// <returns>An enumerator that waits for the cancellation of the download pipeline.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDownloadPipelineCancelledWhileFetchingMetadata()
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            Assert.That(GetActiveWatcher(), Is.Null, "A watcher is already active.");
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost, Is.True, "The host is not ready.");
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            CancellationToken sessionToken = GetSessionToken();
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            TcpListener listener = new(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "TestBackend";
                MethodInfo method = typeof(BackendSyncUtil).GetMethod("DownloadAllFilesAsync",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(method, Is.Not.Null, "The backend download pipeline was not found.");
                UniTask operation = (UniTask)method.Invoke(null, new object[] { cancellation.Token });
                Task initialization = operation.AsTask();
                string[] expectedRequests =
                {
                    "POST /api/v1/user/signin HTTP/",
                    "GET /api/v1/server/files?id=TestBackend HTTP/"
                };
                foreach (string expectedRequest in expectedRequests)
                {
                    float deadline = Time.realtimeSinceStartup + 10f;
                    while (!listener.Pending() && !initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(listener.Pending(), Is.True,
                                $"The request did not reach the endpoint: {expectedRequest}");
                    using TcpClient client = listener.AcceptTcpClient();
                    client.SendTimeout = 2000;
                    using NetworkStream stream = client.GetStream();
                    yield return AssertHttpRequest(stream, expectedRequest);
                    Assert.That(initialization.IsCompleted, Is.False, "The pipeline completed before the response.");
                    if (expectedRequest == expectedRequests[0])
                    {
                        byte[] response = Encoding.ASCII.GetBytes(
                            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK");
                        stream.Write(response, 0, response.Length);
                    }
                    else
                    {
                        Assert.That(GetActiveWatcher(), Is.Null, "A watcher was registered before fetching metadata.");
                        manager.Shutdown();
                        deadline = Time.realtimeSinceStartup + 10f;
                        while (!initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                        {
                            yield return null;
                        }
                        Assert.That(initialization.IsCompleted, Is.True, "The pipeline did not complete on shutdown.");
                        Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session was not cancelled.");
                        Assert.Catch<OperationCanceledException>(() => initialization.GetAwaiter().GetResult());
                        Assert.That(GetActiveWatcher(), Is.Null, "A watcher was registered after shutdown.");
                        Assert.That(listener.Pending(), Is.False, "The pipeline opened an additional connection.");
                    }
                }
            }
            finally
            {
                cancellation.Cancel();
                listener.Stop();
                FileWatcher.StopWatching();
                settings.BackendServerAPI = previousApi;
                settings.RoomPassword = previousPassword;
                Network.ServerId = previousServerId;
            }
        }

        /// <summary>
        /// Waits for the HTTP request headers and the declared request body on a local test connection.
        /// </summary>
        /// <param name="stream">The stream of the accepted TCP connection.</param>
        /// <param name="expectedRequest">The expected prefix of the HTTP request line.</param>
        /// <param name="expectedBody">The expected ASCII request body, or null if its content is not checked.</param>
        /// <returns>An enumerator that completes when the request has been received and verified.</returns>
        private static IEnumerator AssertHttpRequest(
            NetworkStream stream,
            string expectedRequest,
            string expectedBody = null)
        {
            StringBuilder request = new();
            byte[] buffer = new byte[4096];
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (stream.DataAvailable)
                {
                    int count = stream.Read(buffer, 0, buffer.Length);
                    request.Append(Encoding.ASCII.GetString(buffer, 0, count));
                    string text = request.ToString();
                    int headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (headerEnd >= 0)
                    {
                        int contentLength = 0;
                        string[] headers =
                            text.Substring(0, headerEnd).Split(new[] { "\r\n" }, StringSplitOptions.None);
                        foreach (string header in headers)
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                contentLength = int.Parse(header.Substring("Content-Length:".Length).Trim());
                            }
                        }
                        if (text.Length >= headerEnd + 4 + contentLength)
                        {
                            Assert.That(text, Does.StartWith(expectedRequest));
                            if (expectedBody != null)
                            {
                                Assert.That(text.Substring(headerEnd + 4, contentLength), Is.EqualTo(expectedBody));
                            }
                            yield break;
                        }
                    }
                }
                yield return null;
            }
            Assert.Fail($"Incomplete HTTP request: {expectedRequest}");
        }

        /// <summary>
        /// Receives and verifies a file synchronization request at the local test endpoint and sends a response.
        /// </summary>
        /// <param name="listener">The local HTTP endpoint.</param>
        /// <param name="expectedRequest">The expected prefix of the HTTP request line.</param>
        /// <param name="responseContent">The response body.</param>
        /// <param name="contentType">The content type of the response.</param>
        /// <param name="expectedBody">The expected ASCII request body, or null if its content is not checked.</param>
        /// <returns>An enumerator waiting for the request.</returns>
        private IEnumerator RespondToFileSyncRequest(
            TcpListener listener,
            string expectedRequest,
            string responseContent = "OK",
            string contentType = "text/plain",
            string expectedBody = null)
        {
            float deadline = Time.realtimeSinceStartup + 10f;
            while (!listener.Pending() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(listener.Pending(), Is.True, $"The expected request was not received: {expectedRequest}");
            TcpClient client = listener.AcceptTcpClient();
            fileSyncClient = client;
            try
            {
                client.SendTimeout = 2000;
                using NetworkStream stream = client.GetStream();
                yield return AssertHttpRequest(stream, expectedRequest, expectedBody);
                byte[] response = Encoding.ASCII.GetBytes(responseContent);
                string headers = $"HTTP/1.1 200 OK\r\nContent-Length: {response.Length}\r\n"
                    + $"Content-Type: {contentType}\r\nConnection: close\r\n\r\n";
                byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                stream.Write(headerBytes, 0, headerBytes.Length);
                stream.Write(response, 0, response.Length);
            }
            finally
            {
                client.Dispose();
                if (ReferenceEquals(fileSyncClient, client))
                {
                    fileSyncClient = null;
                }
            }
        }

        /// <summary>
        /// Writes a local project file and verifies that the backend receives exactly one update with its new content.
        /// </summary>
        /// <param name="listener">The local HTTP endpoint.</param>
        /// <param name="projectType">The containing project directory name.</param>
        /// <param name="path">The absolute path of the file directly within that project directory.</param>
        /// <param name="content">The ASCII text to write and expect in the upload.</param>
        /// <returns>An enumerator waiting for the upload and observing possible duplicate requests.</returns>
        private IEnumerator WriteLocalFileAndExpectUpload(
            TcpListener listener,
            string projectType,
            string path,
            string content)
        {
            File.WriteAllText(path, content);
            string expectedRequest = "POST /api/v1/server/updateProjectFile?id=TestBackend"
                + $"&projectType={projectType}&filePath={Path.GetFileName(path)} HTTP/";
            yield return RespondToFileSyncRequest(listener, expectedRequest, expectedBody: content);
            yield return AssertNoFileSyncRequest(listener, $"The local change was uploaded more than once: {path}");
        }

        /// <summary>
        /// Observes the same underlying watcher used by synchronization to verify a remote event was delivered.
        /// Then verifies that the event did not cause an upload to the backend.
        /// </summary>
        /// <param name="listener">The local HTTP endpoint.</param>
        /// <param name="observedEvents">The file system notifications observed by the test.</param>
        /// <param name="path">The path expected in the underlying watcher events.</param>
        /// <returns>An enumerator waiting for the file system event and observing possible uploads.</returns>
        private static IEnumerator AssertRemoteChangeNotUploaded(
            TcpListener listener,
            ConcurrentQueue<FileSystemEventArgs> observedEvents,
            string path)
        {
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline && !observedEvents.Any(e => e.FullPath == path))
            {
                yield return null;
            }
            Assert.That(observedEvents.Any(e => e.FullPath == path), Is.True,
                        $"No underlying file system event was observed for {path}.");
            yield return AssertNoFileSyncRequest(listener, $"A remote file change was uploaded again: {path}");
        }

        /// <summary>
        /// Observes the local endpoint for unexpected requests over multiple watcher polling cycles.
        /// </summary>
        /// <param name="listener">The local HTTP endpoint.</param>
        /// <param name="message">The assertion message if an unexpected request is received.</param>
        /// <returns>An enumerator waiting for the observation period to elapse.</returns>
        private static IEnumerator AssertNoFileSyncRequest(TcpListener listener, string message)
        {
            float deadline = Time.realtimeSinceStartup + 2f;
            while (!listener.Pending() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(listener.Pending(), Is.False, message);
        }

        /// <summary>
        /// Retrieves the active file system watcher for read-only inspection.
        /// </summary>
        /// <returns>The active watcher, or null if file monitoring is stopped.</returns>
        private static FileSystemWatcher GetActiveWatcher()
        {
            FieldInfo field =
                typeof(FileWatcher).GetField("activeWatcher", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "The active watcher field was not found.");
            return (FileSystemWatcher)field.GetValue(null);
        }

        /// <summary>
        /// Verifies that backend initialization downloads files and registers a watcher until network shutdown.
        /// </summary>
        /// <returns>An enumerator that waits for initialization and shutdown.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestInitializationSuccess()
        {
            yield return RunInitializationTest(false);
        }

        /// <summary>
        /// Verifies that shutdown during a file download cancels initialization without registering a watcher.
        /// </summary>
        /// <returns>An enumerator that waits for cancellation and verifies file cleanup.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestInitializationCancelledDuringDownload()
        {
            yield return RunInitializationTest(true);
        }

        /// <summary>
        /// Initializes the backend using a local HTTP endpoint and verifies the lifetime of the file watcher.
        /// Requires an empty or absent multiplayer directory because initialization recreates that directory.
        /// Restores the backend settings and removes only files and directories created by the test.
        /// </summary>
        /// <param name="shutdownDuringDownload">Whether to stop the network before the download completes.</param>
        /// <returns>An enumerator that waits for initialization or cancellation.</returns>
        private static IEnumerator RunInitializationTest(bool shutdownDuringDownload)
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            Assert.That(GetActiveWatcher(), Is.Null, "A watcher is already active.");
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost, Is.True, "The host is not ready.");
            string directory = BackendSyncUtil.MultiplayerDataPath.TrimEnd('/', '\\');
            bool directoryExisted = Directory.Exists(directory);
            if (directoryExisted)
            {
                Assert.That((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0, Is.True,
                            "The multiplayer directory must not be a symbolic link or junction.");
                Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty,
                            "The multiplayer directory must be empty before backend initialization.");
            }

            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            CancellationToken sessionToken = GetSessionToken();
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            string fileName = "SEE-Initialization-" + Guid.NewGuid().ToString("N") + ".bin";
            string path = Path.Combine(directory, fileName);
            byte[] content = new byte[128 * 1024];
            for (int i = 0; i < content.Length; i++)
            {
                content[i] = (byte)(i % 251);
            }
            string metadata = "[{\"id\":\"TestFile\",\"name\":\"" + fileName
                + "\",\"contentType\":\"application/octet-stream\",\"projectType\":\"TestProject\"}]";
            string[] requests =
            {
                "POST /api/v1/user/signin HTTP/",
                "GET /api/v1/server/files?id=TestBackend HTTP/",
                "GET /api/v1/file/download?id=TestFile HTTP/"
            };
            byte[][] responses = { Encoding.ASCII.GetBytes("OK"), Encoding.ASCII.GetBytes(metadata), content };
            TcpListener listener = new(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "TestBackend";
                Task initialization = BackendSyncUtil.InitializeCitiesAsync(cancellation.Token).AsTask();
                for (int i = 0; i < requests.Length; i++)
                {
                    float deadline = Time.realtimeSinceStartup + 10f;
                    while (!listener.Pending() && !initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(listener.Pending(), Is.True, $"The request did not reach the endpoint: {requests[i]}");
                    using TcpClient client = listener.AcceptTcpClient();
                    client.SendTimeout = 2000;
                    using NetworkStream stream = client.GetStream();
                    yield return AssertHttpRequest(stream, requests[i]);
                    Assert.That(initialization.IsCompleted, Is.False, "Initialization completed before the response.");
                    Assert.That(GetActiveWatcher(), Is.Null, "The watcher was registered before download completion.");
                    byte[] response = responses[i];
                    string contentType = i == 1 ? "application/json" : "application/octet-stream";
                    string headers = $"HTTP/1.1 200 OK\r\nContent-Length: {response.Length}\r\n"
                        + $"Content-Type: {contentType}\r\nConnection: close\r\n\r\n";
                    byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                    stream.Write(headerBytes, 0, headerBytes.Length);
                    bool interrupt = shutdownDuringDownload && i == requests.Length - 1;
                    stream.Write(response, 0, interrupt ? response.Length / 2 : response.Length);
                    if (interrupt)
                    {
                        deadline = Time.realtimeSinceStartup + 10f;
                        while (!HasPartialFile() && !initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                        {
                            yield return null;
                        }
                        Assert.That(HasPartialFile(), Is.True, "No partial download was written to disk.");
                        Assert.That(initialization.IsCompleted, Is.False, "The incomplete download completed.");
                        Assert.That(GetActiveWatcher(), Is.Null, "A watcher was registered during the download.");
                        manager.Shutdown();
                        deadline = Time.realtimeSinceStartup + 10f;
                        while (!initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                        {
                            yield return null;
                        }
                        Assert.That(initialization.IsCompleted, Is.True,
                                    "Initialization did not complete on shutdown.");
                    }
                }

                float completionDeadline = Time.realtimeSinceStartup + 10f;
                while (!initialization.IsCompleted && Time.realtimeSinceStartup < completionDeadline)
                {
                    yield return null;
                }
                Assert.That(initialization.IsCompleted, Is.True, "Initialization did not complete.");
                if (shutdownDuringDownload)
                {
                    Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session was not cancelled.");
                    Assert.Catch<OperationCanceledException>(() => initialization.GetAwaiter().GetResult());
                    float cleanupDeadline = Time.realtimeSinceStartup + 5f;
                    while (File.Exists(path) && Time.realtimeSinceStartup < cleanupDeadline)
                    {
                        yield return null;
                    }
                    Assert.That(File.Exists(path), Is.False, "The incomplete file was not removed.");
                }
                else
                {
                    initialization.GetAwaiter().GetResult();
                    Assert.That(File.Exists(path), Is.True, "The downloaded file is missing.");
                    CollectionAssert.AreEqual(content, File.ReadAllBytes(path));
                    FileSystemWatcher watcher = GetActiveWatcher();
                    Assert.That(watcher, Is.Not.Null, "The watcher was not registered.");
                    Assert.That(watcher.EnableRaisingEvents, Is.True, "The watcher is not enabled.");
                    Assert.That(Path.GetFullPath(watcher.Path).TrimEnd('/', '\\'),
                                Is.EqualTo(Path.GetFullPath(directory).TrimEnd('/', '\\')));
                    Assert.That(sessionToken.IsCancellationRequested, Is.False, "The session was cancelled early.");
                    manager.Shutdown();
                }

                float shutdownDeadline = Time.realtimeSinceStartup + 10f;
                while ((!sessionToken.IsCancellationRequested || GetActiveWatcher() != null)
                       && Time.realtimeSinceStartup < shutdownDeadline)
                {
                    yield return null;
                }
                Assert.That(sessionToken.IsCancellationRequested, Is.True, "The session was not cancelled.");
                Assert.That(GetActiveWatcher(), Is.Null, "A watcher remains after shutdown.");
                Assert.That(listener.Pending(), Is.False, "Initialization opened an unexpected connection.");
            }
            finally
            {
                cancellation.Cancel();
                listener.Stop();
                FileWatcher.StopWatching();
                settings.BackendServerAPI = previousApi;
                settings.RoomPassword = previousPassword;
                Network.ServerId = previousServerId;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                if (!directoryExisted && Directory.Exists(directory)
                    && Directory.GetFileSystemEntries(directory).Length == 0)
                {
                    Directory.Delete(directory);
                }
            }

            /// <summary>
            /// Checks whether an incomplete download has written data to the target file.
            /// </summary>
            /// <returns>True if the file exists and contains some but not all expected bytes.</returns>
            bool HasPartialFile()
            {
                return File.Exists(path) && new FileInfo(path).Length > 0 && new FileInfo(path).Length < content.Length;
            }
        }

        /// <summary>
        /// Verifies that callbacks and initialization from an old session cannot affect a new backend session.
        /// Uses two isolated host sessions and a local HTTP endpoint for each session.
        /// </summary>
        /// <returns>An enumerator that verifies both sessions and a file deletion in the new session.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestBackendSessionIsolation()
        {
            CancellationToken oldToken = GetSessionToken();
            yield return RunInitializationTest(false);
            Assert.That(oldToken.IsCancellationRequested, Is.True, "The old session was not cancelled.");
            yield return TearDown();
            yield return SetUp();

            CancellationToken newToken = GetSessionToken();
            Assert.That(newToken, Is.Not.EqualTo(oldToken), "The new session reused the old token.");
            Assert.That(GetActiveWatcher(), Is.Null, "A watcher remains from the previous session.");
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            string directory = BackendSyncUtil.MultiplayerDataPath.TrimEnd('/', '\\');
            bool directoryExisted = Directory.Exists(directory);
            if (directoryExisted)
            {
                Assert.That((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0, Is.True,
                            "The multiplayer directory must not be a symbolic link or junction.");
                Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty,
                            "The multiplayer directory must be empty before backend initialization.");
            }

            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(newToken);
            string projectType = "SEE-Isolation-" + Guid.NewGuid().ToString("N");
            string projectDirectory = Path.Combine(directory, projectType);
            const string fileName = "payload.bin";
            string path = Path.Combine(projectDirectory, fileName);
            byte[] content = Encoding.ASCII.GetBytes("New session data");
            string metadata = "[{\"id\":\"NewFile\",\"name\":\"" + projectType + "/" + fileName
                + "\",\"contentType\":\"application/octet-stream\",\"projectType\":\"" + projectType + "\"}]";
            string[] requests =
            {
                "POST /api/v1/user/signin HTTP/",
                "GET /api/v1/server/files?id=SecondBackend HTTP/",
                "GET /api/v1/file/download?id=NewFile HTTP/",
                "POST /api/v1/server/deleteProjectFile?id=SecondBackend"
                    + $"&projectType={projectType}&filePath={fileName} HTTP/"
            };
            byte[][] responses =
            {
                Encoding.ASCII.GetBytes("OK"), Encoding.ASCII.GetBytes(metadata), content, Encoding.ASCII.GetBytes("OK")
            };
            TcpListener listener = new(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "SecondBackend";
                Task initialization = BackendSyncUtil.InitializeCitiesAsync(cancellation.Token).AsTask();
                for (int i = 0; i < requests.Length; i++)
                {
                    if (i == 1)
                    {
                        // Prepare the directory for the file advertised in the metadata response.
                        Directory.CreateDirectory(projectDirectory);
                    }
                    if (i == 3)
                    {
                        float completionDeadline = Time.realtimeSinceStartup + 10f;
                        while (!initialization.IsCompleted && Time.realtimeSinceStartup < completionDeadline)
                        {
                            yield return null;
                        }
                        Assert.That(initialization.IsCompleted, Is.True, "The new initialization did not complete.");
                        initialization.GetAwaiter().GetResult();
                        FileSystemWatcher watcher = GetActiveWatcher();
                        Assert.That(watcher, Is.Not.Null, "The new session did not register a watcher.");
                        Assert.That(watcher.EnableRaisingEvents, Is.True, "The new watcher is not enabled.");
                        CollectionAssert.AreEqual(content, File.ReadAllBytes(path));

                        Task oldInitialization = BackendSyncUtil.InitializeCitiesAsync(oldToken).AsTask();
                        Assert.That(oldInitialization.IsCompleted, Is.True, "Old initialization was not rejected.");
                        Assert.Catch<OperationCanceledException>(() => oldInitialization.GetAwaiter().GetResult());
                        Task oldClientInitialization = BackendSyncUtil.InitializeClientAsync(oldToken).AsTask();
                        Assert.That(oldClientInitialization.IsCompleted, Is.True,
                                    "Old client initialization was not rejected.");
                        Assert.Catch<OperationCanceledException>(
                            () => oldClientInitialization.GetAwaiter().GetResult());
                        Assert.That(GetActiveWatcher(), Is.SameAs(watcher), "Old initialization replaced the watcher.");
                        CollectionAssert.AreEqual(content, File.ReadAllBytes(path));

                        InvokeOldFileCallbacks(projectDirectory, fileName, oldToken);
                        float quietDeadline = Time.realtimeSinceStartup + 2f;
                        while (!listener.Pending() && Time.realtimeSinceStartup < quietDeadline)
                        {
                            yield return null;
                        }
                        Assert.That(listener.Pending(), Is.False, "An old callback opened a new connection.");
                        Assert.That(GetActiveWatcher(), Is.SameAs(watcher), "An old callback replaced the watcher.");
                        CollectionAssert.AreEqual(content, File.ReadAllBytes(path));
                        Assert.That(newToken.IsCancellationRequested, Is.False, "The new session was cancelled.");

                        // A stale callback must not cause the new watcher to ignore this genuine deletion.
                        File.Delete(path);
                    }

                    float deadline = Time.realtimeSinceStartup + 10f;
                    while (!listener.Pending() && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(listener.Pending(), Is.True, $"The request did not reach the endpoint: {requests[i]}");
                    using TcpClient client = listener.AcceptTcpClient();
                    client.SendTimeout = 2000;
                    using NetworkStream stream = client.GetStream();
                    yield return AssertHttpRequest(stream, requests[i]);
                    byte[] response = responses[i];
                    string contentType = i == 1 ? "application/json" : "application/octet-stream";
                    string headers = $"HTTP/1.1 200 OK\r\nContent-Length: {response.Length}\r\n"
                        + $"Content-Type: {contentType}\r\nConnection: close\r\n\r\n";
                    byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                    stream.Write(headerBytes, 0, headerBytes.Length);
                    stream.Write(response, 0, response.Length);
                }
                Assert.That(newToken.IsCancellationRequested, Is.False, "The new session was cancelled.");
                Assert.That(listener.Pending(), Is.False, "An unexpected additional connection was opened.");
            }
            finally
            {
                cancellation.Cancel();
                FileWatcher.StopWatching();
                listener.Stop();
                settings.BackendServerAPI = previousApi;
                settings.RoomPassword = previousPassword;
                Network.ServerId = previousServerId;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                if (Directory.Exists(projectDirectory) && Directory.GetFileSystemEntries(projectDirectory).Length == 0)
                {
                    Directory.Delete(projectDirectory);
                }
                if (!directoryExisted && Directory.Exists(directory)
                    && Directory.GetFileSystemEntries(directory).Length == 0)
                {
                    Directory.Delete(directory);
                }
            }
        }

        /// <summary>
        /// Simulates delayed file callbacks that still carry the token of the previous network session.
        /// </summary>
        /// <param name="directory">The directory containing the file in the new session.</param>
        /// <param name="fileName">The name of the file in the new session.</param>
        /// <param name="oldToken">The cancelled token of the previous session.</param>
        private static void InvokeOldFileCallbacks(string directory, string fileName, CancellationToken oldToken)
        {
            string[] names = { "OnMultiplayerFileChange", "OnMultiplayerFileRenamed", "OnMultiplayerFileDeleted" };
            FileSystemEventArgs[] events =
            {
                new FileSystemEventArgs(WatcherChangeTypes.Changed, directory, fileName),
                new RenamedEventArgs(WatcherChangeTypes.Renamed, directory, fileName, "old.bin"),
                new FileSystemEventArgs(WatcherChangeTypes.Deleted, directory, fileName)
            };
            for (int i = 0; i < names.Length; i++)
            {
                MethodInfo method = typeof(BackendSyncUtil).GetMethod(names[i],
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.That(method, Is.Not.Null, $"The callback {names[i]} was not found.");
                method.Invoke(null, new object[] { null, events[i], oldToken });
            }
        }

        /// <summary>
        /// Verifies that backend initialization extracts flat and wrapped ZIP archives into the isolated
        /// multiplayer directory before registering the file watcher.
        /// </summary>
        /// <returns>An enumerator that waits for the downloads and verifies the extracted files.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestInitializationWithZipArchives()
        {
            Assert.That(string.IsNullOrEmpty(Network.ServerId), Is.True, "The test requires no backend server ID.");
            Assert.That(GetActiveWatcher(), Is.Null, "A watcher is already active.");
            string directory = BackendSyncUtil.MultiplayerDataPathOverride;
            Assert.That(directory, Is.Not.Null, "The isolated directory was not configured.");
            Assert.That(Directory.GetFileSystemEntries(directory), Is.Empty, "The isolated directory is not empty.");
            Network settings = UserSetting.Instance.Network;
            string previousApi = settings.BackendServerAPI;
            string previousPassword = settings.RoomPassword;
            string previousServerId = Network.ServerId;
            using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                GetSessionToken());
            byte[] flatContent = Encoding.ASCII.GetBytes("Flat archive content");
            byte[] wrappedContent = Encoding.ASCII.GetBytes("Wrapped archive content");
            byte[] flatArchive = CreateZipArchive("payload.bin", flatContent);
            byte[] wrappedArchive = CreateZipArchive("Root/payload.bin", wrappedContent);
            const string metadata = "[{\"id\":\"FlatFile\",\"name\":\"flat.zip\",\"contentType\":\"application/zip\","
                + "\"projectType\":\"TestFlat\"},{\"id\":\"WrappedFile\",\"name\":\"wrapped.zip\","
                + "\"contentType\":\"application/zip\",\"projectType\":\"TestWrapped\"}]";
            string[] requests =
            {
                "POST /api/v1/user/signin HTTP/",
                "GET /api/v1/server/files?id=TestBackend HTTP/",
                "GET /api/v1/file/download?id=FlatFile HTTP/",
                "GET /api/v1/file/download?id=WrappedFile HTTP/"
            };
            byte[][] responses = { Encoding.ASCII.GetBytes("OK"), Encoding.ASCII.GetBytes(metadata), flatArchive,
                wrappedArchive };
            TcpListener listener = new(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                settings.BackendServerAPI = $"http://127.0.0.1:{port}/api/v1/";
                settings.RoomPassword = "TestPassword";
                Network.ServerId = "TestBackend";
                Task initialization = BackendSyncUtil.InitializeCitiesAsync(cancellation.Token).AsTask();
                for (int i = 0; i < requests.Length; i++)
                {
                    float deadline = Time.realtimeSinceStartup + 10f;
                    while (!listener.Pending() && !initialization.IsCompleted && Time.realtimeSinceStartup < deadline)
                    {
                        yield return null;
                    }
                    Assert.That(listener.Pending(), Is.True, $"The request did not reach the endpoint: {requests[i]}");
                    using TcpClient client = listener.AcceptTcpClient();
                    client.SendTimeout = 2000;
                    using NetworkStream stream = client.GetStream();
                    yield return AssertHttpRequest(stream, requests[i]);
                    Assert.That(GetActiveWatcher(), Is.Null, "The watcher was registered before extraction.");
                    byte[] response = responses[i];
                    string contentType = i == 1 ? "application/json" : "application/octet-stream";
                    string headers = $"HTTP/1.1 200 OK\r\nContent-Length: {response.Length}\r\n"
                        + $"Content-Type: {contentType}\r\nConnection: close\r\n\r\n";
                    byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
                    stream.Write(headerBytes, 0, headerBytes.Length);
                    stream.Write(response, 0, response.Length);
                }

                float completionDeadline = Time.realtimeSinceStartup + 10f;
                while (!initialization.IsCompleted && Time.realtimeSinceStartup < completionDeadline)
                {
                    yield return null;
                }
                Assert.That(initialization.IsCompleted, Is.True, "Backend initialization did not complete.");
                initialization.GetAwaiter().GetResult();
                string flatDirectory = Path.Combine(directory, "TestFlat");
                string wrappedDirectory = Path.Combine(directory, "TestWrapped");
                CollectionAssert.AreEqual(flatArchive, File.ReadAllBytes(Path.Combine(directory, "flat.zip")));
                CollectionAssert.AreEqual(wrappedArchive, File.ReadAllBytes(Path.Combine(directory, "wrapped.zip")));
                CollectionAssert.AreEqual(flatContent, File.ReadAllBytes(Path.Combine(flatDirectory, "payload.bin")));
                CollectionAssert.AreEqual(wrappedContent,
                    File.ReadAllBytes(Path.Combine(wrappedDirectory, "payload.bin")));
                Assert.That(Directory.Exists(Path.Combine(wrappedDirectory, "Root")), Is.False);
                Assert.That(Directory.GetDirectories(directory, "tmp_*"), Is.Empty);
                FileSystemWatcher watcher = GetActiveWatcher();
                Assert.That(watcher, Is.Not.Null, "The watcher was not registered after extraction.");
                Assert.That(watcher.EnableRaisingEvents, Is.True);
                Assert.That(Path.GetFullPath(watcher.Path).TrimEnd('/', '\\'),
                            Is.EqualTo(Path.GetFullPath(directory).TrimEnd('/', '\\')));
            }
            finally
            {
                cancellation.Cancel();
                FileWatcher.StopWatching();
                listener.Stop();
                settings.BackendServerAPI = previousApi;
                settings.RoomPassword = previousPassword;
                Network.ServerId = previousServerId;
            }
        }

        /// <summary>
        /// Creates an in-memory ZIP archive containing a single file at the specified entry path.
        /// </summary>
        /// <param name="entryPath">The relative path of the file inside the archive.</param>
        /// <param name="content">The bytes to store in the archive entry.</param>
        /// <returns>The complete ZIP archive as a byte array.</returns>
        private static byte[] CreateZipArchive(string entryPath, byte[] content)
        {
            using MemoryStream buffer = new();
            using (ZipArchive archive = new(buffer, ZipArchiveMode.Create, true))
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryPath);
                using Stream stream = entry.Open();
                stream.Write(content, 0, content.Length);
            }
            return buffer.ToArray();
        }

        /// <summary>
        /// Obtains the active session token without exposing additional production interfaces for testing.
        /// </summary>
        /// <returns>The cancellation token owned by the active action network.</returns>
        private static CancellationToken GetSessionToken()
        {
            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            Assert.That(actionNetwork != null && actionNetwork.IsSpawned, Is.True, "The action network is not ready.");
            FieldInfo field = typeof(ActionNetwork).GetField("sessionCancellation",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "The session cancellation field was not found.");
            CancellationTokenSource source = (CancellationTokenSource)field.GetValue(actionNetwork);
            Assert.That(source, Is.Not.Null, "The session cancellation source is missing.");
            Assert.That(source.IsCancellationRequested, Is.False, "The session is already cancelled.");
            return source.Token;
        }
    }
}
