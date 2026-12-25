using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// What a branch would bring if it were merged into the default branch, the
    /// branch origin/HEAD refers to: the changes from their merge base to the tip
    /// of the branch, within the scope of a city. Only names, SHAs, paths and
    /// numbers, so that it can be handed from one thread to another.
    /// </summary>
    public sealed class BranchSummary
    {
        /// <summary>
        /// The branch.
        /// </summary>
        public string Branch { get; }

        /// <summary>
        /// The SHA of the tip of <see cref="Branch"/>.
        /// </summary>
        public string TipSha { get; }

        /// <summary>
        /// The default branch, which <see cref="Branch"/> is compared with.
        /// </summary>
        public string DefaultBranch { get; }

        /// <summary>
        /// The SHA of the merge base of <see cref="Branch"/> and <see cref="DefaultBranch"/>.
        /// </summary>
        public string MergeBaseSha { get; }

        /// <summary>
        /// Whether <see cref="Branch"/> is the default branch itself, none of whose
        /// files counts as a file of the branch.
        /// </summary>
        public bool IsDefault { get; }

        /// <summary>
        /// Whether <see cref="Branch"/>, not being the default branch, has no commit
        /// the default branch lacks: it is merged already and brings no changes.
        /// </summary>
        public bool IsMerged => !IsDefault && AheadBy == 0;

        /// <summary>
        /// How many commits <see cref="Branch"/> has that <see cref="DefaultBranch"/> lacks.
        /// </summary>
        public int AheadBy { get; }

        /// <summary>
        /// How many commits <see cref="DefaultBranch"/> has that <see cref="Branch"/> lacks.
        /// </summary>
        public int BehindBy { get; }

        /// <summary>
        /// The files of the branch: the paths within the scope of the city that the
        /// changes from the merge base to the tip touch, both the old and the new
        /// one of a renamed file, sorted ordinally.
        /// </summary>
        public IReadOnlyList<string> Paths { get; }

        /// <summary>
        /// How many files within the scope the changes touch, a renamed file
        /// counting once.
        /// </summary>
        public int FileCount { get; }

        /// <summary>
        /// The lines the changes add to the files within the scope.
        /// </summary>
        public int LinesAdded { get; }

        /// <summary>
        /// The lines the changes remove from the files within the scope.
        /// </summary>
        public int LinesDeleted { get; }

        /// <summary>
        /// The lines added to and removed from every one of <see cref="Paths"/>. Both names of
        /// a renamed file have the same numbers, which count only once in <see cref="LinesAdded"/>
        /// and <see cref="LinesDeleted"/>. A deleted file has only removed lines.
        /// </summary>
        public IReadOnlyDictionary<string, (int Added, int Deleted)> LinesByFile { get; }

        /// <summary>
        /// The distinct authors, after the .mailmap of the repository, of all commits
        /// from the merge base to the tip, whether they touch the scope or not, sorted.
        /// </summary>
        public IReadOnlyList<string> Authors { get; }

        /// <summary>
        /// For every one of <see cref="Paths"/> that a commit from the merge base to
        /// the tip with a single parent changes, the distinct authors of those
        /// commits, after the .mailmap, sorted. Merge commits are left out: what
        /// they change was mostly made on another branch.
        /// </summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> AuthorsByFile { get; }

        /// <summary>
        /// Whether the changes and authors were taken from the cache.
        /// </summary>
        public bool FromCache { get; }

        /// <summary>
        /// How long the summary took.
        /// </summary>
        public TimeSpan Elapsed { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="branch">The branch.</param>
        /// <param name="tipSha">The SHA of its tip.</param>
        /// <param name="defaultBranch">The default branch.</param>
        /// <param name="mergeBaseSha">The SHA of their merge base.</param>
        /// <param name="isDefault">Whether the branch is the default branch.</param>
        /// <param name="aheadBy">The commits the branch has that the default branch lacks.</param>
        /// <param name="behindBy">The commits the default branch has that the branch lacks.</param>
        /// <param name="paths">The paths of the files of the branch.</param>
        /// <param name="fileCount">The number of files of the branch.</param>
        /// <param name="linesAdded">The lines added within the scope.</param>
        /// <param name="linesDeleted">The lines removed within the scope.</param>
        /// <param name="authors">The distinct authors.</param>
        /// <param name="authorsByFile">The authors of every file of the branch.</param>
        /// <param name="fromCache">Whether the changes were taken from the cache.</param>
        /// <param name="elapsed">How long the summary took.</param>
        /// <param name="linesByFile">The lines added to and removed from every file; null for none.</param>
        internal BranchSummary(string branch, string tipSha, string defaultBranch, string mergeBaseSha,
                               bool isDefault, int aheadBy, int behindBy,
                               IReadOnlyList<string> paths, int fileCount, int linesAdded, int linesDeleted,
                               IReadOnlyList<string> authors,
                               IReadOnlyDictionary<string, IReadOnlyList<string>> authorsByFile,
                               bool fromCache, TimeSpan elapsed,
                               IReadOnlyDictionary<string, (int Added, int Deleted)> linesByFile = null)
        {
            Branch = branch;
            TipSha = tipSha;
            DefaultBranch = defaultBranch;
            MergeBaseSha = mergeBaseSha;
            IsDefault = isDefault;
            AheadBy = aheadBy;
            BehindBy = behindBy;
            Paths = paths ?? Array.Empty<string>();
            FileCount = fileCount;
            LinesAdded = linesAdded;
            LinesDeleted = linesDeleted;
            Authors = authors ?? Array.Empty<string>();
            AuthorsByFile = authorsByFile ?? new Dictionary<string, IReadOnlyList<string>>();
            FromCache = fromCache;
            Elapsed = elapsed;
            LinesByFile = linesByFile ?? new Dictionary<string, (int Added, int Deleted)>();
        }

        /// <summary>
        /// The summary in one line, for the console.
        /// </summary>
        /// <param name="cityName">The name of the city.</param>
        /// <returns>The line.</returns>
        public string Summary(string cityName)
        {
            return $"Branch view of city \"{cityName}\": " + string.Join("; ", Lines()) + ".";
        }

        /// <summary>
        /// The summary in several lines, for the inspector.
        /// </summary>
        /// <returns>The text.</returns>
        public string Details()
        {
            return string.Join("\n", Lines());
        }

        /// <summary>
        /// The statements the summary consists of.
        /// </summary>
        /// <returns>The statements.</returns>
        private IEnumerable<string> Lines()
        {
            if (IsDefault)
            {
                yield return $"{Branch} is the default branch, which the others are compared with: "
                    + "no file is a file of the branch, the city is shown as usual";
                yield break;
            }
            if (IsMerged)
            {
                yield return $"{Branch} is already merged into {DefaultBranch}: brings no changes";
            }
            else
            {
                yield return $"{Branch} against {DefaultBranch}: {FileCount} files within the city, "
                    + $"{LinesAdded} lines added and {LinesDeleted} removed within it";
            }
            yield return $"{AheadBy} commits ahead, {BehindBy} behind";
            yield return $"{Authors.Count} distinct authors over all commits of the branch, "
                + "within the city or not";
            yield return $"{Elapsed.TotalMilliseconds:F0} ms" + (FromCache ? ", changes from the cache" : "");
        }
    }
}
