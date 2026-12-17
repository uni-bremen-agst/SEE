using System;

namespace SEE.Issues
{
    /// <summary>
    /// The credentials for accessing an issue tracker.
    /// </summary>
    /// <remarks>
    /// Credentials are personal and must never be stored in a city's configuration
    /// file, which is shared along with the project. Currently, they are read from
    /// environment variables (see <see cref="FromEnvironment"/>).
    /// TODO(#1107): Let users enter their credentials in SEE and store them in a
    /// per-user file outside of the project. UserSettings.cfg is not suitable,
    /// because it is copied into player builds.
    /// </remarks>
    public class IssueTrackerCredentials
    {
        /// <summary>
        /// The environment variable holding the access token for GitHub.
        /// </summary>
        public const string GitHubTokenVariable = "SEE_GITHUB_TOKEN";

        /// <summary>
        /// The environment variable holding the access token for GitLab.
        /// </summary>
        public const string GitLabTokenVariable = "SEE_GITLAB_TOKEN";

        /// <summary>
        /// The environment variable holding the e-mail address of the Atlassian account for Jira.
        /// </summary>
        public const string JiraUserVariable = "SEE_JIRA_USER";

        /// <summary>
        /// The environment variable holding the API token of the Atlassian account for Jira.
        /// </summary>
        public const string JiraTokenVariable = "SEE_JIRA_TOKEN";

        /// <summary>
        /// Credentials for anonymous access.
        /// </summary>
        public static readonly IssueTrackerCredentials Anonymous = new(null, null);

        /// <summary>
        /// The user name or e-mail address, if the issue tracker needs one besides the
        /// token (Jira); otherwise null.
        /// </summary>
        public string UserName { get; }

        /// <summary>
        /// The access token, or null for anonymous access.
        /// </summary>
        public string Token { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="userName">The user name or e-mail address, if the issue tracker
        /// needs one besides the token (Jira); otherwise null.</param>
        /// <param name="token">The access token, or null for anonymous access.</param>
        public IssueTrackerCredentials(string userName, string token)
        {
            UserName = string.IsNullOrWhiteSpace(userName) ? null : userName.Trim();
            Token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        }

        /// <summary>
        /// Returns the credentials for an issue tracker of the given <paramref name="kind"/>
        /// as given by the environment variables <see cref="GitHubTokenVariable"/>,
        /// <see cref="GitLabTokenVariable"/>, or <see cref="JiraUserVariable"/> and
        /// <see cref="JiraTokenVariable"/>, respectively. Variables that are not set
        /// yield anonymous access.
        /// </summary>
        /// <param name="kind">The kind of issue tracker.</param>
        /// <param name="getVariable">Returns the value of the environment variable with the
        /// given name, or null if it is not set. If null, the process environment is used.</param>
        /// <returns>The credentials.</returns>
        public static IssueTrackerCredentials FromEnvironment(IssueTrackerKind kind, Func<string, string> getVariable = null)
        {
            getVariable ??= Environment.GetEnvironmentVariable;
            return kind switch
            {
                IssueTrackerKind.GitHub => new IssueTrackerCredentials(null, getVariable(GitHubTokenVariable)),
                IssueTrackerKind.GitLab => new IssueTrackerCredentials(null, getVariable(GitLabTokenVariable)),
                IssueTrackerKind.Jira => new IssueTrackerCredentials(getVariable(JiraUserVariable), getVariable(JiraTokenVariable)),
                _ => Anonymous
            };
        }

        /// <summary>
        /// Returns a description of these credentials that does not reveal the token.
        /// </summary>
        /// <returns>A description of these credentials.</returns>
        public override string ToString()
        {
            return Token == null ? "anonymous" : $"token{(UserName == null ? string.Empty : " of " + UserName)}";
        }
    }
}
