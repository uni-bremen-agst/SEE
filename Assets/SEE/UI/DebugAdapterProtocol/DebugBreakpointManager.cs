using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using System;
using System.Collections.Generic;
using System.IO;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Manages the breakpoints of all code windows.
    /// </summary>
    /// <remarks>
    /// Paths that name the same file share one entry (see <see cref="PathComparer"/>): on Windows,
    /// paths differing only in case or in '/' versus '\' are the same file. The debug adapter
    /// replaces all breakpoints of a file with each request, so two entries for one file would
    /// make the breakpoints of the other entry disappear. Events pass the path of the entry.
    /// </remarks>
    public static class DebugBreakpointManager
    {
        /// <summary>
        /// Triggers when a breakpoint was added.
        /// </summary>
        public static event Action<string, int> OnBreakpointAdded;

        /// <summary>
        /// Triggers when a breakpoint was removed.
        /// </summary>
        public static event Action<string, int> OnBreakpointRemoved;

        /// <summary>
        /// All breakpoints as a readonly collection.
        /// </summary>
        public static IReadOnlyDictionary<string, Dictionary<int, SourceBreakpoint>> Breakpoints => breakpoints;

        /// <summary>
        /// Compares paths of breakpoints: '/' and '\' are the same, and on Windows case is ignored.
        /// </summary>
        public static IEqualityComparer<string> PathComparer { get; } = new BreakpointPathComparer();

        /// <summary>Whether two breakpoint paths name the same file; see <see cref="PathComparer"/>.</summary>
        /// <param name="path">A path.</param>
        /// <param name="other">Another path.</param>
        /// <returns>Whether they are the same file.</returns>
        public static bool SamePath(string path, string other) => PathComparer.Equals(path, other);

        /// <summary>
        /// All breakpoints.
        /// </summary>
        private static readonly Dictionary<string, Dictionary<int, SourceBreakpoint>> breakpoints = new(PathComparer);

        /// <summary>
        /// The breakpoints of <paramref name="path"/>, created if needed, and the path of their entry,
        /// which may differ from <paramref name="path"/> in case or separators.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <returns>The path of the entry and its breakpoints.</returns>
        private static (string key, Dictionary<int, SourceBreakpoint> lines) Entry(string path)
        {
            foreach (KeyValuePair<string, Dictionary<int, SourceBreakpoint>> entry in breakpoints)
            {
                if (SamePath(entry.Key, path))
                {
                    return (entry.Key, entry.Value);
                }
            }
            Dictionary<int, SourceBreakpoint> lines = new();
            breakpoints.Add(path, lines);
            return (path, lines);
        }

        /// <summary>
        /// Adds a breakpoint.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <param name="line">The source code line.</param>
        /// <returns>Whether the breakpoints changed as a result of this call.</returns>
        public static bool AddBreakpoint(string path, int line)
        {
            (string key, Dictionary<int, SourceBreakpoint> fileBreakpoints) = Entry(path);
            if (!fileBreakpoints.ContainsKey(line))
            {
                fileBreakpoints.Add(line, new SourceBreakpoint()
                {
                    Line = line,
                });
                OnBreakpointAdded?.Invoke(key, line);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Removes a breakpoint.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <param name="line">The source code line.</param>
        /// <returns>Whether the breakpoints changed as a result of this call.</returns>
        public static bool RemoveBreakpoint(string path, int line)
        {
            foreach ((string key, Dictionary<int, SourceBreakpoint> fileBreakpoints) in breakpoints)
            {
                if (SamePath(key, path))
                {
                    if (fileBreakpoints.Remove(line))
                    {
                        OnBreakpointRemoved?.Invoke(key, line);
                        return true;
                    }
                    return false;
                }
            }
            return false;
        }

        /// <summary>
        /// Adds or removes a breakpoint.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <param name="line">The source code line.</param>
        /// <param name="add">Whether to add or remove.</param>
        /// <returns>Whether the breakpoints changed as a result of this call.</returns>
        public static bool SetBreakpoint(string path, int line, bool add)
        {
            if (add)
            {
                return AddBreakpoint(path, line);
            }
            else
            {
                return RemoveBreakpoint(path, line);
            }
        }

        /// <summary>
        /// Toggles a breakpoint.
        /// </summary>
        /// <param name="path">The file path.</param>
        /// <param name="line">The source code line.</param>
        public static void ToggleBreakpoint(string path, int line)
        {
            (string key, Dictionary<int, SourceBreakpoint> fileBreakpoints) = Entry(path);
            if (!fileBreakpoints.ContainsKey(line))
            {
                fileBreakpoints.Add(line, new SourceBreakpoint(line));
                OnBreakpointAdded?.Invoke(key, line);
            }
            else
            {
                fileBreakpoints.Remove(line);
                OnBreakpointRemoved?.Invoke(key, line);
            }
        }

        /// <summary>See <see cref="PathComparer"/>.</summary>
        private sealed class BreakpointPathComparer : IEqualityComparer<string>
        {
            /// <summary>Whether file names ignore case, as on Windows.</summary>
            private static bool IgnoreCase => Path.DirectorySeparatorChar == '\\';

            /// <summary>The comparer for the normalized paths.</summary>
            private static StringComparer Strings => IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

            /// <summary><paramref name="path"/> with '\' as separator.</summary>
            /// <param name="path">A path, or null.</param>
            /// <returns>The path with '\' as separator, or null.</returns>
            private static string Normalize(string path) => path?.Replace('/', '\\');

            /// <summary>
            /// Whether <paramref name="x"/> and <paramref name="y"/> name the same file: '/' and '\'
            /// are the same separator, and case is ignored where file names ignore it (Windows).
            /// </summary>
            /// <param name="x">A path, or null.</param>
            /// <param name="y">Another path, or null.</param>
            /// <returns>Whether both name the same file; true if both are null.</returns>
            public bool Equals(string x, string y) => Strings.Equals(Normalize(x), Normalize(y));

            /// <summary>
            /// The hash code of <paramref name="path"/>, equal for all paths that
            /// <see cref="Equals(string, string)"/> considers the same.
            /// </summary>
            /// <param name="path">A path, or null.</param>
            /// <returns>The hash code; 0 for null.</returns>
            public int GetHashCode(string path) => path == null ? 0 : Strings.GetHashCode(Normalize(path));
        }
    }
}
