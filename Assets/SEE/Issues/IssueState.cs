namespace SEE.Issues
{
    /// <summary>
    /// The state of an <see cref="Issue"/>.
    /// </summary>
    /// <remarks>
    /// Issue trackers differ in how many states they distinguish. Jira, for instance,
    /// allows arbitrary workflows. Each <see cref="IIssueTracker"/> maps the states of
    /// its tracker onto these two.
    /// </remarks>
    public enum IssueState
    {
        /// <summary>
        /// The issue still needs to be worked on.
        /// </summary>
        Open,

        /// <summary>
        /// The issue has been resolved or dismissed.
        /// </summary>
        Closed
    }
}
