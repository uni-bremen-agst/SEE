using System;
using System.Collections.Generic;
using System.IO;
using SEE.Net.Util;

namespace SEE.Utils
{
    /// <summary>
    /// Utility class to watch for file changes.
    /// </summary>
    public static class FileWatcher
    {
        /// <summary>
        /// Compares absolute file paths using the platform's path case conventions.
        /// </summary>
        private static readonly StringComparer pathComparer =
            Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        /// <summary>
        /// A list of files with their last update date.
        /// </summary>
        private static Dictionary<string, DateTime> lastWriteDate = new(pathComparer);

        /// <summary>
        /// Paths whose next forwarded file event is explicitly ignored.
        /// </summary>
        private static HashSet<string> ignoreSyncedFiles = new();

        /// <summary>
        /// Paths removed by incoming backend operations whose watcher notifications must not be sent back.
        /// The value is null for a deletion, or the new absolute path for a rename.
        /// </summary>
        private static readonly Dictionary<string, string> remoteRemovals = new(pathComparer);

        /// <summary>
        /// The currently active file system watcher, or null if no directory is being watched.
        /// </summary>
        private static FileSystemWatcher activeWatcher;

        /// <summary>
        /// Protects the watcher and the file event state against concurrent access from watcher callbacks.
        /// </summary>
        private static readonly object watcherLock = new();

        /// <summary>
        /// Ignores the next otherwise forwarded notification for the specified file path.
        /// Incoming backend operations use the recorded file state instead of this one-time filter.
        /// </summary>
        /// <param name="filePath">The absolute path of the file.</param>
        public static void IgnoreFileOneTime(string filePath)
        {
            lock (watcherLock)
            {
                ignoreSyncedFiles.Add(filePath);
            }
        }

        /// <summary>
        /// Writes content received from the backend and records the resulting modification time.
        /// Holds the watcher lock so the callbacks cannot observe an incompletely recorded remote write.
        /// </summary>
        /// <param name="filePath">The absolute path of the file to write.</param>
        /// <param name="content">The text received from the backend.</param>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">Write access to the file is denied.</exception>
        internal static void ApplyRemoteFileUpdate(string filePath, string content)
        {
            string path = Path.GetFullPath(filePath);
            lock (watcherLock)
            {
                File.WriteAllText(path, content);
                if (activeWatcher != null)
                {
                    remoteRemovals.Remove(path);
                    lastWriteDate[path] = File.GetLastWriteTime(path);
                }
            }
        }

        /// <summary>
        /// Applies a rename received from the backend and records the old path and the new file state.
        /// Suppresses both native rename notifications and deletion/creation notifications for the same rename.
        /// </summary>
        /// <param name="oldFilePath">The absolute path before renaming.</param>
        /// <param name="newFilePath">The absolute path after renaming.</param>
        /// <exception cref="IOException">The file could not be renamed.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the source or destination is denied.</exception>
        internal static void ApplyRemoteFileRename(string oldFilePath, string newFilePath)
        {
            string oldPath = Path.GetFullPath(oldFilePath);
            string newPath = Path.GetFullPath(newFilePath);
            lock (watcherLock)
            {
                File.Move(oldPath, newPath);
                if (activeWatcher != null)
                {
                    remoteRemovals.Remove(newPath);
                    remoteRemovals[oldPath] = newPath;
                    lastWriteDate.Remove(oldPath);
                    lastWriteDate[newPath] = File.GetLastWriteTime(newPath);
                }
            }
        }

        /// <summary>
        /// Deletes a file as requested by the backend and records its removal after successful deletion.
        /// Does not register a removal for a file that was already absent.
        /// </summary>
        /// <param name="filePath">The absolute path of the file to delete.</param>
        /// <exception cref="IOException">The file could not be deleted.</exception>
        /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
        internal static void ApplyRemoteFileDeletion(string filePath)
        {
            string path = Path.GetFullPath(filePath);
            lock (watcherLock)
            {
                bool existed = File.Exists(path);
                File.Delete(path);
                if (activeWatcher != null && existed)
                {
                    lastWriteDate.Remove(path);
                    remoteRemovals[path] = null;
                }
            }
        }

        /// <summary>
        /// Starts watching for file changes at the passed path and replaces any previous watcher.
        /// Must be called on the Unity main thread, like <see cref="StopWatching"/>.
        /// </summary>
        /// <param name="path">The path to watch for changes.</param>
        /// <param name="OnChanged">Will be fired when a file has been changed.</param>
        /// <param name="OnRenamed">Will be fired when a file has been renamed.</param>
        /// <param name="OnDelete">Will be fired when a file has been deleted.</param>
        public static void Watch(
            string path,
            FileSystemEventHandler OnChanged,
            RenamedEventHandler OnRenamed,
            FileSystemEventHandler OnDelete)
        {
            StopWatching();
            Logger.Log($"Start watching {path} for changes\n");
            FileSystemWatcher watcher = new(path);
            try
            {
                watcher.Filter = "*.*";
                watcher.Changed += OnDirectoryChanged;
                watcher.Created += OnDirectoryChanged;
                watcher.Renamed += OnRenamedHandler;
                watcher.Deleted += OnDeleteHandler;
                watcher.IncludeSubdirectories = true;
                lock (watcherLock)
                {
                    activeWatcher = watcher;
                    watcher.EnableRaisingEvents = true;
                }
            }
            catch
            {
                lock (watcherLock)
                {
                    activeWatcher = null;
                }
                watcher.Dispose();
                throw;
            }

            void OnDirectoryChanged(object sender, FileSystemEventArgs e)
            {
                lock (watcherLock)
                {
                    if (!ReferenceEquals(activeWatcher, sender))
                    {
                        return;
                    }

                    string filePath = e.FullPath;
                    DateTime writeDate = File.GetLastWriteTime(filePath);
                    if (lastWriteDate.TryGetValue(filePath, out DateTime previousWriteDate)
                        && previousWriteDate == writeDate)
                    {
                        // Check if the file was actually written.
                        // This will prevent multiple invocations of the event.
                        return;
                    }
                    lastWriteDate[filePath] = writeDate;
                    if (File.Exists(filePath) || Directory.Exists(filePath))
                    {
                        // A recreated path no longer belongs to the previous remote removal.
                        remoteRemovals.Remove(filePath);
                    }

                    if (!IsFileIgnored(filePath))
                    {
                        OnChanged.Invoke(sender, e);
                    }
                }
            }

            void OnRenamedHandler(object sender, RenamedEventArgs e)
            {
                lock (watcherLock)
                {
                    if (!ReferenceEquals(activeWatcher, sender))
                    {
                        return;
                    }

                    string oldPath = e.OldFullPath;
                    string newPath = e.FullPath;
                    if (remoteRemovals.TryGetValue(oldPath, out string remoteTarget)
                        && remoteTarget != null && pathComparer.Equals(remoteTarget, newPath))
                    {
                        // The new path's timestamp was recorded when the remote rename was applied.
                        remoteRemovals.Remove(oldPath);
                        return;
                    }

                    lastWriteDate.Remove(oldPath);
                    lastWriteDate.Remove(newPath);
                    remoteRemovals.Remove(oldPath);
                    remoteRemovals.Remove(newPath);
                    if (!IsFileIgnored(oldPath))
                    {
                        OnRenamed.Invoke(sender, e);
                    }
                }
            }

            void OnDeleteHandler(object sender, FileSystemEventArgs e)
            {
                lock (watcherLock)
                {
                    if (!ReferenceEquals(activeWatcher, sender))
                    {
                        return;
                    }

                    string filePath = e.FullPath;
                    lastWriteDate.Remove(filePath);
                    // Some watcher implementations report a remote rename as deletion and creation.
                    if (!remoteRemovals.Remove(filePath) && !IsFileIgnored(filePath))
                    {
                        OnDelete.Invoke(sender, e);
                    }
                }
            }
        }

        /// <summary>
        /// Stops and disposes the active watcher and clears the state used to filter file events.
        /// Must be called on the Unity main thread. Does not cancel asynchronous work already started by callbacks.
        /// </summary>
        public static void StopWatching()
        {
            FileSystemWatcher watcher;
            lock (watcherLock)
            {
                watcher = activeWatcher;
                activeWatcher = null;
                lastWriteDate.Clear();
                ignoreSyncedFiles.Clear();
                remoteRemovals.Clear();
            }

            // Dispose outside the lock so a pending callback can finish without waiting for disposal.
            watcher?.Dispose();
        }

        /// <summary>
        /// Consumes an explicit one-time ignore entry for the specified file path.
        /// </summary>
        /// <param name="filePath">The absolute path of the file.</param>
        /// <returns>True if the file should be ignored, false otherwise.</returns>
        private static bool IsFileIgnored(string filePath)
        {
            return ignoreSyncedFiles.Remove(filePath);
        }
    }
}
