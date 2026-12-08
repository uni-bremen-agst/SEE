using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using SEE.Game.City;
using SEE.UserSettings;
using SEE.Net.Util.FileSync;
using SEE.UI.Notification;
using SEE.Utils;
using SEE.Utils.Paths;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;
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
        /// Path to the local "Multiplayer" directory.
        /// In this directory, files from the backend server will be stored.
        /// Those files will also be synced when modified by the current user or a different remote user.
        /// </summary>
        /// <remarks><see cref="Path.Combine"/> may silently drop its earlier arguments if
        /// its second argument is a rooted path. Yet, this cannot happen according to our
        /// initialization of <see cref="serverContentDirectory"/>.</remarks>
        static public string MultiplayerDataPath => Path.Combine(Application.streamingAssetsPath, serverContentDirectory);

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
        /// <returns>A task that completes after city initialization and the synchronization request, if applicable.
        /// </returns>
        internal static async UniTask InitializeClientAsync()
        {
            ActionNetwork actionNetwork = Network.ActionNetworkInst;
            await InitializeCitiesAsync();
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
        /// </summary>
        internal static async UniTask InitializeCitiesAsync()
        {
            if (!string.IsNullOrWhiteSpace(Network.ServerId) && !string.IsNullOrWhiteSpace(UserSetting.BackendDomain))
            {
                ClearMultiplayerData();
                await DownloadAllFilesAsync();
            }
            Logger.Log("Initializing Multiplayer Cities...\n");
            await LoadCitiesAsync();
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
        /// Retrieves all multiplayer files from the backend server.
        /// </summary>
        private static async UniTask DownloadAllFilesAsync()
        {
            Logger.Log($"Backend API URL is: {UserSetting.BackendServerAPI}.\n");

            if (!await LogInAsync())
            {
                Logger.LogError("Unable to download files!\n");
                return;
            }

            List<FileData> files = await GetFilesAsync(Network.ServerId);
            Logger.Log($"Downloading {files.Count} files to: {MultiplayerDataPath}.\n");
            foreach (FileData file in files)
            {
                try
                {
                    Logger.Log($"Downloading file: {file.Name}.\n");
                    string localFileName = Path.Combine(serverContentDirectory, file.Name);
                    bool success = await DownloadFileAsync(file.Id, localFileName);
                    if (success && file.ContentType.ToLower() == "application/zip")
                    {
                        Logger.Log($"Extracting ZIP file: {file.Name}.\n");
                        try
                        {
                            Unzip(localFileName, Path.Combine(serverContentDirectory, file.ProjectType), true);
                        }
                        catch (Exception e)
                        {
                            Logger.LogError($"Error unzipping file: {file.Name}: {e.Message}.\n");
                        }
                    }
                }
                catch (Exception e)
                {
                    Logger.LogError($"Error downloading file: {file.Name}: {e.Message}.\n");
                }
            }
            Logger.Log("Done downloading!\n");
            FileWatcher.Watch(MultiplayerDataPath, OnMultiplayerFileChange, OnMultiplayerFileRenamed, OnMultiplayerFileDeleted);
        }

        /// <summary>
        /// Sends a file delete event to the backend.
        /// </summary>
        /// <param name="fileName">The absolute path of the file which was deleted.</param>
        /// <returns>An empty UniTask</returns>
        private static async UniTask OnMultiplayerFileDeletedAsync(string fileName)
        {
            await UniTask.SwitchToMainThread();
            string projectType = Filenames.GetRootFolder(fileName.Substring(MultiplayerDataPath.Length));
            string relativePath = fileName.Substring(MultiplayerDataPath.Length + projectType.Length + 1);

            string url = UserSetting.BackendServerAPI + $"server/deleteProjectFile?id={Network.ServerId}&projectType={projectType}&filePath={relativePath}";

            UnityWebRequest request = new UnityWebRequest(url, "POST");

            await request.SendWebRequest();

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
        /// This method will be called, when a file in the multiplayer directory was changed.
        ///
        /// It sends the file change to the server and ensures no duplicated file events will be fired.
        /// </summary>
        /// <param name="sender">Sender object</param>
        /// <param name="e">File update event.</param>
        private static void OnMultiplayerFileChange(object sender, FileSystemEventArgs e)
        {
            FileWatcher.IgnoreFileOneTime(e.FullPath);
            SendFileChangeToServerAsync(e.FullPath).Forget();
        }

        /// <summary>
        /// This method will be called, when a file in the multiplayer directory was renamed.
        ///
        /// It sends the file change to the server and ensures no duplicated file events will be fired.
        /// </summary>
        /// <param name="sender">Sender object</param>
        /// <param name="e">File rename event.</param>
        private static void OnMultiplayerFileRenamed(object sender, RenamedEventArgs e)
        {
            FileWatcher.IgnoreFileOneTime(e.FullPath);
            OnMultiplayerFileRenamedAsync(e.OldFullPath, e.FullPath).Forget();
        }

        /// <summary>
        /// This method will be called, when a file in the multiplayer directory was deleted.
        ///
        /// It sends the file change to the server and ensures no duplicated file events will be fired.
        /// </summary>
        /// <param name="sender">Sender object</param>
        /// <param name="e">File rename event.</param>
        private static void OnMultiplayerFileDeleted(object sender, FileSystemEventArgs e)
        {
            FileWatcher.IgnoreFileOneTime(e.FullPath);
            OnMultiplayerFileDeletedAsync(e.FullPath).Forget();
        }

        /// <summary>
        /// Sends a file rename update to the backend.
        /// </summary>
        /// <param name="oldFilePath">The old path of the file.</param>
        /// <param name="newFilePath">The new path of the file.</param>
        /// <returns>An empty UniTask.</returns>
        private static async UniTask OnMultiplayerFileRenamedAsync(string oldFilePath, string newFilePath)
        {
            await UniTask.SwitchToMainThread();

            string projectType = Filenames.GetRootFolder(newFilePath.Substring(MultiplayerDataPath.Length));

            string relativeOldPath = oldFilePath.Substring(MultiplayerDataPath.Length + projectType.Length + 1);
            string relativeNewPath = newFilePath.Substring(MultiplayerDataPath.Length + projectType.Length + 1);

            string url = UserSetting.BackendServerAPI + $"server/renameProjectFile?id={Network.ServerId}&projectType={projectType}&oldFilePath={relativeOldPath}&newFilePath={relativeNewPath}";

            UnityWebRequest request = new UnityWebRequest(url, "POST");

            await request.SendWebRequest();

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
        /// </summary>
        /// <param name="filePath">The absolute path of the file which was updated.</param>
        /// <returns>An empty UniTask</returns>
        public static async UniTask SendFileChangeToServerAsync(string filePath)
        {
            await UniTask.SwitchToMainThread();

            string projectType = Filenames.GetRootFolder(filePath.Substring(MultiplayerDataPath.Length));
            string relativePath = filePath.Substring(MultiplayerDataPath.Length + projectType.Length + 1);
            string url = UserSetting.BackendServerAPI + $"server/updateProjectFile?id={Network.ServerId}&projectType={projectType}&filePath={relativePath}";

            using UnityWebRequest request = CreateFileUploadRequest(url, File.ReadAllBytes(filePath), relativePath);
            await request.SendWebRequest().ToUniTask();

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
        /// Updates a file in the local filesystem.
        /// </summary>
        /// <param name="fileUpdateEvent">The file update event.</param>
        public static void UpdateFileInProject(FileUpdateEvent fileUpdateEvent)
        {
            string fileUpdatePath = Path.Combine(MultiplayerDataPath, fileUpdateEvent.ProjectType, fileUpdateEvent.FileName);
            File.WriteAllText(fileUpdatePath, fileUpdateEvent.FileContent);
        }

        /// <summary>
        /// Renames a file in the local filesystem.
        /// </summary>
        /// <param name="fileRenameEvent">The file rename event.</param>
        public static void RenameFileInProject(FileRenameEvent fileRenameEvent)
        {
            string oldFileUpdatePath = Path.Combine(MultiplayerDataPath, fileRenameEvent.ProjectType, fileRenameEvent.FileName);
            string newFileUpdatePath = Path.Combine(MultiplayerDataPath, fileRenameEvent.ProjectType, fileRenameEvent.NewFileName);
            File.Move(oldFileUpdatePath, newFileUpdatePath);
        }

        /// <summary>
        /// Deletes a file in the local filesystem.
        /// </summary>
        /// <param name="fileEvent">The file delete event.</param>
        public static void DeleteFileInProject(FileEvent fileEvent)
        {
            File.Delete(Path.Combine(MultiplayerDataPath, fileEvent.ProjectType, fileEvent.FileName));
        }

        /// <summary>
        /// Unzips a file if it exists.
        /// Throws an IOException if the file does not exist in local storage.
        /// Additionally, the exceptions raised by ZipFile.ExtractToDirectory() are not caught.
        /// </summary>
        /// <param name="relativeZipPath">The path of the ZIP file to be extracted relative to the streaming assets.</param>
        /// <param name="relativeTtargetPath">The path of the target directory in which the file should be extracted relative to the streaming assets.</param>
        /// <param name="stripSingleRootDir">Determines if a single root directory is stripped during extraction (if present).</param>
        private static void Unzip(string relativeZipPath, string relativeTtargetPath, bool stripSingleRootDir = false)
        {
            string zipPath = Path.Combine(Application.streamingAssetsPath, relativeZipPath);
            string targetPath = Path.Combine(Application.streamingAssetsPath, relativeTtargetPath);
            if (!File.Exists(zipPath))
            {
                throw new IOException($"The file does not exist: '{zipPath}'");
            }

            string now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
            string tempTargetPath = Path.Combine(MultiplayerDataPath, "tmp_" + now);
            ZipFile.ExtractToDirectory(zipPath, tempTargetPath);

            string[] dirs = Directory.GetDirectories(tempTargetPath);
            bool doStripSingleRootDir = stripSingleRootDir && Directory.GetFiles(tempTargetPath).Length == 0 && dirs.Length == 1;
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
        /// <param name="path">The path and filename of the file to be saved locally after retrieval.</param>
        /// <returns>
        /// A <see cref="UniTask{Boolean}"/> indicating whether the file retrieval was successful.
        /// Returns true if the file is successfully retrieved and saved; otherwise, false.
        /// </returns>
        /// <remarks>
        /// On successful retrieval, the file is stored with the specified path relative to the
        /// Application.streamingAssetsPath.
        /// </remarks>
        private static async UniTask<bool> DownloadFileAsync(string id, string path)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(path))
            {
                Logger.LogWarning("Parameters must not be empty!\n");
                return false;
            }
            string targetPath = Path.Combine(Application.streamingAssetsPath, path);
            if (File.Exists(targetPath))
            {
                throw new IOException($"The file already exists: '{targetPath}'");
            }

            string url = UserSetting.BackendServerAPI + "file/download?id=" + id;
            using UnityWebRequest getRequest = UnityWebRequest.Get(url);
            getRequest.downloadHandler = new DownloadHandlerFile(targetPath);
            UnityWebRequestAsyncOperation asyncOp = getRequest.SendWebRequest();
            await asyncOp.ToUniTask();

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
        /// Precondition: <see cref="Network.ServerId"/> and <see cref="UserSettings.Instance.Network.RoomPassword"/>
        /// must be set.
        /// </summary>
        /// <returns>
        /// A <see cref="UniTask{Boolean}"/> indicating whether the login was successful.
        /// Returns true if the login is successful; otherwise, false.
        /// </returns>
        public static async UniTask<bool> LogInAsync()
        {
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
            await asyncOp.ToUniTask();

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
        /// <returns>A list of file metadata objects if the request was successful, or null if not.</returns>
        private static async UniTask<List<FileData>> GetFilesAsync(string serverId)
        {
            string url = UserSetting.BackendServerAPI + "server/files?id=" + serverId;
            using UnityWebRequest fetchRequest = UnityWebRequest.Get(url);
            UnityWebRequestAsyncOperation operation = fetchRequest.SendWebRequest();
            await operation.ToUniTask();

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
        private static async UniTask LoadCitiesAsync()
        {
            foreach (string city in cities.Keys)
            {
                string path = Path.Combine(MultiplayerDataPath, city);
                if (Directory.Exists(path))
                {
                    Logger.Log($"Found {city}...\n");
                    await LoadCityAsync(path, cities[city]);
                }
            }
        }

        /// <summary>
        /// Loads a Code City in the scene.
        /// </summary>
        private static async UniTask LoadCityAsync(string dirPath, string gameObjectPath)
        {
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
            seeCity.DrawGraph();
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
