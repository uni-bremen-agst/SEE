using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Which files a chosen branch would conflict in if merged with another active
    /// branch, and with which branches, as a <see cref="BranchConflictReport"/> states.
    /// </summary>
    /// <remarks>
    /// Pure logic, independent of Unity, so that it can be tested on its own.
    /// </remarks>
    public static class SelectedBranchConflicts
    {
        /// <summary>
        /// Stands for no branch selected, as the entry of a drop-down list shows it.
        /// </summary>
        /// <remarks>
        /// It cannot be taken for the name of an active branch, which is that of a
        /// remote-tracking branch, such as origin/master.
        /// </remarks>
        public const string NoBranch = "(none)";

        /// <summary>
        /// Whether <paramref name="branch"/> stands for no branch selected:
        /// <see cref="NoBranch"/>, an empty string or null.
        /// </summary>
        /// <param name="branch">The selected branch.</param>
        /// <returns>True if no branch is selected.</returns>
        public static bool IsNoBranch(string branch)
        {
            return string.IsNullOrEmpty(branch) || branch == NoBranch;
        }

        /// <summary>
        /// Maps every file in the scope of the city that <paramref name="branch"/>
        /// would conflict in onto the other branches it would conflict with there,
        /// sorted ordinally and without duplicates.
        /// </summary>
        /// <remarks>
        /// Only the pairs of <paramref name="report"/> that include
        /// <paramref name="branch"/> and have <see cref="BranchConflictReport.PairOutcome.HasConflicts"/>
        /// count. Their <see cref="BranchConflictReport.PairOutcome.ConflictingPaths"/>
        /// lie within the scope already, so conflicts outside it never show up.
        /// </remarks>
        /// <param name="report">The outcome of the trial merges; may be null.</param>
        /// <param name="branch">The chosen branch; see <see cref="IsNoBranch"/> for none.</param>
        /// <returns>The other branches per conflicting path, the paths sorted
        /// ordinally; empty if no branch is chosen or there is no report.</returns>
        public static IReadOnlyDictionary<string, IReadOnlyList<string>> ByFile(BranchConflictReport report,
                                                                                 string branch)
        {
            SortedDictionary<string, SortedSet<string>> others = new(StringComparer.Ordinal);
            if (report != null && !IsNoBranch(branch))
            {
                foreach (BranchConflictReport.PairOutcome pair in report.Pairs)
                {
                    if (!pair.HasConflicts)
                    {
                        continue;
                    }
                    string other;
                    if (pair.First == branch)
                    {
                        other = pair.Second;
                    }
                    else if (pair.Second == branch)
                    {
                        other = pair.First;
                    }
                    else
                    {
                        continue;
                    }
                    foreach (string path in pair.ConflictingPaths)
                    {
                        if (!others.TryGetValue(path, out SortedSet<string> branches))
                        {
                            branches = new SortedSet<string>(StringComparer.Ordinal);
                            others[path] = branches;
                        }
                        branches.Add(other);
                    }
                }
            }

            SortedDictionary<string, IReadOnlyList<string>> result = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, SortedSet<string>> entry in others)
            {
                result[entry.Key] = new List<string>(entry.Value);
            }
            return result;
        }

        /// <summary>
        /// The line shown when hovering over a file <paramref name="branches"/>
        /// would conflict in, e.g. "Merge conflict with: origin/a, origin/b".
        /// </summary>
        /// <param name="branches">The other branches, as <see cref="ByFile"/> lists them.</param>
        /// <returns>The line.</returns>
        public static string HoverLine(IEnumerable<string> branches)
        {
            return "Merge conflict with: " + string.Join(", ", branches);
        }
    }
}
