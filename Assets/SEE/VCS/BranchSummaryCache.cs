using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Keeps in memory what <see cref="BranchSummaryAnalysis"/> has worked out of
    /// the changes a branch brings, by the SHAs of its tip and of its merge base
    /// with the default branch, and by the scope of the city.
    /// </summary>
    /// <remarks>
    /// How far the branch is ahead and behind is not kept: it is worked out each
    /// time, the default branch moving on without the merge base moving.
    ///
    /// Safe to be used from several threads.
    /// </remarks>
    public sealed class BranchSummaryCache
    {
        /// <summary>
        /// What is kept of the changes from a merge base to a tip.
        /// </summary>
        internal sealed class Entry
        {
            /// <summary>
            /// The paths within the scope touched, sorted ordinally.
            /// </summary>
            internal IReadOnlyList<string> Paths { get; }

            /// <summary>
            /// How many files within the scope are touched.
            /// </summary>
            internal int FileCount { get; }

            /// <summary>
            /// The lines added within the scope.
            /// </summary>
            internal int LinesAdded { get; }

            /// <summary>
            /// The lines removed within the scope.
            /// </summary>
            internal int LinesDeleted { get; }

            /// <summary>
            /// The distinct authors of all commits, sorted.
            /// </summary>
            internal IReadOnlyList<string> Authors { get; }

            /// <summary>
            /// The authors of every path within the scope touched; see
            /// <see cref="BranchSummary.AuthorsByFile"/>.
            /// </summary>
            internal IReadOnlyDictionary<string, IReadOnlyList<string>> AuthorsByFile { get; }

            /// <summary>
            /// The lines added to and removed from every path within the scope touched; see
            /// <see cref="BranchSummary.LinesByFile"/>.
            /// </summary>
            internal IReadOnlyDictionary<string, (int Added, int Deleted)> LinesByFile { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="paths">The paths within the scope touched.</param>
            /// <param name="fileCount">How many files within the scope are touched.</param>
            /// <param name="linesAdded">The lines added within the scope.</param>
            /// <param name="linesDeleted">The lines removed within the scope.</param>
            /// <param name="authors">The distinct authors of all commits.</param>
            /// <param name="authorsByFile">The authors of every path within the scope touched.</param>
            /// <param name="linesByFile">The lines added to and removed from each of these paths.</param>
            internal Entry(IReadOnlyList<string> paths, int fileCount, int linesAdded, int linesDeleted,
                           IReadOnlyList<string> authors,
                           IReadOnlyDictionary<string, IReadOnlyList<string>> authorsByFile,
                           IReadOnlyDictionary<string, (int Added, int Deleted)> linesByFile)
            {
                Paths = paths;
                FileCount = fileCount;
                LinesAdded = linesAdded;
                LinesDeleted = linesDeleted;
                Authors = authors;
                AuthorsByFile = authorsByFile;
                LinesByFile = linesByFile;
            }
        }

        /// <summary>
        /// The entries by their key; see <see cref="KeyOf"/>.
        /// </summary>
        private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);

        /// <summary>
        /// The number of entries.
        /// </summary>
        public int Count => entries.Count;

        /// <summary>
        /// Removes all entries.
        /// </summary>
        public void Clear()
        {
            entries.Clear();
        }

        /// <summary>
        /// The key of the changes from <paramref name="mergeBaseSha"/> to
        /// <paramref name="tipSha"/> within <paramref name="scope"/>.
        /// </summary>
        /// <param name="tipSha">The SHA of the tip of the branch.</param>
        /// <param name="mergeBaseSha">The SHA of the merge base.</param>
        /// <param name="scope">The scope of the city.</param>
        /// <returns>The key.</returns>
        internal static string KeyOf(string tipSha, string mergeBaseSha, TrialMergeScope scope)
        {
            return tipSha + " " + mergeBaseSha + "\n" + scope.Key;
        }

        /// <summary>
        /// Looks up the entry for <paramref name="key"/>.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="entry">The entry, if there is one.</param>
        /// <returns>True if there is an entry.</returns>
        internal bool TryGet(string key, out Entry entry)
        {
            return entries.TryGetValue(key, out entry);
        }

        /// <summary>
        /// Keeps <paramref name="entry"/> under <paramref name="key"/>.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="entry">The entry.</param>
        internal void Set(string key, Entry entry)
        {
            entries[key] = entry;
        }
    }
}
