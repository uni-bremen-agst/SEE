using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SEE.Issues
{
    /// <summary>
    /// Access to the issues of one project in one issue tracker.
    /// </summary>
    /// <remarks>
    /// Implementations translate between the API of a particular issue tracker and the
    /// tracker-independent model (<see cref="Issue"/>, <see cref="IssueComment"/>,
    /// <see cref="NewIssue"/>). All methods report failures by throwing an
    /// <see cref="IssueTrackerException"/>.
    /// </remarks>
    public interface IIssueTracker
    {
        /// <summary>
        /// Retrieves all issues of the project that satisfy <paramref name="stateFilter"/>.
        /// </summary>
        /// <param name="stateFilter">Selects the issues by their state.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The retrieved issues.</returns>
        /// <exception cref="IssueTrackerException">If the issues could not be retrieved.</exception>
        UniTask<IList<Issue>> GetIssuesAsync(IssueStateFilter stateFilter,
                                             CancellationToken cancellationToken = default);

        /// <summary>
        /// Retrieves the comments on <paramref name="issue"/> in chronological order.
        /// </summary>
        /// <param name="issue">The issue whose comments are to be retrieved. It must
        /// have been retrieved from this tracker.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The comments on <paramref name="issue"/>.</returns>
        /// <exception cref="IssueTrackerException">If the comments could not be retrieved.</exception>
        UniTask<IList<IssueComment>> GetCommentsAsync(Issue issue, CancellationToken cancellationToken = default);

        /// <summary>
        /// Creates a new issue in the project.
        /// </summary>
        /// <param name="newIssue">The data of the issue to be created.</param>
        /// <param name="cancellationToken">Token to cancel the creation.</param>
        /// <returns>The created issue as stored by the issue tracker.</returns>
        /// <exception cref="System.ArgumentException">If <paramref name="newIssue"/> has
        /// no title.</exception>
        /// <exception cref="IssueTrackerException">If the issue could not be created.</exception>
        UniTask<Issue> CreateIssueAsync(NewIssue newIssue, CancellationToken cancellationToken = default);
    }
}
