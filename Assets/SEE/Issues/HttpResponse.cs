using System;
using System.Collections.Generic;

namespace SEE.Issues
{
    /// <summary>
    /// The response to an <see cref="HttpRequest"/> as received by an <see cref="IHttpTransport"/>.
    /// </summary>
    public class HttpResponse
    {
        /// <summary>
        /// The HTTP status code.
        /// </summary>
        public long StatusCode { get; }

        /// <summary>
        /// The response body decoded as UTF-8. Empty, but never null, if there is no body.
        /// </summary>
        public string Body { get; }

        /// <summary>
        /// The response headers. Header names are compared case-insensitively.
        /// </summary>
        private readonly IDictionary<string, string> headers;

        /// <summary>
        /// Whether <see cref="StatusCode"/> indicates success (2xx).
        /// </summary>
        public bool IsSuccess => StatusCode is >= 200 and < 300;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="statusCode">The HTTP status code.</param>
        /// <param name="body">The response body; null is treated as empty.</param>
        /// <param name="headers">The response headers; null is treated as no headers.</param>
        public HttpResponse(long statusCode, string body, IDictionary<string, string> headers = null)
        {
            StatusCode = statusCode;
            Body = body ?? string.Empty;
            this.headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (headers != null)
            {
                foreach (KeyValuePair<string, string> header in headers)
                {
                    this.headers[header.Key] = header.Value;
                }
            }
        }

        /// <summary>
        /// Returns the value of the response header with the given <paramref name="name"/>,
        /// or null if there is no such header. The name is compared case-insensitively.
        /// </summary>
        /// <param name="name">The name of the header.</param>
        /// <returns>The value of the header or null.</returns>
        public string GetHeader(string name)
        {
            return headers.TryGetValue(name, out string value) ? value : null;
        }
    }
}
