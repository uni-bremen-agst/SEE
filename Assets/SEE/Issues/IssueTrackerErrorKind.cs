namespace SEE.Issues
{
    /// <summary>
    /// The kind of failure reported by an <see cref="IssueTrackerException"/>.
    /// Lets callers react to a failure, e.g., by asking the user for a valid token,
    /// without having to know the error codes of a particular issue tracker.
    /// </summary>
    public enum IssueTrackerErrorKind
    {
        /// <summary>
        /// The issue tracker could not be reached (network failure, DNS, TLS, timeout).
        /// </summary>
        Connection,

        /// <summary>
        /// The credentials are missing, invalid, or expired.
        /// </summary>
        Authentication,

        /// <summary>
        /// The credentials are valid, but lack the permission for the operation.
        /// </summary>
        Authorization,

        /// <summary>
        /// The project or issue does not exist, or is not visible with the given credentials.
        /// </summary>
        NotFound,

        /// <summary>
        /// The issue tracker refused the request because too many requests were sent.
        /// </summary>
        RateLimit,

        /// <summary>
        /// The issue tracker rejected the request as invalid, e.g., because of an
        /// unknown assignee.
        /// </summary>
        InvalidRequest,

        /// <summary>
        /// The response of the issue tracker could not be understood.
        /// </summary>
        InvalidResponse,

        /// <summary>
        /// The issue tracker reported an internal error.
        /// </summary>
        Server
    }
}
