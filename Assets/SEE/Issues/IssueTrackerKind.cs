namespace SEE.Issues
{
    /// <summary>
    /// The kinds of issue trackers SEE can retrieve issues from.
    /// </summary>
    public enum IssueTrackerKind
    {
        /// <summary>
        /// No issue tracker; issues are disabled.
        /// </summary>
        None,

        /// <summary>
        /// GitHub (github.com or GitHub Enterprise Server).
        /// </summary>
        GitHub,

        /// <summary>
        /// GitLab (gitlab.com or a self-managed instance).
        /// </summary>
        GitLab,

        /// <summary>
        /// Jira Cloud.
        /// </summary>
        Jira
    }
}
