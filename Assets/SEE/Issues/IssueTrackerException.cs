using System;

namespace SEE.Issues
{
    /// <summary>
    /// Thrown by an <see cref="IIssueTracker"/> if an operation fails.
    /// </summary>
    public class IssueTrackerException : Exception
    {
        /// <summary>
        /// The kind of failure.
        /// </summary>
        public IssueTrackerErrorKind Kind { get; }

        /// <summary>
        /// The HTTP status code of the failed request, or 0 if no response was received.
        /// </summary>
        public long StatusCode { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="kind">The kind of failure.</param>
        /// <param name="message">A description of the failure that can be shown to the user.</param>
        /// <param name="statusCode">The HTTP status code of the failed request, or 0 if
        /// no response was received.</param>
        /// <param name="innerException">The exception that caused the failure, if any.</param>
        public IssueTrackerException(IssueTrackerErrorKind kind, string message, long statusCode = 0,
                                     Exception innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
            StatusCode = statusCode;
        }

        /// <summary>
        /// Returns an exception describing the unsuccessful <paramref name="response"/>.
        /// The kind of failure is derived from the HTTP status code.
        /// </summary>
        /// <param name="response">An unsuccessful response.</param>
        /// <param name="trackerName">The name of the issue tracker, used in the message.</param>
        /// <param name="detail">A message from the issue tracker explaining the failure;
        /// may be null.</param>
        /// <returns>The exception describing the failure.</returns>
        public static IssueTrackerException FromResponse(HttpResponse response, string trackerName, string detail)
        {
            IssueTrackerErrorKind kind = response.StatusCode switch
            {
                401 => IssueTrackerErrorKind.Authentication,
                403 => IssueTrackerErrorKind.Authorization,
                404 or 410 => IssueTrackerErrorKind.NotFound,
                429 => IssueTrackerErrorKind.RateLimit,
                >= 500 => IssueTrackerErrorKind.Server,
                _ => IssueTrackerErrorKind.InvalidRequest
            };
            string message = $"{trackerName} responded with status {response.StatusCode}";
            if (!string.IsNullOrWhiteSpace(detail))
            {
                message += $": {detail}";
            }
            return new IssueTrackerException(kind, message, response.StatusCode);
        }
    }
}
