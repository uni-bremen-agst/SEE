using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Networking;

namespace SEE.Issues
{
    /// <summary>
    /// Sends HTTP requests via Unity's <see cref="UnityWebRequest"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="UnityWebRequest"/> must be used on Unity's main thread, hence
    /// <see cref="SendAsync"/> must be called from there, too.
    /// </remarks>
    public class UnityWebRequestTransport : IHttpTransport
    {
        /// <summary>
        /// The default for <see cref="TimeoutSeconds"/>.
        /// </summary>
        public const int DefaultTimeoutSeconds = 30;

        /// <summary>
        /// The number of seconds after which a request is aborted. 0 means no timeout.
        /// </summary>
        public int TimeoutSeconds { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="timeoutSeconds">The number of seconds after which a request is
        /// aborted; 0 means no timeout.</param>
        /// <exception cref="ArgumentOutOfRangeException">If <paramref name="timeoutSeconds"/>
        /// is negative.</exception>
        public UnityWebRequestTransport(int timeoutSeconds = DefaultTimeoutSeconds)
        {
            if (timeoutSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), "The timeout must not be negative.");
            }
            TimeoutSeconds = timeoutSeconds;
        }

        /// <summary>
        /// Sends <paramref name="request"/> and returns the response.
        /// </summary>
        /// <param name="request">The request to be sent.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The response.</returns>
        /// <exception cref="IssueTrackerException">With kind
        /// <see cref="IssueTrackerErrorKind.Connection"/> if no response was received.</exception>
        public async UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken = default)
        {
            using UnityWebRequest webRequest = new(request.Url, request.Method)
            {
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = TimeoutSeconds
            };
            if (request.Body != null)
            {
                webRequest.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(request.Body));
            }
            foreach (KeyValuePair<string, string> header in request.Headers)
            {
                webRequest.SetRequestHeader(header.Key, header.Value);
            }

            webRequest.SendWebRequest();
            try
            {
                await UniTask.WaitUntil(() => webRequest.isDone, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                webRequest.Abort();
                throw;
            }

            if (webRequest.result is UnityWebRequest.Result.ConnectionError
                                  or UnityWebRequest.Result.DataProcessingError)
            {
                throw new IssueTrackerException(IssueTrackerErrorKind.Connection,
                                                $"Could not reach {request.Url}: {webRequest.error}");
            }
            return new HttpResponse(webRequest.responseCode, webRequest.downloadHandler.text,
                                    webRequest.GetResponseHeaders());
        }
    }
}
