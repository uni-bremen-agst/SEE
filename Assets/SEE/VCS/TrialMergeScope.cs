using Microsoft.Extensions.FileSystemGlobbing;
using SEE.Utils;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.VCS
{
    /// <summary>
    /// The files whose conflicts matter for a trial merge: those a code city
    /// shows, as its <see cref="Filter"/> states them.
    /// </summary>
    /// <remarks>
    /// A file is in scope if it lies in one of the directories of
    /// <see cref="Filter.RepositoryPaths"/>, or anywhere if there are none, and
    /// passes <see cref="Filter.Globbing"/>. This is the rule the churn graph
    /// of a BranchCity applies to the files it shows.
    ///
    /// The directories and the globbing are copied when the scope is created,
    /// so that the scope can be used on another thread while the filter is
    /// being edited.
    /// </remarks>
    public sealed class TrialMergeScope
    {
        /// <summary>
        /// The directories, relative to the root of the repository and separated
        /// by <c>/</c>; null for the whole repository.
        /// </summary>
        private readonly string[] directories;

        /// <summary>
        /// Decides the globbing; null if every file passes.
        /// </summary>
        private readonly Matcher matcher;

        /// <summary>
        /// Identifies the scope: two scopes with the same key take in the same
        /// files. Used to key cached outcomes.
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// Creates the scope <paramref name="filter"/> states.
        /// </summary>
        /// <param name="filter">The filter; null takes in every file.</param>
        public TrialMergeScope(Filter filter)
        {
            directories = filter?.RepositoryPaths == null || filter.RepositoryPaths.Length == 0
                ? null
                : filter.RepositoryPaths.ToArray();
            Globbing globbing = filter?.Globbing == null ? null : new Globbing();
            if (globbing != null)
            {
                foreach (KeyValuePair<string, bool> pattern in filter.Globbing)
                {
                    globbing.Add(pattern.Key, pattern.Value);
                }
            }
            matcher = PathGlobbing.ToMatcher(globbing);
            Key = MakeKey(directories, globbing);
        }

        /// <summary>
        /// Whether <paramref name="path"/> denotes a file in scope.
        /// </summary>
        /// <param name="path">The path, relative to the root of the repository and
        /// separated by <c>/</c>; may be null.</param>
        /// <returns>True if and only if the file is in scope.</returns>
        public bool InScope(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            if (directories != null
                && !directories.Any(directory => path.StartsWith(directory + "/", StringComparison.Ordinal)))
            {
                return false;
            }
            return matcher == null || matcher.Matches(path);
        }

        /// <summary>
        /// The key of the scope made of <paramref name="directories"/> and
        /// <paramref name="globbing"/>, independent of the order they are listed in.
        /// </summary>
        /// <param name="directories">The directories; null for all.</param>
        /// <param name="globbing">The globbing; null for none.</param>
        /// <returns>The key.</returns>
        private static string MakeKey(string[] directories, Globbing globbing)
        {
            string directoryPart = directories == null
                ? "*"
                : string.Join("\n", directories.OrderBy(directory => directory, StringComparer.Ordinal));
            string globbingPart = globbing == null
                ? "*"
                : string.Join("\n", globbing.OrderBy(pattern => pattern.Key, StringComparer.Ordinal)
                                            .Select(pattern => (pattern.Value ? "+" : "-") + pattern.Key));
            return directoryPart + "\n|\n" + globbingPart;
        }
    }
}
