using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// The branches a player can choose from, with their conflicts and authors
    /// counted, sorted and searched. Works on a <see cref="BranchConflictReport"/>
    /// alone, without the repository.
    /// </summary>
    public static class BranchList
    {
        /// <summary>
        /// A branch of the list.
        /// </summary>
        public sealed class Row
        {
            /// <summary>
            /// The name of the branch.
            /// </summary>
            public string Branch { get; }

            /// <summary>
            /// The number of distinct files within the scope of the city the branch
            /// would conflict in with at least one other active branch, the default
            /// branch included. A file in conflict with several branches counts once.
            /// </summary>
            public int ConflictCount { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="branch">The name of the branch.</param>
            /// <param name="conflictCount">The number of files it would conflict in.</param>
            internal Row(string branch, int conflictCount)
            {
                Branch = branch;
                ConflictCount = conflictCount;
            }
        }

        /// <summary>
        /// The rows for the active branches of <paramref name="report"/>, those with
        /// the most conflicts first, then by name. The default branch is no row, as
        /// it is not a branch to be chosen, but conflicts with it count.
        /// </summary>
        /// <param name="report">The report; null yields no rows.</param>
        /// <returns>The rows.</returns>
        public static IReadOnlyList<Row> Rows(BranchConflictReport report)
        {
            List<Row> result = new();
            if (report == null)
            {
                return result;
            }
            foreach (string branch in report.ActiveBranches)
            {
                if (branch != report.DefaultBranch)
                {
                    result.Add(new Row(branch, SelectedBranchConflicts.ByFile(report, branch).Count));
                }
            }
            result.Sort(Compare);
            return result;
        }

        /// <summary>
        /// The rows of <paramref name="rows"/> whose branch contains every word of
        /// <paramref name="search"/>, ignoring case, in the same order.
        /// </summary>
        /// <param name="rows">The rows.</param>
        /// <param name="search">What is searched for; null or blank keeps every row.</param>
        /// <returns>The rows found.</returns>
        public static IReadOnlyList<Row> Search(IReadOnlyList<Row> rows, string search)
        {
            string[] words = (search ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<Row> result = new();
            foreach (Row row in rows)
            {
                bool found = true;
                foreach (string word in words)
                {
                    if (row.Branch.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        found = false;
                    }
                }
                if (found)
                {
                    result.Add(row);
                }
            }
            return result;
        }

        /// <summary>
        /// Compares two rows: more conflicts first, then by name, ignoring case
        /// unless the names differ in nothing else.
        /// </summary>
        /// <param name="x">A row.</param>
        /// <param name="y">Another row.</param>
        /// <returns>As for <see cref="IComparer{T}.Compare"/>.</returns>
        private static int Compare(Row x, Row y)
        {
            int result = y.ConflictCount.CompareTo(x.ConflictCount);
            if (result == 0)
            {
                result = string.Compare(x.Branch, y.Branch, StringComparison.OrdinalIgnoreCase);
            }
            if (result == 0)
            {
                result = string.CompareOrdinal(x.Branch, y.Branch);
            }
            return result;
        }
    }
}
