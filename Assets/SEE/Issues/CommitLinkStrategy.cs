using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using LibGit2Sharp;
using SEE.VCS;

namespace SEE.Issues
{
    /// <summary>
    /// Finds the files changed by commits whose message refers to an issue by its
    /// <see cref="Issue.Key"/>, e.g., "Fix crash (#42)".
    /// </summary>
    /// <remarks>
    /// Only commits reachable from the currently checked-out commit are considered.
    /// Merged pull requests are covered, too, if the message of the merge commit refers to
    /// the issue, because a merge commit is compared to its first parent.
    ///
    /// The commit messages are read only once per instance. Commits made afterwards are
    /// taken into account only by a new instance.
    /// </remarks>
    public class CommitLinkStrategy : IIssueLinkStrategy
    {
        /// <summary>
        /// The number of characters of a commit ID shown to users.
        /// </summary>
        private const int shortShaLength = 10;

        /// <summary>
        /// The repository whose commits are searched.
        /// </summary>
        private readonly GitRepository repository;

        /// <summary>
        /// Protects <see cref="commits"/>.
        /// </summary>
        private readonly object commitsLock = new();

        /// <summary>
        /// The IDs and messages of all commits, or null if they have not been read yet.
        /// </summary>
        private IList<(string Sha, string Message)> commits;

        /// <summary>
        /// The name of this strategy as shown to users.
        /// </summary>
        public string Name => "Changed by commit";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="repository">The repository whose commits are to be searched.</param>
        /// <exception cref="ArgumentNullException">If <paramref name="repository"/> is null.</exception>
        public CommitLinkStrategy(GitRepository repository)
        {
            this.repository = repository ?? throw new ArgumentNullException(nameof(repository));
        }

        /// <summary>
        /// Returns the files changed by the commits referring to <paramref name="issue"/>.
        /// The repository is accessed on a background thread.
        /// </summary>
        /// <param name="issue">The issue.</param>
        /// <param name="cancellationToken">Token to cancel the search.</param>
        /// <returns>The references found; may be empty.</returns>
        /// <exception cref="LibGit2SharpException">If the repository cannot be read.</exception>
        public UniTask<IList<NodeReference>> FindReferencesAsync(Issue issue, CancellationToken cancellationToken = default)
        {
            return UniTask.RunOnThreadPool(() => FindReferences(issue, cancellationToken),
                                           cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Returns the files changed by the commits referring to <paramref name="issue"/>.
        /// </summary>
        /// <param name="issue">The issue.</param>
        /// <param name="cancellationToken">Token to cancel the search.</param>
        /// <returns>The references found; may be empty.</returns>
        /// <exception cref="LibGit2SharpException">If the repository cannot be read.</exception>
        public IList<NodeReference> FindReferences(Issue issue, CancellationToken cancellationToken = default)
        {
            List<NodeReference> result = new();
            if (string.IsNullOrWhiteSpace(issue.Key))
            {
                return result;
            }
            // The key must not be part of a longer key. Moreover, owner/repository#42 refers
            // to an issue of another project.
            Regex keyRegex = new($@"(?<![\w/#-]){Regex.Escape(issue.Key)}(?!\w)");

            using GitRepositorySession session = repository.OpenGitSession();
            foreach ((string sha, string message) in ReadCommits(session, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!keyRegex.IsMatch(message))
                {
                    continue;
                }
                Commit commit = session.Lookup(sha);
                using TreeChanges changes = session.Compare<TreeChanges>(commit.Parents.FirstOrDefault()?.Tree, commit.Tree,
                                                                         null, new CompareOptions());
                string evidence = $"{sha.Substring(0, shortShaLength)} \"{commit.MessageShort}\"";
                result.AddRange(changes.Select(change => new NodeReference(NodeReferenceKind.RepositoryPath, change.Path,
                                                                           Name, evidence)));
            }
            return result;
        }

        /// <summary>
        /// Returns the IDs and messages of all commits, reading them upon the first call.
        /// </summary>
        /// <param name="session">Access to the repository.</param>
        /// <param name="cancellationToken">Token to cancel the reading.</param>
        /// <returns>The IDs and messages of all commits, the most recent commit first.</returns>
        private IList<(string Sha, string Message)> ReadCommits(GitRepositorySession session, CancellationToken cancellationToken)
        {
            lock (commitsLock)
            {
                if (commits == null)
                {
                    List<(string, string)> read = new();
                    foreach (Commit commit in session.Commits(new CommitFilter { SortBy = CommitSortStrategies.Time }))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        read.Add((commit.Sha, commit.Message));
                    }
                    commits = read;
                }
                return commits;
            }
        }
    }
}
