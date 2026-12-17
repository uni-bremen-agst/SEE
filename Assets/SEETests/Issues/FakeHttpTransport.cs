using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SEE.Issues
{
    /// <summary>
    /// An <see cref="IHttpTransport"/> for tests that answers requests with
    /// predefined responses instead of sending them over the network.
    /// </summary>
    internal class FakeHttpTransport : IHttpTransport
    {
        /// <summary>
        /// The responses to be returned, keyed by the method and URL of the request
        /// (see <see cref="KeyOf"/>).
        /// </summary>
        private readonly Dictionary<string, HttpResponse> responses = new();

        /// <summary>
        /// The requests received so far, in the order of their arrival.
        /// </summary>
        public IList<HttpRequest> Requests { get; } = new List<HttpRequest>();

        /// <summary>
        /// Registers <paramref name="response"/> as the answer to all requests with
        /// the given <paramref name="method"/> and <paramref name="url"/>.
        /// </summary>
        /// <param name="method">The HTTP method of the request.</param>
        /// <param name="url">The URL of the request.</param>
        /// <param name="response">The response to be returned.</param>
        public void Respond(string method, string url, HttpResponse response)
        {
            responses[KeyOf(method, url)] = response;
        }

        /// <summary>
        /// Records <paramref name="request"/> and returns the response registered for it.
        /// Fails the current test if no response is registered.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">Ignored.</param>
        /// <returns>The registered response.</returns>
        public UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (!responses.TryGetValue(KeyOf(request.Method, request.Url), out HttpResponse response))
            {
                Assert.Fail($"Unexpected request: {request.Method} {request.Url}");
            }
            return UniTask.FromResult(response);
        }

        /// <summary>
        /// Returns the key under which the response to a request with the given
        /// <paramref name="method"/> and <paramref name="url"/> is stored.
        /// </summary>
        /// <param name="method">The HTTP method.</param>
        /// <param name="url">The URL.</param>
        /// <returns>The key.</returns>
        private static string KeyOf(string method, string url)
        {
            return $"{method} {url}";
        }
    }
}
