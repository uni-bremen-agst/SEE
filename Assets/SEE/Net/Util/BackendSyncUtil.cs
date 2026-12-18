using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;
using SEE.Game.City;
using SEE.UserSettings;
using SEE.Net.Util.FileSync;
using SEE.UI.Notification;
using SEE.Utils;
using SEE.Utils.Paths;
using SEE.Graphs.Utils;

namespace SEE.Net.Util
{
    /// <summary>
    /// Utility to synchronize files from the SEE backend.
    /// </summary>
    internal class BackendSyncUtil
    {
        /// <summary>
        /// Associates the Code City types with the paths to find the matching game objects.
        /// </summary>
        private static readonly Dictionary<string, string> cities = new()
        {
            {"SEECity",          "ImplementationTable/CodeCity"},
            {"DiffCity",         "DiffTable/DiffCity"},
            {"SEECityEvolution", "EvolutionTable/EvolutionCity"},
            {"SEEJlgCity",       "DynamicTable/DynamicCity"},
            {"SEEReflexionCity", "ArchitectureTable/ReflexionCity"},
        };

        /// <summary>
        /// Where multiplayer files are stored locally relative to the streaming assets.
        /// This is a dedicated directory where only files are stored that are downloaded from the backend.
        /// </summary>
        private const string serverContentDirectory = "Multiplayer/";

        /// <summary>
        /// An optional absolute multiplayer directory for isolated tests.
        /// Must only be changed when no network session is active.
        /// </summary>
        internal static string MultiplayerDataPathOverride { get; set; }

        /// <summary>
        /// Path to the local "Multiplayer" directory.
        /// In this directory, files from the backend server will be stored.
        /// Those files will also be synced when modified by the current user or a different remote user.
        /// </summary>
        /// <remarks>
        /// Defaults to the multiplayer directory within the streaming assets unless an absolute override is set.
        /// </remarks>
        public static string MultiplayerDataPath =>
            MultiplayerDataPathOverride ?? Path.Combine(Application.streamingAssetsPath, serverContentDirectory);

        /// <summary>
        /// The data structure for logging into the backend.
        /// </summary>
        [Serializable]
        private struct LoginData
        {
            /// <summary>
            /// Name of the user.
            /// </summary>
            [JsonProperty(PropertyName = "username", Required = Required.Always)]
            public string Username;
            /// <summary>
            /// Password of the user
            /// </summary>
            [JsonProperty(PropertyName = "password", Required = Required.Always)]
            public string Password;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="username">User name as a value for <see cref="Username"/>.</param>
            /// <param name="password">Password as a value for <see cref="Password"/>.</param>
            /// <exception cref="ArgumentNullException">Thrown in case <paramref name="password"/> or
            /// <paramref name="username"/> is null or empty.</exception>
            public LoginData(string username, string password)
            {
                if (string.IsNullOrEmpty(username))
                {
                    throw new ArgumentNullException(nameof(username));
                }
                if (string.IsNullOrEmpty(password))
                {
                    throw new ArgumentNullException(nameof(password));
                }
                Username = username;
                Password = password;
            }

            public readonly override string ToString()
            {
                return JsonConvert.SerializeObject(this);
            }

            public static implicit operator string(LoginData loginData)
            {
                return loginData.ToString();
            }
        }

        /// <summary>
        /// The data structure for file metadata from the backend.
        /// </summary>
        [Serializable]
        private struct FileData
        {
            [JsonProperty(PropertyName = "id", Required = Required.Always)]
            public string Id;
            [JsonProperty(PropertyName = "name", Required = Required.Always)]
            public string Name;
            [JsonProperty(PropertyName = "contentType", Required = Required.Always)]
            public string ContentType;
            [JsonProperty(PropertyName = "projectType", Required = Required.Always)]
            public string ProjectType;
            [JsonProperty(PropertyName = "size")]
            public long Size;
            [JsonProperty(PropertyName = "creationTime")]
            public DateTime CreationTime;

            public static FileData FromJson(string json)
            {
                return JsonConvert.DeserializeObject<FileData>(json);
            }

            public readonly override string ToString()
            {
                return JsonConvert.SerializeObject(this);
            }

            public static implicit operator string(FileData fileData)
            {
                return fileData.ToString();
            }

            public static implicit operator FileData(string json)
            {
                return FromJson(json);
            }
        }

        /// <summary>
        /// Initializes the client by downloading files, synchronizing with the server and instantiating Code Cities.
        /// Requests action synchronization only if the original action network is still active after initialization.
        /// </summary>
        /// <param name="cancellationToken">The token of the original network session.</param>
        /// <returns>A task that completes after city initialization and the synchronization request, if applicable.
        /// </returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        internal static async UniTask InitializeClientAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            await InitializeCitiesAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (actionNetwork == null || !actionNetwork.IsSpawned
                || !ReferenceEquals(Network.ActionNetworkInst, actionNetwork))
            {
                return;
            }

            NetworkManager networkManager = actionNetwork.NetworkManager;
            if (networkManager != null && networkManager.IsListening && !networkManager.ShutdownInProgress)
            {
                actionNetwork.SyncClientServerRpc(networkManager.LocalClientId);
            }
        }

        /// <summary>
        /// Builds a zip file, which contains all snapshot files from <paramref name="snapshot"/>.
        /// </summary>
        /// <param name="snapshot">The snapshot to create the zip file from.</param>
        /// <returns>The path to the newly created zip file.</returns>
        private static string BuildSnapshotZip(SEECitySnapshot snapshot)
        {
            string snapshotsDir = Path.Combine(Path.GetTempPath(), "see-snapshot-" + Path.GetRandomFileName());
            Directory.CreateDirectory(snapshotsDir);

            Logger.Log($"Snapshot City name: {snapshot.CityName}, ConfigPath: {snapshot.ConfigPath}, GraphPath: {snapshot.GraphPath}, LayoutPath: {snapshot.LayoutPath}.\n");

            string cfgPath = CopyToDir(snapshot.ConfigPath, snapshotsDir);
            string graphPath = CopyToDir(snapshot.GraphPath, snapshotsDir);
            string layoutPath = CopyToDir(snapshot.LayoutPath, snapshotsDir);

            RenameFile(cfgPath, "Configuration");
            RenameFile(graphPath, "Graph");
            RenameFile(layoutPath, "Layout");

            if (snapshot is SEEReflexionCitySnapshot reflexionCitySnapshot)
            {
                // Copy additional files if snapshot is a SEEReflexionCitySnapshot
                string archPath = CopyToDir(reflexionCitySnapshot.ArchitectureGraphPath, snapshotsDir);
                string mappingPath = CopyToDir(reflexionCitySnapshot.MappingGraphPath, snapshotsDir);

                RenameFile(archPath, "Architecture");
                RenameFile(mappingPath, "Mapping");
                RenameFile(layoutPath, "Layout");
            }

            string snapshotZipPath = snapshotsDir + ".zip";
            Archiver.CreateArchive(snapshotsDir, snapshotZipPath);
            // Clear up zip directory
            Directory.Delete(snapshotsDir, true);

            return snapshotZipPath;

            string CopyToDir(string file, string targetDir)
            {
                string newFilePath = Path.Combine(targetDir, Path.GetFileName(file));
                File.Copy(file, newFilePath);
                return newFilePath;
            }

            void RenameFile(string filePath, string newFileName)
            {
                string extensions = String.Join("", Path.GetFileName(filePath)
                .Split('.')
                .Skip(1)
                .Select(x => "." + x));

                File.Move(filePath, Path.Combine(Path.GetDirectoryName(filePath), newFileName) + extensions);
            }
        }

        /// <summary>
        /// Creates an <see cref="UnityWebRequest"/> instance for uploading a file.
        /// Note that the request will not be actually sent by this method.
        /// </summary>
        /// <param name="url">The url of the request.</param>
        /// <param name="content">The file content</param>
        /// <param name="filename">The name of the file.</param>
        /// <returns>The request object.</returns>
        private static UnityWebRequest CreateFileUploadRequest(string url, byte[] content, string filename)
        {
            UnityWebRequest request = new(url, "POST")
            {
                uploadHandler = new UploadHandlerRaw(content)
                {
                    contentType = "application/octet-stream"
                },
                downloadHandler = new DownloadHandlerBuffer()
            };
            request.SetRequestHeader("Content-Type", "application/octet-stream");
            request.SetRequestHeader("X-Filename", Path.GetFileName(filename));

            return request;
        }

        /// <summary>
        /// Fetches all available snapshots from the server.
        /// This will not download the actual snapshot - refer to <see cref="DownloadSnapshotAsync"/> for this.
        /// </summary>
        /// <returns>A list with all snapshots.</returns>
        public static async UniTask<List<ServerSnapshot>> LoadSnapshotsAsync()
        {
            if (!await LogInAsync())
            {
                Logger.Log("Unable to load snapshots from server: User is not logged in.\n");
                return new List<ServerSnapshot>();
            }

            string url = $"{UserSetting.BackendServerAPI}server/snapshots?id={Network.ServerId}";
            using UnityWebRequest request = UnityWebRequest.Get(url);
            await request.SendWebRequest().ToUniTask();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to query snapshots from server: {request.error}.\n");
                return new List<ServerSnapshot>();
            }
            else
            {
                return JsonConvert.DeserializeObject<List<ServerSnapshot>>(request.downloadHandler.text);
            }
        }

        /// <summary>
        /// Loads the latest snapshot from the server.
        /// </summary>
        /// <returns>The latest snapshot. Can be null if no snapshot exist.</returns>
        public static async UniTask<ServerSnapshot> LoadLatestSnapshotAsync()
        {
            return (await LoadSnapshotsAsync()).OrderByDescending(x => x.CreationTime).FirstOrDefault();
        }

        /// <summary>
        /// Downloads the given snapshot <paramref name="snapshot"/> and saves the zip file at <paramref name="targetFileName"/>.
        /// </summary>
        /// <param name="snapshotId">The id of the snapshot to download.</param>
        /// <param name="targetFileName">The location, where the file should be saved</param>
        /// <returns>Returns true when the download was successful, false otherwise.</returns>
        public static async UniTask<bool> DownloadSnapshotAsync(Guid snapshotId, string targetFileName)
        {
            if (!await LogInAsync())
            {
                Logger.Log("Unable to download snapshot from server: User is not logged in.\n");
                return false;
            }

            string url = $"{UserSetting.BackendServerAPI}serversnapshot/{snapshotId}/download";
            using UnityWebRequest request = UnityWebRequest.Get(url);
            request.downloadHandler = new DownloadHandlerFile(targetFileName);
            UnityWebRequestAsyncOperation asyncOp = request.SendWebRequest();
            await asyncOp.ToUniTask();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Error while downloading snapshot file: {request.error}.\n");
                return false;
            }
            else
            {
                return true;
            }
        }

        /// <summary>
        /// Compresses and saves a <see cref="SEECitySnapshot"/> to the backend.
        /// </summary>
        /// <param name="snapshot">The snapshot to save.</param>
        /// <returns>An empty task.</returns>
        public static async UniTask SaveSnapshotsAsync(SEECitySnapshot snapshot)
        {
            Logger.Log("Try saving snapshot to backend.\n");

            string snapshotZipPath = BuildSnapshotZip(snapshot);

            if (!await LogInAsync())
            {
                Logger.LogError("Unable to save snapshot.\n");
                return;
            }

            string url = UserSetting.BackendServerAPI + "server/snapshots?id=" + Network.ServerId + "&city_name=" + snapshot.CityName;
            byte[] bytes = File.ReadAllBytes(snapshotZipPath);

            using UnityWebRequest request = CreateFileUploadRequest(url, bytes, snapshotZipPath);
            await request.SendWebRequest().ToUniTask();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to upload snapshot: {request.error}.\n");
            }
            else
            {
                Logger.Log("Snapshot uploaded successfully.\n");
                // Clean up old zip file
                File.Delete(snapshotZipPath);
            }
        }

        /// <summary>
        /// Downloads the multiplayer files and instantiates Code Cities.
        /// Stops any previous file monitoring before preparing the multiplayer directory.
        /// </summary>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>A task that completes after the cities have been initialized.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        internal static async UniTask InitializeCitiesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FileWatcher.StopWatching();
            if (!string.IsNullOrWhiteSpace(Network.ServerId) && !string.IsNullOrWhiteSpace(UserSetting.BackendDomain))
            {
                ClearMultiplayerData();
                await DownloadAllFilesAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Logger.Log("Initializing Multiplayer Cities...\n");
            await LoadCitiesAsync(cancellationToken);
        }

        /// <summary>
        /// Deletes the multiplayer files and recreates the directory to prepare for downlaod.
        /// </summary>
        private static void ClearMultiplayerData()
        {
            // This should be safe to clear as files are downloaded from the backend each time SEE starts.
            string multiplayerDataPath = MultiplayerDataPath;
            if (Directory.Exists(multiplayerDataPath))
            {
                Directory.Delete(multiplayerDataPath, true);
            }
            Directory.CreateDirectory(multiplayerDataPath);
        }

        /// <summary>
        /// Retrieves all multiplayer files from the backend server and starts monitoring the downloaded files.
        /// </summary>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>A task that completes after the download and watcher registration, if applicable.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask DownloadAllFilesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Logger.Log($"Backend API URL is: {UserSetting.BackendServerAPI}.\n");

            if (!await LogInAsync(cancellationToken))
            {
                Logger.LogError("Unable to download files!\n");
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            List<FileData> files = await GetFilesAsync(Network.ServerId, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (files == null)
            {
                return;
            }
            Logger.Log($"Downloading {files.Count} files to: {MultiplayerDataPath}.\n");
            foreach (FileData file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    Logger.Log($"Downloading file: {file.Name}.\n");
                    string localFileName = Path.Combine(MultiplayerDataPath, file.Name);
                    bool success = await DownloadFileAsync(file.Id, localFileName, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (success && file.ContentType.ToLower() == "application/zip")
                    {
                        Logger.Log($"Extracting ZIP file: {file.Name}.\n");
                        try
                        {
                            Unzip(localFileName, Path.Combine(MultiplayerDataPath, file.ProjectType), true);
                        }
                        catch (Exception e)
                        {
                            Logger.LogError($"Error unzipping file: {file.Name}: {e.Message}.\n");
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Logger.LogError($"Error downloading file: {file.Name}: {e.Message}.\n");
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            Logger.Log("Done downloading!\n");
            FileWatcher.Watch(MultiplayerDataPath,
                (sender, e) => OnMultiplayerFileChange(sender, e, cancellationToken),
                (sender, e) => OnMultiplayerFileRenamed(sender, e, cancellationToken),
                (sender, e) => OnMultiplayerFileDeleted(sender, e, cancellationToken));
        }

        /// <summary>
        /// Determines whether a path identifies a file within a multiplayer project directory.
        /// Rejects paths outside the multiplayer directory, project roots and existing directories.
        /// </summary>
        /// <param name="filePath">The absolute path reported by the file watcher.</param>
        /// <param name="projectType">The name of the containing project directory, if valid.</param>
        /// <param name="relativePath">The file path relative to the project directory, if valid.</param>
        /// <returns>True if the path identifies a potential project file; otherwise, false.</returns>
        private static bool TryGetProjectFilePath(string filePath, out string projectType, out string relativePath)
        {
            projectType = null;
            relativePath = null;
            if (string.IsNullOrWhiteSpace(filePath) || !Path.IsPathRooted(filePath))
            {
                return false;
            }

            string root = Path.GetFullPath(MultiplayerDataPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string fullPath = Path.GetFullPath(filePath);
            StringComparison comparison = Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!fullPath.StartsWith(root, comparison) || Directory.Exists(fullPath))
            {
                return false;
            }

            string path = fullPath.Substring(root.Length);
            int separator = path.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
            if (separator <= 0 || separator == path.Length - 1)
            {
                return false;
            }

            projectType = path.Substring(0, separator);
            relativePath = path.Substring(separator + 1);
            return true;
        }

        /// <summary>
        /// Sends a file delete event to the backend for a path within a multiplayer project directory.
        /// </summary>
        /// <param name="fileName">The absolute path of the file which was deleted.</param>
        /// <param name="cancellationToken">The token of the session that registered the watcher.</param>
        /// <returns>An empty UniTask.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask OnMultiplayerFileDeletedAsync(string fileName, CancellationToken cancellationToken)
        {
            await UniTask.SwitchToMainThread();
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetProjectFilePath(fileName, out string projectType, out string relativePath))
            {
                Logger.Log($"Ignoring deletion outside project files: {fileName}.\n");
                return;
            }

            string url = UserSetting.BackendServerAPI +
                $"server/deleteProjectFile?id={Network.ServerId}&projectType={projectType}&filePath={relativePath}";

            using UnityWebRequest request = new UnityWebRequest(url, "POST");
            await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to upload file update: {request.error}.\n");
            }
            else
            {
                Logger.Log("File updated successfully.\n");
            }
        }

        /// <summary>
        /// Forwards a local file change to the backend unless its network session has been cancelled.
        /// </summary>
        /// <param name="sender">Sender object.</param>
        /// <param name="e">File update event.</param>
        /// <param name="cancellationToken">The token of the session that registered the watcher.</param>
        private static void OnMultiplayerFileChange(
            object sender,
            FileSystemEventArgs e,
            CancellationToken cancellationToken)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                SendFileChangeToServerAsync(e.FullPath, cancellationToken).Forget();
            }
        }

        /// <summary>
        /// Forwards a local file rename to the backend unless its network session has been cancelled.
        /// </summary>
        /// <param name="sender">Sender object.</param>
        /// <param name="e">File rename event.</param>
        /// <param name="cancellationToken">The token of the session that registered the watcher.</param>
        private static void OnMultiplayerFileRenamed(
            object sender,
            RenamedEventArgs e,
            CancellationToken cancellationToken)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                OnMultiplayerFileRenamedAsync(e.OldFullPath, e.FullPath, cancellationToken).Forget();
            }
        }

        /// <summary>
        /// Forwards a local file deletion to the backend unless its network session has been cancelled.
        /// </summary>
        /// <param name="sender">Sender object.</param>
        /// <param name="e">File delete event.</param>
        /// <param name="cancellationToken">The token of the session that registered the watcher.</param>
        private static void OnMultiplayerFileDeleted(
            object sender,
            FileSystemEventArgs e,
            CancellationToken cancellationToken)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                OnMultiplayerFileDeletedAsync(e.FullPath, cancellationToken).Forget();
            }
        }

        /// <summary>
        /// Sends a file rename event to the backend for a rename within the same multiplayer project directory.
        /// </summary>
        /// <param name="oldFilePath">The old path of the file.</param>
        /// <param name="newFilePath">The new path of the file.</param>
        /// <param name="cancellationToken">The token of the session that registered the watcher.</param>
        /// <returns>An empty UniTask.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask OnMultiplayerFileRenamedAsync(
            string oldFilePath,
            string newFilePath,
            CancellationToken cancellationToken)
        {
            await UniTask.SwitchToMainThread();
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryGetProjectFilePath(oldFilePath, out string oldProjectType, out string relativeOldPath)
                || !TryGetProjectFilePath(newFilePath, out string projectType, out string relativeNewPath))
            {
                Logger.Log($"Ignoring rename outside project files: {oldFilePath} -> {newFilePath}.\n");
                return;
            }
            if (oldProjectType != projectType)
            {
                Logger.LogWarning($"Renaming files between projects is not supported: "
                    + $"{oldFilePath} -> {newFilePath}.\n");
                return;
            }

            string url = UserSetting.BackendServerAPI +
                $"server/renameProjectFile?id={Network.ServerId}&projectType={projectType}" +
                $"&oldFilePath={relativeOldPath}&newFilePath={relativeNewPath}";

            using UnityWebRequest request = new UnityWebRequest(url, "POST");
            await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to upload file update: {request.error}.\n");
            }
            else
            {
                Logger.Log("File update successfully.\n");
            }
        }

        /// <summary>
        /// Sends a file update to the server.
        /// Ignores directory events, paths outside project directories and files that no longer exist.
        /// </summary>
        /// <param name="filePath">The absolute path of the file which was updated.</param>
        /// <param name="cancellationToken">An optional token to cancel the file update.</param>
        /// <returns>An empty UniTask.</returns>
        /// <exception cref="OperationCanceledException">Thrown if the file update is cancelled.</exception>
        public static async UniTask SendFileChangeToServerAsync(
            string filePath,
            CancellationToken cancellationToken = default)
        {
            await UniTask.SwitchToMainThread();
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryGetProjectFilePath(filePath, out string projectType, out string relativePath)
                || !File.Exists(filePath))
            {
                Logger.Log($"Ignoring update of a non-project or missing file: {filePath}.\n");
                return;
            }

            string url = UserSetting.BackendServerAPI +
                $"server/updateProjectFile?id={Network.ServerId}&projectType={projectType}&filePath={relativePath}";

            using UnityWebRequest request = CreateFileUploadRequest(url, File.ReadAllBytes(filePath), relativePath);
            await request.SendWebRequest().ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError($"Failed to upload file update: {request.error}.\n");
            }
            else
            {
                Logger.Log("File update successfully.\n");
            }
        }

        /// <summary>
        /// Applies a file update received from the backend and records its resulting local file state.
        /// </summary>
        /// <param name="fileUpdateEvent">The file update event.</param>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">Write access to the file is denied.</exception>
        public static void UpdateFileInProject(FileUpdateEvent fileUpdateEvent)
        {
            string fileUpdatePath = Path.Combine(MultiplayerDataPath, fileUpdateEvent.ProjectType, fileUpdateEvent.FileName);
            FileWatcher.ApplyRemoteFileUpdate(fileUpdatePath, fileUpdateEvent.FileContent);
        }

        /// <summary>
        /// Applies a file rename received from the backend and records its resulting local file state.
        /// </summary>
        /// <param name="fileRenameEvent">The file rename event.</param>
        /// <exception cref="IOException">The file could not be renamed.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the source or destination is denied.</exception>
        public static void RenameFileInProject(FileRenameEvent fileRenameEvent)
        {
            string oldFileUpdatePath = Path.Combine(MultiplayerDataPath, fileRenameEvent.ProjectType, fileRenameEvent.FileName);
            string newFileUpdatePath = Path.Combine(MultiplayerDataPath, fileRenameEvent.ProjectType, fileRenameEvent.NewFileName);
            FileWatcher.ApplyRemoteFileRename(oldFileUpdatePath, newFileUpdatePath);
        }

        /// <summary>
        /// Applies a file deletion received from the backend and records the local removal.
        /// </summary>
        /// <param name="fileEvent">The file delete event.</param>
        /// <exception cref="IOException">The file could not be deleted.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
        public static void DeleteFileInProject(FileEvent fileEvent)
        {
            string filePath = Path.Combine(MultiplayerDataPath, fileEvent.ProjectType, fileEvent.FileName);
            FileWatcher.ApplyRemoteFileDeletion(filePath);
        }

        /// <summary>
        /// Unzips a file if it exists.
        /// Throws an IOException if the file does not exist in local storage.
        /// Additionally, the exceptions raised by ZipFile.ExtractToDirectory() are not caught.
        /// </summary>
        /// <param name="zipPath">The absolute path of the ZIP file to be extracted.</param>
        /// <param name="targetPath">The absolute path of the directory in which the file should be extracted.</param>
        /// <param name="stripSingleRootDir">Determines if a single root directory is stripped during extraction
        /// (if present).</param>
        /// <exception cref="IOException">Thrown if the ZIP file does not exist or extraction fails due to an I/O
        /// error.</exception>
        private static void Unzip(string zipPath, string targetPath, bool stripSingleRootDir = false)
        {
            if (!File.Exists(zipPath))
            {
                throw new IOException($"The file does not exist: '{zipPath}'");
            }

            string now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            string tempTargetPath = Path.Combine(MultiplayerDataPath, "tmp_" + now);
            ZipFile.ExtractToDirectory(zipPath, tempTargetPath);

            string[] dirs = Directory.GetDirectories(tempTargetPath);
            bool doStripSingleRootDir =
                stripSingleRootDir && Directory.GetFiles(tempTargetPath).Length == 0 && dirs.Length == 1;
            if (doStripSingleRootDir)
            {
                Directory.Move(dirs[0], targetPath);
                Directory.Delete(tempTargetPath, true);
            }
            else
            {
                Directory.Move(tempTargetPath, targetPath);
            }
        }

        /// <summary>
        /// Asynchronously retrieves a file from the backend using the specified file ID and path.
        /// Throws an IOException if the file already exists in local storage.
        /// </summary>
        /// <param name="id">The unique identifier of the file to be retrieved.</param>
        /// <param name="path">The absolute path and filename of the file to be saved locally after retrieval.</param>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>
        /// A <see cref="UniTask{Boolean}"/> indicating whether the file retrieval was successful.
        /// Returns true if the file is successfully retrieved and saved; otherwise, false.
        /// </returns>
        /// <remarks>An aborted download removes its incomplete file.</remarks>
        /// <exception cref="IOException">Thrown if the target file already exists.</exception>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask<bool> DownloadFileAsync(
            string id,
            string path,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(path))
            {
                Logger.LogWarning("Parameters must not be empty!\n");
                return false;
            }
            if (File.Exists(path))
            {
                throw new IOException($"The file already exists: '{path}'");
            }

            string url = UserSetting.BackendServerAPI + "file/download?id=" + id;
            using UnityWebRequest getRequest = UnityWebRequest.Get(url);
            getRequest.downloadHandler = new DownloadHandlerFile(path) { removeFileOnAbort = true };
            UnityWebRequestAsyncOperation asyncOp = getRequest.SendWebRequest();
            await asyncOp.ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (getRequest.result != UnityWebRequest.Result.Success)
            {
                Logger.LogError(getRequest.error + "\n");
                return false;
            }
            else
            {
                return true;
            }
        }

        /// <summary>
        /// Asynchronously logs into the backend by sending a POST request to the user/signin endpoint.
        /// If the login is successful, the server responds with a cookie containing a JWT (JSON Web Token)
        /// that is stored in Unity's cookie cache and used for subsequent API calls.
        ///
        /// Precondition: <see cref="Network.ServerId"/> and <see cref="UserSetting.Instance"/> with a room password
        /// must be set.
        /// </summary>
        /// <param name="cancellationToken">An optional token to cancel the login request.</param>
        /// <returns>
        /// A <see cref="UniTask{Boolean}"/> indicating whether the login was successful.
        /// Returns true if the login is successful; otherwise, false.
        /// </returns>
        /// <exception cref="OperationCanceledException">Thrown if the request is cancelled.</exception>
        public static async UniTask<bool> LogInAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            const string title = "No connection to backend";

            if (string.IsNullOrEmpty(Network.ServerId))
            {
                ShowNotification.Error(title, "There is no server id.\n");
                return false;
            }
            if (UserSetting.Instance.Network.RoomPassword == null)
            {
                ShowNotification.Error(title, "Password must not be null.\n");
                return false;
            }
            string url = UserSetting.BackendServerAPI + "user/signin";
            string postBody = new LoginData(Network.ServerId, UserSetting.Instance.Network.RoomPassword);
            UnityWebRequest.ClearCookieCache(new Uri(url));
            using UnityWebRequest signinRequest = UnityWebRequest.Post(url, postBody, "application/json");
            UnityWebRequestAsyncOperation asyncOp = signinRequest.SendWebRequest();
            await asyncOp.ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (signinRequest.result != UnityWebRequest.Result.Success)
            {
                ShowNotification.Error(title, $"Login to the backend failed.\n{signinRequest.error}\n");
                return false;
            }
            else
            {
                return true;
            }
        }

        /// <summary>
        /// Fetches the metadata for all files associated to the server ID.
        /// </summary>
        /// <param name="serverId">The server ID.</param>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>A list of file metadata objects if the request was successful, or null if not.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask<List<FileData>> GetFilesAsync(string serverId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string url = UserSetting.BackendServerAPI + "server/files?id=" + serverId;
            using UnityWebRequest fetchRequest = UnityWebRequest.Get(url);
            UnityWebRequestAsyncOperation operation = fetchRequest.SendWebRequest();
            await operation.ToUniTask(cancellationToken: cancellationToken, cancelImmediately: true);
            cancellationToken.ThrowIfCancellationRequested();

            if (fetchRequest.result != UnityWebRequest.Result.Success)
            {
                Logger.LogWarning("Fetching files for server failed!\n");
                Logger.Log(fetchRequest.error + "\n");
                return null;
            }
            else
            {
                return JsonConvert.DeserializeObject<List<FileData>>(fetchRequest.downloadHandler.text);
            }
        }

        /// <summary>
        /// Loads all available Code Cities in the scene.
        /// </summary>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>A task that completes after loading the available cities.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask LoadCitiesAsync(CancellationToken cancellationToken)
        {
            foreach (string city in cities.Keys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string path = Path.Combine(MultiplayerDataPath, city);
                if (Directory.Exists(path))
                {
                    Logger.Log($"Found {city}...\n");
                    await LoadCityAsync(path, cities[city], cancellationToken);
                }
            }
        }

        /// <summary>
        /// Loads a Code City in the scene.
        /// Does not draw the city if the network session ends during data loading.
        /// </summary>
        /// <param name="dirPath">The directory containing the city files.</param>
        /// <param name="gameObjectPath">The scene path of the city game object.</param>
        /// <param name="cancellationToken">The token of the current network session.</param>
        /// <returns>A task that completes after loading and drawing the city, if applicable.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the network session is cancelled.</exception>
        private static async UniTask LoadCityAsync(
            string dirPath,
            string gameObjectPath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GameObject codeCity = GameObject.Find(gameObjectPath);
            SEECity seeCity = codeCity.GetComponent<SEECity>() as SEECity;
            seeCity.Reset();

            string configPath = GetCfg(dirPath);
            if (string.IsNullOrWhiteSpace(configPath))
            {
                Logger.Log($"No {nameof(SEECity)} configuration found in: {dirPath}.\n");
                return;
            }

            Logger.Log($"Loading {nameof(SEECity)} configuration from: {configPath}.\n");
            seeCity.ConfigurationPath = new DataPath(configPath);
            seeCity.LoadConfiguration();
            await seeCity.LoadDataAsync();
            cancellationToken.ThrowIfCancellationRequested();
            if (seeCity != null)
            {
                seeCity.DrawGraph();
            }
        }

        /// <summary>
        /// Scans the directory with the given path in the streaming assets for a .cfg file.
        /// </summary>
        /// <returns>
        /// The path of the first .cfg file that is found, or null if none was found.
        /// </returns>
        private static string GetCfg(string dir)
        {
            string dirPath = Path.Combine(Application.streamingAssetsPath, dir);
            foreach (string filePath in Directory.EnumerateFiles(dirPath, "*.cfg", SearchOption.TopDirectoryOnly))
            {
                return filePath;
            }
            return null;
        }
    }
}
