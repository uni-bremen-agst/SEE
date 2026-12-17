namespace SEE.Issues
{
    /// <summary>
    /// Selects which issues <see cref="IIssueTracker.GetIssuesAsync"/> retrieves,
    /// based on their <see cref="IssueState"/>.
    /// </summary>
    public enum IssueStateFilter
    {
        /// <summary>
        /// Only issues in state <see cref="IssueState.Open"/>.
        /// </summary>
        Open,

        /// <summary>
        /// Only issues in state <see cref="IssueState.Closed"/>.
        /// </summary>
        Closed,

        /// <summary>
        /// All issues regardless of their state.
        /// </summary>
        All
    }
}
