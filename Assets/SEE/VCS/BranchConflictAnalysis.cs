using LibGit2Sharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SEE.VCS
{
    /// <summary>
    /// Works out, for every pair of the active branches a BranchCity selects,
    /// whether merging them would conflict within the files the city shows.
    /// </summary>
    /// <remarks>
    /// The branches are those <see cref="GitRepositorySession.RelevantBranches"/>
    /// yields for the configuration, save symbolic ones such as origin/HEAD,
    /// which only point at another branch. Of these, a branch is active if its
    /// last commit was made at most the given number of days ago; the branch
    /// origin/HEAD refers to is always active, if it is selected at all.
    ///
    /// The tips of the branches are read once, at the start, and the analysis
    /// works on those SHAs alone thereafter: no branch is looked up by its name
    /// again. A fetch running meanwhile, for instance by the GitPoller, may move
    /// the branches; the report is then about the commits they pointed at when
    /// the analysis started, and the next analysis, once the change has been
    /// noticed, picks up the new tips.
    ///
    /// LibGit2Sharp is not safe to be used from several threads at once on the
    /// same repository. The analysis opens a session and a repository of its own,
    /// both closed before it returns, and the report holds names and SHAs only.
    /// It runs on the thread it is called on; it is meant to be called on a
    /// thread other than the main thread of Unity.
    ///
    /// Outcomes are taken from <see cref="TrialMergeCache"/> where it holds them
    /// and put there otherwise, so that only the pairs one of whose tips has
    /// moved are merged anew.
    /// </remarks>
    public static class BranchConflictAnalysis
    {
        /// <summary>
        /// The canonical name of the symbolic reference denoting the default
        /// branch of the remote repository named origin.
        /// </summary>
        private const string remoteDefaultBranchReference = "refs/remotes/origin/HEAD";

        /// <summary>
        /// A selected branch, as read at the start of the analysis.
        /// </summary>
        private readonly struct BranchTip
        {
            /// <summary>
            /// The friendly name, e.g. <c>origin/master</c>.
            /// </summary>
            public readonly string Name;

            /// <summary>
            /// The SHA of the tip.
            /// </summary>
            public readonly string Sha;

            /// <summary>
            /// Whether origin/HEAD refers to this branch.
            /// </summary>
            public readonly bool IsDefault;

            /// <summary>
            /// When the tip was committed.
            /// </summary>
            public readonly DateTimeOffset When;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="name">The friendly name.</param>
            /// <param name="sha">The SHA of the tip.</param>
            /// <param name="isDefault">Whether origin/HEAD refers to this branch.</param>
            /// <param name="when">When the tip was committed.</param>
            public BranchTip(string name, string sha, bool isDefault, DateTimeOffset when)
            {
                Name = name;
                Sha = sha;
                IsDefault = isDefault;
                When = when;
            }
        }

        /// <summary>
        /// Carries out the analysis described in the remarks on this class.
        /// </summary>
        /// <param name="repositoryConfig">The repository and the filter of the city:
        /// its <see cref="Filter.Branches"/> select the branches, its directories
        /// and globbing state the scope. It is only read, but it must not be
        /// changed while the analysis runs; hand over a copy if need be.</param>
        /// <param name="activeDays">How many days old the last commit of a branch may at
        /// most be for the branch to be active.</param>
        /// <param name="now">The instant the age of a commit is measured from.</param>
        /// <param name="cache">Where outcomes are taken from and put.</param>
        /// <param name="token">Checked before each pair; the analysis stops by throwing
        /// an <see cref="OperationCanceledException"/> once it is cancelled. The
        /// outcomes worked out until then stay in <paramref name="cache"/>.</param>
        /// <param name="changePercentage">Called after each pair with the share of pairs
        /// done so far, from 0 to 1; may be null.</param>
        /// <returns>The report.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="repositoryConfig"/>
        /// or <paramref name="cache"/> is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown if <paramref name="token"/>
        /// is cancelled.</exception>
        public static BranchConflictReport Run(GitRepository repositoryConfig, int activeDays, DateTimeOffset now,
                                               TrialMergeCache cache, CancellationToken token,
                                               Action<float> changePercentage = null)
        {
            if (repositoryConfig == null)
            {
                throw new ArgumentNullException(nameof(repositoryConfig));
            }
            if (cache == null)
            {
                throw new ArgumentNullException(nameof(cache));
            }
            token.ThrowIfCancellationRequested();
            Stopwatch stopwatch = Stopwatch.StartNew();
            TrialMergeScope scope = new(repositoryConfig.VCSFilter);

            using Repository repository = new(repositoryConfig.RepositoryPath.Path);
            IList<BranchTip> selected = Snapshot(repositoryConfig, repository);
            DateTimeOffset oldest = now.AddDays(-activeDays);
            List<BranchTip> active = selected.Where(branch => branch.IsDefault || branch.When >= oldest).ToList();
            // Looked up by SHA, so that a branch moved since the snapshot does not matter.
            Commit[] tips = active.Select(branch => repository.Lookup<Commit>(branch.Sha)).ToArray();

            int total = active.Count * (active.Count - 1) / 2;
            List<BranchConflictReport.PairOutcome> pairs = new(total);
            HashSet<string> keys = new(StringComparer.Ordinal);
            for (int i = 0; i < active.Count; i++)
            {
                for (int j = i + 1; j < active.Count; j++)
                {
                    token.ThrowIfCancellationRequested();
                    string key = TrialMergeCache.KeyOf(active[i].Sha, active[j].Sha, scope);
                    keys.Add(key);
                    bool fromCache = cache.TryGet(key, out TrialMergeCache.Entry entry);
                    if (!fromCache)
                    {
                        entry = Narrowed(TrialMergeMatrix.Outcome(repository, active[i].Name, tips[i],
                                                                  active[j].Name, tips[j]),
                                         scope);
                        cache.Set(key, entry);
                    }
                    pairs.Add(new BranchConflictReport.PairOutcome
                                  (active[i].Name, active[i].Sha, active[j].Name, active[j].Sha,
                                   entry.Skipped, entry.ConflictingPaths, entry.HasConflictsOutsideScope,
                                   fromCache));
                    changePercentage?.Invoke((float)pairs.Count / total);
                }
            }
            cache.RetainOnly(keys);
            stopwatch.Stop();

            string defaultBranch = active.Where(branch => branch.IsDefault)
                                         .Select(branch => branch.Name)
                                         .FirstOrDefault();
            Dictionary<string, string> tipShas = new(StringComparer.Ordinal);
            foreach (BranchTip branch in active)
            {
                tipShas[branch.Name] = branch.Sha;
            }
            return new BranchConflictReport(selected.Count, active.Select(branch => branch.Name).ToList(),
                                            defaultBranch, activeDays, pairs, stopwatch.Elapsed, tipShas);
        }

        /// <summary>
        /// Reads the branches the city selects, with their tips, once.
        /// </summary>
        /// <param name="repositoryConfig">The configuration of the city.</param>
        /// <param name="repository">The repository the analysis works on, used to find
        /// out which branch origin/HEAD refers to.</param>
        /// <returns>The selected branches, in the order of preference of the session.</returns>
        private static IList<BranchTip> Snapshot(GitRepository repositoryConfig, Repository repository)
        {
            string defaultBranch = (repository.Refs[remoteDefaultBranchReference] as SymbolicReference)?
                                       .Target?.CanonicalName;
            List<BranchTip> result = new();
            using GitRepositorySession session = repositoryConfig.OpenGitSession();
            // A Branch must not outlive the session, so what is needed is read out here.
            foreach (Branch branch in session.RelevantBranches())
            {
                // Left out as ChurnGraphGenerator leaves it out: a symbolic reference,
                // origin/HEAD in particular, only points at another branch.
                if (branch.FriendlyName.EndsWith("/HEAD", StringComparison.Ordinal) || branch.Tip == null)
                {
                    continue;
                }
                result.Add(new BranchTip(branch.FriendlyName, branch.Tip.Sha,
                                         branch.CanonicalName == defaultBranch,
                                         branch.Tip.Committer.When));
            }
            return result;
        }

        /// <summary>
        /// <paramref name="pair"/> narrowed to <paramref name="scope"/>.
        /// </summary>
        /// <param name="pair">The outcome of the trial merge.</param>
        /// <param name="scope">The scope.</param>
        /// <returns>The narrowed outcome.</returns>
        private static TrialMergeCache.Entry Narrowed(TrialMergeMatrix.Pair pair, TrialMergeScope scope)
        {
            List<string> inScope = new();
            bool outsideScope = false;
            foreach (string path in pair.ConflictingPaths)
            {
                if (scope.InScope(path))
                {
                    inScope.Add(path);
                }
                else
                {
                    outsideScope = true;
                }
            }
            return new TrialMergeCache.Entry(pair.Skipped, inScope, outsideScope);
        }
    }
}
