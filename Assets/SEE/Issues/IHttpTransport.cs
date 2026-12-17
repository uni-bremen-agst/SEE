using System.Threading;
using Cysharp.Threading.Tasks;

namespace SEE.Issues
{
    /// <summary>
    /// Sends HTTP requests on behalf of an <see cref="IIssueTracker"/>.
    /// </summary>
    /// <remarks>
    /// This abstraction decouples the issue trackers from Unity's networking, so that
    /// they can be tested with recorded responses. The implementation used at run-time
    /// is <see cref="UnityWebRequestTransport"/>.
    /// </remarks>
    public interface IHttpTransport
    {
        /// <summary>
        /// Sends <paramref name="request"/> and returns the response.
        /// </summary>
        /// <remarks>
        /// A response with an error status code (4xx, 5xx) is returned normally;
        /// interpreting it is up to the caller.
        /// </remarks>
        /// <param name="request">The request to be sent.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The response.</returns>
        /// <exception cref="IssueTrackerException">With kind
        /// <see cref="IssueTrackerErrorKind.Connection"/> if no response was received.</exception>
        UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken = default);
    }
}
