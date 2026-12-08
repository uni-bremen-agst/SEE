using NUnit.Framework;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SEE.Utils
{
    /// <summary>
    /// Tests file monitoring and its lifecycle using isolated temporary directories.
    /// </summary>
    public class TestFileWatcher
    {
        /// <summary>
        /// The maximum time to wait for an expected file system event, in milliseconds.
        /// </summary>
        private const int eventTimeout = 5000;

        /// <summary>
        /// The observation period for unexpected events, in milliseconds.
        /// Allows multiple polling cycles of the Mono default file watcher.
        /// </summary>
        private const int quietPeriod = 2000;

        /// <summary>
        /// The temporary directory owned by the current test.
        /// </summary>
        private string directory;

        /// <summary>
        /// File system events received from the background watcher callbacks.
        /// </summary>
        private readonly ConcurrentQueue<FileSystemEventArgs> events = new();

        /// <summary>
        /// Creates an isolated directory and resets the static file watcher before each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            FileWatcher.StopWatching();
            events.Clear();
            directory = Path.Combine(Path.GetTempPath(), "SEE-FileWatcher-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        /// <summary>
        /// Stops monitoring before removing the temporary directory and recorded events.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            FileWatcher.StopWatching();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
            events.Clear();
        }

        /// <summary>
        /// Verifies that new files are reported, including files in nested directories.
        /// </summary>
        /// <param name="nested">Whether to create the file in a subdirectory.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void TestFileCreation(bool nested)
        {
            string targetDirectory = nested ? Path.Combine(directory, "Nested") : directory;
            Directory.CreateDirectory(targetDirectory);
            string path = Path.Combine(targetDirectory, "created.txt");
            Watch(directory);
            File.WriteAllText(path, "Created");
            AssertEvent(e => IsFileChange(e, path), "The new file was not reported.");
        }

        /// <summary>
        /// Verifies that changes to an existing file are reported.
        /// </summary>
        [Test]
        public void TestFileChange()
        {
            string path = Path.Combine(directory, "changed.txt");
            File.WriteAllText(path, "Original");
            Watch(directory);
            File.AppendAllText(path, "Updated");
            AssertEvent(e => e.FullPath == path && e.ChangeType == WatcherChangeTypes.Changed,
                        "The file modification was not reported.");
        }

        /// <summary>
        /// Verifies that a rename is forwarded in the form reported by the underlying file system watcher.
        /// Polling implementations may report a deletion and creation instead of a rename event.
        /// </summary>
        [Test]
        public void TestFileRename()
        {
            string oldPath = Path.Combine(directory, "original.txt");
            string newPath = Path.Combine(directory, "renamed.txt");
            File.WriteAllText(oldPath, "Original");
            ConcurrentQueue<FileSystemEventArgs> rawEvents = new();
            using FileSystemWatcher rawWatcher = new(directory)
            {
                Filter = "*.*",
                IncludeSubdirectories = true
            };
            rawWatcher.Created += (_, e) => rawEvents.Enqueue(e);
            rawWatcher.Deleted += (_, e) => rawEvents.Enqueue(e);
            rawWatcher.Renamed += (_, e) => rawEvents.Enqueue(e);
            rawWatcher.EnableRaisingEvents = true;
            Watch(directory);
            File.Move(oldPath, newPath);

            Func<FileSystemEventArgs, bool> isRename = e => e is RenamedEventArgs renamed
                && renamed.OldFullPath == oldPath && renamed.FullPath == newPath;
            Func<FileSystemEventArgs, bool> isDeletion = e => e.ChangeType == WatcherChangeTypes.Deleted
                && e.FullPath == oldPath;
            Func<FileSystemEventArgs, bool> isCreation = e => e.ChangeType == WatcherChangeTypes.Created
                && e.FullPath == newPath;

            Assert.That(SpinWait.SpinUntil(() => rawEvents.Any(isRename)
                || (rawEvents.Any(isDeletion) && rawEvents.Any(isCreation)), eventTimeout), Is.True,
                "The underlying watcher did not report the rename or the corresponding deletion and creation.");

            if (rawEvents.Any(isRename))
            {
                AssertEvent(isRename, "The rename event was not forwarded correctly.");
                UnityEngine.Debug.Log("The underlying watcher reported a rename event.");
            }
            else
            {
                AssertEvent(isDeletion, "The deletion of the original file was not forwarded.");
                AssertEvent(isCreation, "The creation of the renamed file was not forwarded.");
                UnityEngine.Debug.Log("The underlying watcher reported deletion and creation instead of a rename.");
            }
        }

        /// <summary>
        /// Verifies that deleting a monitored file reports its path.
        /// </summary>
        [Test]
        public void TestFileDeletion()
        {
            string path = Path.Combine(directory, "deleted.txt");
            File.WriteAllText(path, "Original");
            Watch(directory);
            File.Delete(path);
            AssertEvent(e => e.FullPath == path && e.ChangeType == WatcherChangeTypes.Deleted,
                        "The file deletion was not reported.");
        }

        /// <summary>
        /// Verifies that stopping an active watcher prevents further events and can be repeated safely.
        /// </summary>
        [Test]
        public void TestStopWatching()
        {
            Watch(directory);
            string firstPath = Path.Combine(directory, "before.txt");
            File.WriteAllText(firstPath, "Before stop");
            AssertEvent(e => IsFileChange(e, firstPath), "The watcher was not active before stopping.");
            FileWatcher.StopWatching();
            FileWatcher.StopWatching();
            int eventCount = events.Count;
            File.WriteAllText(Path.Combine(directory, "after.txt"), "After stop");
            Assert.That(SpinWait.SpinUntil(() => events.Count != eventCount, quietPeriod), Is.False,
                        "A callback was invoked after stopping the watcher.");
        }

        /// <summary>
        /// Verifies that replacing a watcher stops monitoring the previous directory.
        /// </summary>
        [Test]
        public void TestReplaceWatcher()
        {
            string oldDirectory = Path.Combine(directory, "Old");
            string newDirectory = Path.Combine(directory, "New");
            Directory.CreateDirectory(oldDirectory);
            Directory.CreateDirectory(newDirectory);
            Watch(oldDirectory);
            string firstPath = Path.Combine(oldDirectory, "before.txt");
            File.WriteAllText(firstPath, "Before replacement");
            AssertEvent(e => IsFileChange(e, firstPath), "The original watcher was not active.");

            Watch(newDirectory);
            string oldPath = Path.Combine(oldDirectory, "after.txt");
            string newPath = Path.Combine(newDirectory, "after.txt");
            File.WriteAllText(oldPath, "Old directory");
            File.WriteAllText(newPath, "New directory");
            AssertEvent(e => IsFileChange(e, newPath), "The replacement watcher was not active.");
            AssertNoEvent(e => e.FullPath == oldPath, "The previous directory is still being monitored.");
        }

        /// <summary>
        /// Verifies that ignoring a path suppresses one deletion but not a subsequent deletion of that path.
        /// </summary>
        [Test]
        public void TestIgnoreFileOneTime()
        {
            string path = Path.Combine(directory, "ignored.txt");
            File.WriteAllText(path, "Original");
            ConcurrentQueue<FileSystemEventArgs> rawEvents = new();
            using FileSystemWatcher rawWatcher = new(directory) { Filter = "*.*", IncludeSubdirectories = true };
            rawWatcher.Deleted += (_, e) => rawEvents.Enqueue(e);
            rawWatcher.EnableRaisingEvents = true;
            Watch(directory);
            FileWatcher.IgnoreFileOneTime(path);
            File.Delete(path);

            Assert.That(SpinWait.SpinUntil(() => rawEvents.Any(e => e.FullPath == path), eventTimeout), Is.True,
                        "The underlying watcher did not report the first deletion.");
            AssertNoEvent(e => e.FullPath == path && e.ChangeType == WatcherChangeTypes.Deleted,
                          "The ignored deletion was reported.");

            File.WriteAllText(path, "Recreated");
            AssertEvent(e => IsFileChange(e, path), "Recreating the file was not reported.");
            File.Delete(path);
            AssertEvent(e => e.FullPath == path && e.ChangeType == WatcherChangeTypes.Deleted,
                        "The second deletion was incorrectly ignored.");
        }

        /// <summary>
        /// Verifies that ignore entries do not survive a watcher restart on the same directory.
        /// </summary>
        [Test]
        public void TestRestartClearsIgnoredFiles()
        {
            string path = Path.Combine(directory, "ignored.txt");
            File.WriteAllText(path, "Original");
            Watch(directory);
            FileWatcher.IgnoreFileOneTime(path);
            FileWatcher.StopWatching();
            Watch(directory);
            File.Delete(path);
            AssertEvent(e => e.FullPath == path && e.ChangeType == WatcherChangeTypes.Deleted,
                        "An ignore entry survived the watcher restart.");
        }

        /// <summary>
        /// Verifies that concurrent file creation does not lose notifications for distinct files.
        /// </summary>
        [Test]
        public void TestConcurrentFileCreation()
        {
            string[] paths = Enumerable.Range(0, 10).Select(index => Path.Combine(directory, $"{index}.txt")).ToArray();
            Watch(directory);
            Parallel.ForEach(paths, path => File.WriteAllText(path, "Created"));
            Assert.That(SpinWait.SpinUntil(() => paths.All(path => events.Any(e => IsFileChange(e, path))),
                                          eventTimeout), Is.True, "Not all concurrent file creations were reported.");
        }

        /// <summary>
        /// Starts monitoring the specified directory and records all forwarded events in a thread-safe queue.
        /// </summary>
        /// <param name="path">The directory to monitor.</param>
        private void Watch(string path)
        {
            FileWatcher.Watch(path, (_, e) => events.Enqueue(e), (_, e) => events.Enqueue(e),
                              (_, e) => events.Enqueue(e));
        }

        /// <summary>
        /// Checks whether an event reports creation or modification of a particular file.
        /// </summary>
        /// <param name="fileEvent">The received file system event.</param>
        /// <param name="path">The expected file path.</param>
        /// <returns>True if the event reports creation or modification of the file; otherwise, false.</returns>
        private static bool IsFileChange(FileSystemEventArgs fileEvent, string path)
        {
            return fileEvent.FullPath == path && (fileEvent.ChangeType == WatcherChangeTypes.Created
                || fileEvent.ChangeType == WatcherChangeTypes.Changed);
        }

        /// <summary>
        /// Waits for an event matching the given predicate and fails if the timeout is reached.
        /// </summary>
        /// <param name="predicate">The condition identifying the expected event.</param>
        /// <param name="message">The assertion message if the event is not received.</param>
        private void AssertEvent(Func<FileSystemEventArgs, bool> predicate, string message)
        {
            Assert.That(SpinWait.SpinUntil(() => events.Any(predicate), eventTimeout), Is.True, message);
        }

        /// <summary>
        /// Fails if an event matching the given predicate is observed during the quiet period.
        /// </summary>
        /// <param name="predicate">The condition identifying an unexpected event.</param>
        /// <param name="message">The assertion message if the event is received.</param>
        private void AssertNoEvent(Func<FileSystemEventArgs, bool> predicate, string message)
        {
            Assert.That(SpinWait.SpinUntil(() => events.Any(predicate), quietPeriod), Is.False, message);
        }
    }
}
