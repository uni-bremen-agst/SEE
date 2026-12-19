using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Outcomes of trial merges already worked out, held in memory and keyed by
    /// the SHAs of the two commits merged, in either order, and by the scope
    /// the conflicting paths were narrowed to.
    /// </summary>
    /// <remarks>
    /// A commit never changes, so an outcome stays valid as long as the scope
    /// does: only the pairs one of whose tips has moved need to be merged anew.
    ///
    /// Safe to be used from several threads at once, which happens when a
    /// cancelled computation is still finishing its current pair while the
    /// next one has started.
    /// </remarks>
    public sealed class TrialMergeCache
    {
        /// <summary>
        /// The outcome of a trial merge, narrowed to a scope.
        /// </summary>
        internal sealed class Entry
        {
            /// <summary>
            /// Why the pair was skipped; <see cref="TrialMergeMatrix.SkipReason.None"/>
            /// if it was merged.
            /// </summary>
            internal TrialMergeMatrix.SkipReason Skipped { get; }

            /// <summary>
            /// The conflicting paths within the scope, sorted.
            /// </summary>
            internal IReadOnlyList<string> ConflictingPaths { get; }

            /// <summary>
            /// Whether the merge conflicts in any file outside the scope.
            /// </summary>
            internal bool HasConflictsOutsideScope { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="skipped">Why the pair was skipped, if it was.</param>
            /// <param name="conflictingPaths">The conflicting paths within the scope.</param>
            /// <param name="hasConflictsOutsideScope">Whether there are conflicts outside the scope.</param>
            internal Entry(TrialMergeMatrix.SkipReason skipped, IReadOnlyList<string> conflictingPaths,
                           bool hasConflictsOutsideScope)
            {
                Skipped = skipped;
                ConflictingPaths = conflictingPaths;
                HasConflictsOutsideScope = hasConflictsOutsideScope;
            }
        }

        /// <summary>
        /// The outcomes, keyed as <see cref="KeyOf"/> states.
        /// </summary>
        private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);

        /// <summary>
        /// The number of outcomes held.
        /// </summary>
        public int Count => entries.Count;

        /// <summary>
        /// Forgets every outcome.
        /// </summary>
        public void Clear()
        {
            entries.Clear();
        }

        /// <summary>
        /// The key of the outcome of merging the commits <paramref name="sha"/>
        /// and <paramref name="otherSha"/>, in either order, narrowed to
        /// <paramref name="scope"/>.
        /// </summary>
        /// <param name="sha">The SHA of one commit.</param>
        /// <param name="otherSha">The SHA of the other commit.</param>
        /// <param name="scope">The scope.</param>
        /// <returns>The key.</returns>
        internal static string KeyOf(string sha, string otherSha, TrialMergeScope scope)
        {
            bool inOrder = string.CompareOrdinal(sha, otherSha) <= 0;
            string low = inOrder ? sha : otherSha;
            string high = inOrder ? otherSha : sha;
            return low + " " + high + "\n" + scope.Key;
        }

        /// <summary>
        /// The outcome held under <paramref name="key"/>, if any.
        /// </summary>
        /// <param name="key">The key, as <see cref="KeyOf"/> makes it.</param>
        /// <param name="entry">The outcome; null if there is none.</param>
        /// <returns>True if an outcome is held.</returns>
        internal bool TryGet(string key, out Entry entry)
        {
            return entries.TryGetValue(key, out entry);
        }

        /// <summary>
        /// Holds <paramref name="entry"/> under <paramref name="key"/>.
        /// </summary>
        /// <param name="key">The key, as <see cref="KeyOf"/> makes it.</param>
        /// <param name="entry">The outcome.</param>
        internal void Set(string key, Entry entry)
        {
            entries[key] = entry;
        }

        /// <summary>
        /// Forgets every outcome not held under one of <paramref name="keys"/>,
        /// so that the cache does not grow beyond the pairs currently of interest.
        /// </summary>
        /// <param name="keys">The keys of the outcomes to be kept.</param>
        internal void RetainOnly(ISet<string> keys)
        {
            foreach (string key in entries.Keys)
            {
                if (!keys.Contains(key))
                {
                    entries.TryRemove(key, out _);
                }
            }
        }
    }
}
