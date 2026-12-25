using LibGit2Sharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace SEE.VCS
{
    /// <summary>
    /// Works out what a branch would bring if it were merged into the default
    /// branch, within the files a BranchCity shows: the changes from the merge base
    /// of the two to the tip of the branch, how far the branch is ahead and behind,
    /// and who made its commits.
    /// </summary>
    /// <remarks>
    /// The tips are given by their SHAs, those of the latest
    /// <see cref="BranchConflictReport"/>, and no branch is looked up by its name,
    /// so that a fetch running meanwhile does not matter.
    ///
    /// LibGit2Sharp is not safe to be used from several threads at once on the
    /// same repository. The analysis opens a repository of its own, closed before
    /// it returns, and the summary holds names, SHAs and paths only. It runs on the
    /// thread it is called on; it is meant to be called on a thread other than the
    /// main thread of Unity.
    ///
    /// The changes and authors are taken from <see cref="BranchSummaryCache"/> where
    /// it holds them and put there otherwise.
    /// </remarks>
    public static class BranchSummaryAnalysis
    {
        /// <summary>
        /// Works out the summary of <paramref name="branch"/> against
        /// <paramref name="defaultBranch"/>.
        /// </summary>
        /// <param name="repositoryConfig">The configuration of the repository of the city,
        /// whose filter gives the scope; it is only read.</param>
        /// <param name="branch">The branch.</param>
        /// <param name="tipSha">The SHA of the tip of <paramref name="branch"/>.</param>
        /// <param name="defaultBranch">The branch origin/HEAD refers to.</param>
        /// <param name="defaultSha">The SHA of the tip of <paramref name="defaultBranch"/>.</param>
        /// <param name="cache">The changes kept across summaries.</param>
        /// <param name="token">Cancels the analysis between two steps.</param>
        /// <returns>The summary.</returns>
        /// <exception cref="ArgumentNullException">Thrown if any argument is null.</exception>
        /// <exception cref="InvalidOperationException">Thrown if a tip is not in the
        /// repository or the two branches have no common history.</exception>
        /// <exception cref="OperationCanceledException">Thrown if <paramref name="token"/>
        /// is cancelled.</exception>
        public static BranchSummary Run(GitRepository repositoryConfig, string branch, string tipSha,
                                        string defaultBranch, string defaultSha,
                                        BranchSummaryCache cache, CancellationToken token)
        {
            if (repositoryConfig == null)
            {
                throw new ArgumentNullException(nameof(repositoryConfig));
            }
            if (branch == null || tipSha == null)
            {
                throw new ArgumentNullException(branch == null ? nameof(branch) : nameof(tipSha));
            }
            if (defaultBranch == null || defaultSha == null)
            {
                throw new ArgumentNullException(defaultBranch == null ? nameof(defaultBranch) : nameof(defaultSha));
            }
            if (cache == null)
            {
                throw new ArgumentNullException(nameof(cache));
            }
            token.ThrowIfCancellationRequested();
            Stopwatch stopwatch = Stopwatch.StartNew();

            if (branch == defaultBranch)
            {
                return new BranchSummary(branch, tipSha, defaultBranch, tipSha, isDefault: true,
                                         aheadBy: 0, behindBy: 0, paths: null, fileCount: 0,
                                         linesAdded: 0, linesDeleted: 0, authors: null, authorsByFile: null,
                                         fromCache: false, stopwatch.Elapsed);
            }

            TrialMergeScope scope = new(repositoryConfig.VCSFilter);
            using Repository repository = new(repositoryConfig.RepositoryPath.Path);
            Commit tip = Lookup(repository, branch, tipSha);
            Commit defaultTip = Lookup(repository, defaultBranch, defaultSha);
            HistoryDivergence divergence = repository.ObjectDatabase.CalculateHistoryDivergence(tip, defaultTip);
            Commit mergeBase = divergence.CommonAncestor;
            if (mergeBase == null)
            {
                throw new InvalidOperationException($"{branch} and {defaultBranch} have no common history.");
            }
            token.ThrowIfCancellationRequested();

            string key = BranchSummaryCache.KeyOf(tip.Sha, mergeBase.Sha, scope);
            bool fromCache = cache.TryGet(key, out BranchSummaryCache.Entry entry);
            if (!fromCache)
            {
                Mailmap mailmap = Mailmap.Read(Path.Combine(repositoryConfig.RepositoryPath.Path, Mailmap.Filename));
                entry = Changes(repository, mergeBase, tip, scope, mailmap, token);
                cache.Set(key, entry);
            }
            stopwatch.Stop();
            return new BranchSummary(branch, tip.Sha, defaultBranch, mergeBase.Sha, isDefault: false,
                                     divergence.AheadBy ?? 0, divergence.BehindBy ?? 0,
                                     entry.Paths, entry.FileCount, entry.LinesAdded, entry.LinesDeleted,
                                     entry.Authors, entry.AuthorsByFile, fromCache, stopwatch.Elapsed,
                                     entry.LinesByFile);
        }

        /// <summary>
        /// The commit <paramref name="sha"/>, the tip of <paramref name="branch"/>.
        /// </summary>
        /// <param name="repository">The repository.</param>
        /// <param name="branch">The branch, for the message of the exception.</param>
        /// <param name="sha">The SHA of the commit.</param>
        /// <returns>The commit.</returns>
        /// <exception cref="InvalidOperationException">Thrown if there is no such commit.</exception>
        private static Commit Lookup(Repository repository, string branch, string sha)
        {
            Commit result = repository.Lookup<Commit>(sha);
            if (result == null)
            {
                throw new InvalidOperationException($"The tip {sha} of {branch} is not in the repository.");
            }
            return result;
        }

        /// <summary>
        /// The changes from <paramref name="mergeBase"/> to <paramref name="tip"/>
        /// within <paramref name="scope"/>, and the authors of the commits in between,
        /// of all of them and of every file of the branch.
        /// </summary>
        /// <param name="repository">The repository.</param>
        /// <param name="mergeBase">The merge base.</param>
        /// <param name="tip">The tip of the branch.</param>
        /// <param name="scope">The scope of the city.</param>
        /// <param name="mailmap">Gives the canonical identity of an author.</param>
        /// <param name="token">Cancels the work between two files or commits.</param>
        /// <returns>The changes and authors.</returns>
        private static BranchSummaryCache.Entry Changes(Repository repository, Commit mergeBase, Commit tip,
                                                        TrialMergeScope scope, Mailmap mailmap,
                                                        CancellationToken token)
        {
            // Renames are told apart, so that a renamed file counts once.
            CompareOptions options = new() { Similarity = SimilarityOptions.Renames };

            // Which files are touched is cheap to find out; the lines are counted
            // only for those within the scope.
            SortedSet<string> paths = new(StringComparer.Ordinal);
            List<string> pathsToCount = new();
            int fileCount = 0;
            foreach (TreeEntryChanges change in repository.Diff.Compare<TreeChanges>(mergeBase.Tree, tip.Tree, options))
            {
                token.ThrowIfCancellationRequested();
                bool newInScope = scope.InScope(change.Path);
                bool oldInScope = scope.InScope(change.OldPath);
                if (!newInScope && !oldInScope)
                {
                    continue;
                }
                fileCount++;
                if (newInScope)
                {
                    paths.Add(change.Path);
                }
                if (oldInScope)
                {
                    paths.Add(change.OldPath);
                }
                // Both names of a renamed file, so that it is still seen as renamed.
                pathsToCount.Add(change.Path);
                if (change.OldPath != change.Path)
                {
                    pathsToCount.Add(change.OldPath);
                }
            }

            int linesAdded = 0;
            int linesDeleted = 0;
            Dictionary<string, (int Added, int Deleted)> linesByFile = new(StringComparer.Ordinal);
            if (pathsToCount.Count > 0)
            {
                // Explicit paths, so that none is taken for a pattern.
                Patch patch = repository.Diff.Compare<Patch>(mergeBase.Tree, tip.Tree, pathsToCount,
                                                             new ExplicitPathsOptions(), options);
                foreach (PatchEntryChanges change in patch)
                {
                    token.ThrowIfCancellationRequested();
                    if (scope.InScope(change.Path) || scope.InScope(change.OldPath))
                    {
                        linesAdded += change.LinesAdded;
                        linesDeleted += change.LinesDeleted;
                        // The city may have a building for either name of a renamed file.
                        foreach (string path in new[] { change.OldPath, change.Path })
                        {
                            if (paths.Contains(path))
                            {
                                linesByFile[path] = (change.LinesAdded, change.LinesDeleted);
                            }
                        }
                    }
                }
            }

            SortedSet<string> authors = new(StringComparer.Ordinal);
            Dictionary<string, SortedSet<string>> authorsByFile = new(StringComparer.Ordinal);
            CommitFilter commits = new() { IncludeReachableFrom = tip, ExcludeReachableFrom = mergeBase };
            foreach (Commit commit in repository.Commits.QueryBy(commits))
            {
                token.ThrowIfCancellationRequested();
                string author = mailmap.AuthorOf(commit.Author).ToString();
                authors.Add(author);
                AddAuthorOfFiles(repository, commit, author, paths, authorsByFile);
            }

            Dictionary<string, IReadOnlyList<string>> authorsOfFiles = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, SortedSet<string>> file in authorsByFile)
            {
                authorsOfFiles[file.Key] = new List<string>(file.Value);
            }
            return new BranchSummaryCache.Entry(new List<string>(paths), fileCount, linesAdded, linesDeleted,
                                                new List<string>(authors), authorsOfFiles, linesByFile);
        }

        /// <summary>
        /// Adds <paramref name="author"/> to the authors of every one of
        /// <paramref name="paths"/> that <paramref name="commit"/> changes against
        /// its parent; does nothing for a merge commit or a commit without a parent.
        /// </summary>
        /// <param name="repository">The repository.</param>
        /// <param name="commit">The commit.</param>
        /// <param name="author">Its author, after the .mailmap.</param>
        /// <param name="paths">The files of the branch.</param>
        /// <param name="authorsByFile">The authors of every file, added to.</param>
        private static void AddAuthorOfFiles(Repository repository, Commit commit, string author,
                                             SortedSet<string> paths,
                                             Dictionary<string, SortedSet<string>> authorsByFile)
        {
            if (paths.Count == 0)
            {
                return;
            }
            Commit parent = null;
            int parents = 0;
            foreach (Commit candidate in commit.Parents)
            {
                parent = candidate;
                parents++;
            }
            if (parents != 1)
            {
                return;
            }
            // Only the files of the branch are compared, given as explicit paths,
            // which is much cheaper than comparing the whole trees; most of them
            // the commit leaves alone, which must not be taken for an error. A file
            // renamed in between is seen under the names it has at the merge base
            // and at the tip only.
            ExplicitPathsOptions explicitPaths = new() { ShouldFailOnUnmatchedPath = false };
            foreach (TreeEntryChanges change in repository.Diff.Compare<TreeChanges>
                         (parent.Tree, commit.Tree, paths, explicitPaths))
            {
                AddAuthor(change.Path);
                if (change.OldPath != change.Path)
                {
                    AddAuthor(change.OldPath);
                }
            }

            void AddAuthor(string path)
            {
                if (path == null || !paths.Contains(path))
                {
                    return;
                }
                if (!authorsByFile.TryGetValue(path, out SortedSet<string> authorsOfFile))
                {
                    authorsOfFile = new SortedSet<string>(StringComparer.Ordinal);
                    authorsByFile[path] = authorsOfFile;
                }
                authorsOfFile.Add(author);
            }
        }
    }
}
