using System;
using System.Collections.Generic;
using SEE.Graphs.Config;
using SEE.Issues.Trackers;
using SEE.VCS;
using Sirenix.OdinInspector;
using UnityEngine;

namespace SEE.Issues
{
    /// <summary>
    /// Which issue tracker holds the issues of the project a code city shows, and
    /// which project there.
    /// </summary>
    /// <remarks>
    /// These settings are stored in the city's configuration file. They deliberately
    /// contain no credentials; see <see cref="IssueTrackerCredentials"/>.
    /// </remarks>
    [Serializable]
    [HideReferenceObjectPicker]
    public class IssueTrackerSettings : IPersistentConfigItem
    {
        /// <summary>
        /// The kind of issue tracker. <see cref="IssueTrackerKind.None"/> disables issues.
        /// </summary>
        [Tooltip("The kind of issue tracker. None disables issues for this city.")]
        public IssueTrackerKind Kind = IssueTrackerKind.None;

        /// <summary>
        /// The web address of the issue tracker's server, e.g., "https://gitlab.example.org"
        /// or "https://example.atlassian.net". If empty, github.com or gitlab.com is used;
        /// for Jira, it must be given.
        /// </summary>
        [Tooltip("Web address of the server, e.g., https://gitlab.example.org or https://example.atlassian.net. "
            + "Leave empty for github.com or gitlab.com.")]
        public string ServerUrl = string.Empty;

        /// <summary>
        /// The project in the issue tracker: "owner/repository" on GitHub,
        /// "group/project" (or the numeric project ID) on GitLab, the project key on Jira.
        /// </summary>
        [Tooltip("The project: owner/repository on GitHub, group/project on GitLab, the project key on Jira.")]
        public string Project = string.Empty;

        /// <summary>
        /// The issue type of new issues on Jira, e.g., "Task" or "Bug". Ignored by
        /// other issue trackers.
        /// </summary>
        [Tooltip("The issue type of new issues on Jira, e.g., Task or Bug. Ignored by other issue trackers.")]
        public string JiraIssueType = JiraIssueTracker.DefaultIssueType;

        /// <summary>
        /// Whether issues are linked to the nodes whose file or name is mentioned in the
        /// issue (see <see cref="MentionLinkStrategy"/>).
        /// </summary>
        [Tooltip("Whether issues are linked to the nodes whose file or name they mention.")]
        public bool LinkMentions = true;

        /// <summary>
        /// Whether issues are linked to the files changed by commits that refer to the
        /// issue (see <see cref="CommitLinkStrategy"/>).
        /// </summary>
        [Tooltip("Whether issues are linked to the files changed by commits whose message refers to the issue. "
            + "Requires a Git repository.")]
        public bool LinkCommits = false;

        /// <summary>
        /// The address of github.com.
        /// </summary>
        private const string gitHubServerUrl = "https://github.com";

        /// <summary>
        /// Whether an issue tracker is selected.
        /// </summary>
        public bool IsEnabled => Kind != IssueTrackerKind.None;

        /// <summary>
        /// Returns an issue tracker as described by these settings, using the
        /// credentials from the environment (see <see cref="IssueTrackerCredentials.FromEnvironment"/>)
        /// and sending its requests via <see cref="UnityWebRequestTransport"/>.
        /// </summary>
        /// <returns>The issue tracker.</returns>
        /// <exception cref="InvalidOperationException">If <see cref="Kind"/> is
        /// <see cref="IssueTrackerKind.None"/>.</exception>
        /// <exception cref="ArgumentException">If the settings are incomplete or invalid;
        /// the message can be shown to the user.</exception>
        public IIssueTracker CreateTracker()
        {
            return CreateTracker(IssueTrackerCredentials.FromEnvironment(Kind), new UnityWebRequestTransport());
        }

        /// <summary>
        /// Returns an issue tracker as described by these settings.
        /// </summary>
        /// <param name="credentials">The credentials for accessing the issue tracker.</param>
        /// <param name="transport">Sends the HTTP requests.</param>
        /// <returns>The issue tracker.</returns>
        /// <exception cref="InvalidOperationException">If <see cref="Kind"/> is
        /// <see cref="IssueTrackerKind.None"/>.</exception>
        /// <exception cref="ArgumentException">If the settings are incomplete or invalid;
        /// the message can be shown to the user.</exception>
        /// <exception cref="ArgumentNullException">If <paramref name="credentials"/> or
        /// <paramref name="transport"/> is null.</exception>
        public IIssueTracker CreateTracker(IssueTrackerCredentials credentials, IHttpTransport transport)
        {
            if (credentials == null)
            {
                throw new ArgumentNullException(nameof(credentials));
            }
            string serverUrl = ServerUrl?.Trim() ?? string.Empty;
            string project = Project?.Trim() ?? string.Empty;
            if (Kind != IssueTrackerKind.None && project.Length == 0)
            {
                throw new ArgumentException($"No {Kind} project is given in the issue tracker settings.");
            }
            switch (Kind)
            {
                case IssueTrackerKind.GitHub:
                    string[] parts = project.Split('/');
                    if (parts.Length != 2 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0)
                    {
                        throw new ArgumentException($"A GitHub project must be given as owner/repository, not '{project}'.");
                    }
                    return new GitHubIssueTracker(parts[0], parts[1], credentials.Token, transport,
                                                  GitHubApiBaseUrl(serverUrl));
                case IssueTrackerKind.GitLab:
                    return new GitLabIssueTracker(project, credentials.Token, transport,
                                                  GitLabServerUrl(serverUrl));
                case IssueTrackerKind.Jira:
                    if (serverUrl.Length == 0)
                    {
                        throw new ArgumentException("The address of the Jira site (e.g., https://example.atlassian.net) "
                                                    + "is missing in the issue tracker settings.");
                    }
                    return new JiraIssueTracker(serverUrl, project, credentials.UserName, credentials.Token, transport,
                                                string.IsNullOrWhiteSpace(JiraIssueType) ? JiraIssueTracker.DefaultIssueType : JiraIssueType);
                default:
                    throw new InvalidOperationException("No issue tracker is selected.");
            }
        }

        /// <summary>
        /// Returns the strategies for linking issues to nodes selected by these settings.
        /// </summary>
        /// <param name="repository">The repository of the project shown by the city, or null
        /// if there is none. In that case, <see cref="LinkCommits"/> has no effect.</param>
        /// <returns>The selected strategies; may be empty.</returns>
        public IList<IIssueLinkStrategy> CreateLinkStrategies(GitRepository repository)
        {
            List<IIssueLinkStrategy> result = new();
            if (LinkMentions)
            {
                result.Add(new MentionLinkStrategy());
            }
            if (LinkCommits && repository != null)
            {
                result.Add(new CommitLinkStrategy(repository));
            }
            return result;
        }

        /// <summary>
        /// Returns the base URL of the GitHub REST API for the GitHub server at
        /// <paramref name="serverUrl"/>: https://api.github.com for github.com, and
        /// SERVER/api/v3 for GitHub Enterprise Server.
        /// </summary>
        /// <param name="serverUrl">The web address of the server; empty for github.com.</param>
        /// <returns>The base URL of the API.</returns>
        /// <exception cref="ArgumentException">If <paramref name="serverUrl"/> is not an
        /// absolute HTTP(S) URL.</exception>
        private static string GitHubApiBaseUrl(string serverUrl)
        {
            string url = ApiUrl.Normalize(serverUrl.Length == 0 ? gitHubServerUrl : serverUrl, nameof(ServerUrl));
            string host = new Uri(url).Host.ToLowerInvariant();
            if (host is "github.com" or "www.github.com" or "api.github.com")
            {
                return GitHubIssueTracker.DefaultApiBaseUrl;
            }
            return url.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase) ? url : url + "/api/v3";
        }

        /// <summary>
        /// Returns the address of the GitLab server given as <paramref name="serverUrl"/>,
        /// gitlab.com if it is empty. A trailing API path ("/api/v4") is removed.
        /// </summary>
        /// <param name="serverUrl">The web address of the server; empty for gitlab.com.</param>
        /// <returns>The address of the server.</returns>
        /// <exception cref="ArgumentException">If <paramref name="serverUrl"/> is not an
        /// absolute HTTP(S) URL.</exception>
        private static string GitLabServerUrl(string serverUrl)
        {
            string url = ApiUrl.Normalize(serverUrl.Length == 0 ? GitLabIssueTracker.DefaultServerUrl : serverUrl,
                                          nameof(ServerUrl));
            const string apiPath = "/api/v4";
            return url.EndsWith(apiPath, StringComparison.OrdinalIgnoreCase) ? url.Substring(0, url.Length - apiPath.Length) : url;
        }

        #region Configuration I/O

        /// <summary>
        /// Label of <see cref="Kind"/> in the configuration file.
        /// </summary>
        private const string kindLabel = "Kind";

        /// <summary>
        /// Label of <see cref="ServerUrl"/> in the configuration file.
        /// </summary>
        private const string serverUrlLabel = "ServerUrl";

        /// <summary>
        /// Label of <see cref="Project"/> in the configuration file.
        /// </summary>
        private const string projectLabel = "Project";

        /// <summary>
        /// Label of <see cref="JiraIssueType"/> in the configuration file.
        /// </summary>
        private const string jiraIssueTypeLabel = "JiraIssueType";

        /// <summary>
        /// Label of <see cref="LinkMentions"/> in the configuration file.
        /// </summary>
        private const string linkMentionsLabel = "LinkMentions";

        /// <summary>
        /// Label of <see cref="LinkCommits"/> in the configuration file.
        /// </summary>
        private const string linkCommitsLabel = "LinkCommits";

        /// <summary>
        /// Saves the settings in the configuration file using <paramref name="writer"/>
        /// under the given <paramref name="label"/>.
        /// </summary>
        /// <param name="writer">Writer to be used to save the settings.</param>
        /// <param name="label">Label under which to save the settings.</param>
        public void Save(ConfigWriter writer, string label = "")
        {
            writer.BeginGroup(label);
            writer.Save(Kind.ToString(), kindLabel);
            writer.Save(ServerUrl ?? string.Empty, serverUrlLabel);
            writer.Save(Project ?? string.Empty, projectLabel);
            writer.Save(JiraIssueType ?? string.Empty, jiraIssueTypeLabel);
            writer.Save(LinkMentions, linkMentionsLabel);
            writer.Save(LinkCommits, linkCommitsLabel);
            writer.EndGroup();
        }

        /// <summary>
        /// Restores the settings from <paramref name="attributes"/> under the key <paramref name="label"/>.
        /// </summary>
        /// <param name="attributes">Dictionary of attributes from which to retrieve the settings.</param>
        /// <param name="label">The label for the settings (a key in <paramref name="attributes"/>).</param>
        /// <returns>True if at least one setting was restored.</returns>
        public bool Restore(Dictionary<string, object> attributes, string label = "")
        {
            Dictionary<string, object> values;
            if (string.IsNullOrEmpty(label))
            {
                values = attributes;
            }
            else if (!attributes.TryGetValue(label, out object dictionary)
                     || (values = dictionary as Dictionary<string, object>) == null)
            {
                return false;
            }

            bool result = ConfigIO.RestoreEnum(values, kindLabel, ref Kind);
            result = ConfigIO.Restore(values, serverUrlLabel, ref ServerUrl) || result;
            result = ConfigIO.Restore(values, projectLabel, ref Project) || result;
            result = ConfigIO.Restore(values, jiraIssueTypeLabel, ref JiraIssueType) || result;
            result = ConfigIO.Restore(values, linkMentionsLabel, ref LinkMentions) || result;
            result = ConfigIO.Restore(values, linkCommitsLabel, ref LinkCommits) || result;
            return result;
        }

        #endregion
    }
}
