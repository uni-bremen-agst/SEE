using System;
using System.Collections.Generic;

namespace SEE.Issues
{
    /// <summary>
    /// An HTTP request to be sent by an <see cref="IHttpTransport"/>.
    /// </summary>
    public class HttpRequest
    {
        /// <summary>
        /// The HTTP method, e.g., "GET" or "POST".
        /// </summary>
        public string Method { get; }

        /// <summary>
        /// The absolute URL to which the request is sent.
        /// </summary>
        public string Url { get; }

        /// <summary>
        /// The request headers. Header names are compared case-insensitively.
        /// </summary>
        public IDictionary<string, string> Headers { get; }
            = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The request body, or null if the request has none.
        /// It is sent UTF-8-encoded.
        /// </summary>
        public string Body { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="method">The HTTP method, e.g., "GET" or "POST".</param>
        /// <param name="url">The absolute URL to which the request is sent.</param>
        /// <param name="body">The request body, or null if the request has none.</param>
        /// <exception cref="ArgumentException">If <paramref name="method"/> or
        /// <paramref name="url"/> is null or empty.</exception>
        public HttpRequest(string method, string url, string body = null)
        {
            if (string.IsNullOrEmpty(method))
            {
                throw new ArgumentException("The HTTP method must not be empty.", nameof(method));
            }
            if (string.IsNullOrEmpty(url))
            {
                throw new ArgumentException("The URL must not be empty.", nameof(url));
            }
            Method = method;
            Url = url;
            Body = body;
        }
    }
}
