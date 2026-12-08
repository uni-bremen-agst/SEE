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
        /// A list of files with their last update date.
        /// </summary>
        private static Dictionary<string, DateTime> lastWriteDate = new();

        /// <summary>
        /// A list of files which should be ignored the next time a change is registered.
        /// This is necessary, because a file update from another participant would trigger an update event loop.
        /// </summary>
        private static HashSet<string> ignoreSyncedFiles = new();

        /// <summary>
        /// The currently active file system watcher, or null if no directory is being watched.
        /// </summary>
        private static FileSystemWatcher activeWatcher;

        /// <summary>
        /// Protects the watcher and the file event state against concurrent access from watcher callbacks.
        /// </summary>
        private static readonly object watcherLock = new();

        /// <summary>
        /// Will ignore the file at <paramref name="filePath"/> for one time at the next change event.
        ///
        /// This is used to not create an infinite loop when syncing the files.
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

                    if (!IsFileIgnored(e.FullPath))
                    {
                        OnChanged.Invoke(sender, e);
                    }
                }
            }

            void OnRenamedHandler(object sender, RenamedEventArgs e)
            {
                lock (watcherLock)
                {
                    if (ReferenceEquals(activeWatcher, sender) && !IsFileIgnored(e.OldFullPath))
                    {
                        OnRenamed.Invoke(sender, e);
                    }
                }
            }

            void OnDeleteHandler(object sender, FileSystemEventArgs e)
            {
                lock (watcherLock)
                {
                    if (ReferenceEquals(activeWatcher, sender) && !IsFileIgnored(e.FullPath))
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
            }

            // Dispose outside the lock so a pending callback can finish without waiting for disposal.
            watcher?.Dispose();
        }

        /// <summary>
        /// Checks if the file at <paramref name="filePath"/> should be ignored for the next change event.
        ///
        /// If the file should be ignored it will be removed from <see cref="ignoreSyncedFiles"/> and the method will return false the next time it is called.
        /// </summary>
        /// <param name="filePath">The File path.</param>
        /// <returns>True if the file should be ignored, false otherwise.</returns>
        private static bool IsFileIgnored(string filePath)
        {
            return ignoreSyncedFiles.Remove(filePath);
        }
    }
}
