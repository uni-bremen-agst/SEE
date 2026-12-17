using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Access to the issues of one Jira Cloud project via the Jira Cloud REST API (version 3).
    /// </summary>
    /// <remarks>
    /// See https://developer.atlassian.com/cloud/jira/platform/rest/v3/ for the API.
    /// Issues are searched with the endpoint /rest/api/3/search/jql, which replaced
    /// /rest/api/3/search; it pages with tokens instead of offsets.
    /// Jira Data Center and Server are not supported.
    /// </remarks>
    public class JiraIssueTracker : IIssueTracker
    {
        /// <summary>
        /// The issue type used for new issues unless another one is given.
        /// </summary>
        public const string DefaultIssueType = "Task";

        /// <summary>
        /// The name of this issue tracker as used in messages.
        /// </summary>
        private const string trackerName = "Jira";

        /// <summary>
        /// The number of items requested per page.
        /// </summary>
        private const int pageSize = 100;

        /// <summary>
        /// The maximal number of pages retrieved for one list. Guards against
        /// pagination that never ends.
        /// </summary>
        private const int maxPages = 1000;

        /// <summary>
        /// The fields of an issue retrieved from Jira, i.e., those needed by <see cref="ParseIssue"/>.
        /// </summary>
        private const string issueFields = "summary,description,status,labels,assignee,reporter,created,updated,resolutiondate";

        /// <summary>
        /// The address of the Jira site, e.g., "https://example.atlassian.net".
        /// </summary>
        public string SiteUrl { get; }

        /// <summary>
        /// The key of the project, e.g., "SEE".
        /// </summary>
        public string ProjectKey { get; }

        /// <summary>
        /// The name of the issue type of new issues, e.g., "Task" or "Bug".
        /// </summary>
        public string IssueType { get; }

        /// <summary>
        /// The value of the Authorization header, or null for anonymous access.
        /// </summary>
        private readonly string authorization;

        /// <summary>
        /// Sends the HTTP requests.
        /// </summary>
        private readonly IHttpTransport transport;

        /// <summary>
        /// The base URL of the REST API.
        /// </summary>
        private string ApiBaseUrl => $"{SiteUrl}/rest/api/3";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="siteUrl">The address of the Jira site, e.g., "https://example.atlassian.net".</param>
        /// <param name="projectKey">The key of the project, e.g., "SEE".</param>
        /// <param name="email">The e-mail address of the Atlassian account, or null or empty
        /// for anonymous access.</param>
        /// <param name="apiToken">An API token of the Atlassian account, or null or empty
        /// for anonymous access. Anonymous access works only if the site allows it and
        /// does not allow creating issues.</param>
        /// <param name="transport">Sends the HTTP requests.</param>
        /// <param name="issueType">The name of the issue type of new issues.</param>
        /// <exception cref="ArgumentException">If <paramref name="siteUrl"/> is not an
        /// absolute HTTP(S) URL, <paramref name="projectKey"/> is not a valid project key,
        /// or <paramref name="issueType"/> is empty.</exception>
        /// <exception cref="ArgumentNullException">If <paramref name="transport"/> is null.</exception>
        public JiraIssueTracker(string siteUrl, string projectKey, string email, string apiToken,
                                IHttpTransport transport, string issueType = DefaultIssueType)
        {
            if (string.IsNullOrWhiteSpace(projectKey) || !projectKey.Trim().All(c => char.IsLetterOrDigit(c) || c == '_'))
            {
                throw new ArgumentException($"Not a valid Jira project key: '{projectKey}'.", nameof(projectKey));
            }
            if (string.IsNullOrWhiteSpace(issueType))
            {
                throw new ArgumentException("The issue type must not be empty.", nameof(issueType));
            }
            SiteUrl = ApiUrl.Normalize(siteUrl, nameof(siteUrl));
            ProjectKey = projectKey.Trim();
            IssueType = issueType.Trim();
            if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(apiToken))
            {
                authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{email}:{apiToken}"));
            }
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Retrieves all issues of the project that satisfy <paramref name="stateFilter"/>,
        /// newest first. Issues whose status belongs to the category "Done" count as closed.
        /// </summary>
        /// <param name="stateFilter">Selects the issues by their state.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The retrieved issues.</returns>
        /// <exception cref="IssueTrackerException">If the issues could not be retrieved.</exception>
        public async UniTask<IList<Issue>> GetIssuesAsync(IssueStateFilter stateFilter,
                                                          CancellationToken cancellationToken = default)
        {
            string condition = stateFilter switch
            {
                IssueStateFilter.Open => " AND statusCategory != Done",
                IssueStateFilter.Closed => " AND statusCategory = Done",
                IssueStateFilter.All => string.Empty,
                _ => throw new ArgumentOutOfRangeException(nameof(stateFilter), stateFilter, null)
            };
            string jql = $"project = \"{ProjectKey}\"{condition} ORDER BY created DESC";
            string firstPageUrl = $"{ApiBaseUrl}/search/jql?jql={Uri.EscapeDataString(jql)}"
                + $"&fields={issueFields}&maxResults={pageSize}";

            List<Issue> result = new();
            string url = firstPageUrl;
            for (int page = 1; url != null; page++)
            {
                if (page > maxPages)
                {
                    throw IssueJson.Invalid(trackerName, $"the list has more than {maxPages} pages");
                }
                cancellationToken.ThrowIfCancellationRequested();

                HttpResponse response = await SendAsync(new HttpRequest("GET", url), cancellationToken);
                JObject body = IssueJson.ParseObject(response.Body, trackerName);
                foreach (JToken issue in IssueJson.GetArray(body, "issues"))
                {
                    result.Add(ParseIssue(issue as JObject ?? throw IssueJson.Invalid(trackerName, "an issue is not an object"),
                                          SiteUrl));
                }

                string nextPageToken = IssueJson.GetOptionalString(body, "nextPageToken");
                bool isLast = IssueJson.GetOptionalString(body, "isLast") == "true";
                url = isLast || string.IsNullOrEmpty(nextPageToken)
                    ? null
                    : $"{firstPageUrl}&nextPageToken={Uri.EscapeDataString(nextPageToken)}";
            }
            return result;
        }

        /// <summary>
        /// Retrieves the comments on <paramref name="issue"/> in chronological order.
        /// </summary>
        /// <param name="issue">The issue whose comments are to be retrieved. Its
        /// <see cref="Issue.Id"/> must be a Jira issue key or ID.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The comments on <paramref name="issue"/>.</returns>
        /// <exception cref="ArgumentNullException">If <paramref name="issue"/> is null.</exception>
        /// <exception cref="IssueTrackerException">If the comments could not be retrieved.</exception>
        public async UniTask<IList<IssueComment>> GetCommentsAsync(Issue issue,
                                                                   CancellationToken cancellationToken = default)
        {
            if (issue == null)
            {
                throw new ArgumentNullException(nameof(issue));
            }

            List<IssueComment> result = new();
            for (int page = 1; ; page++)
            {
                if (page > maxPages)
                {
                    throw IssueJson.Invalid(trackerName, $"the list has more than {maxPages} pages");
                }
                cancellationToken.ThrowIfCancellationRequested();

                string url = $"{ApiBaseUrl}/issue/{Uri.EscapeDataString(issue.Id)}/comment"
                    + $"?startAt={result.Count}&maxResults={pageSize}&orderBy=created";
                HttpResponse response = await SendAsync(new HttpRequest("GET", url), cancellationToken);
                JObject body = IssueJson.ParseObject(response.Body, trackerName);
                JArray comments = IssueJson.GetArray(body, "comments");
                foreach (JToken comment in comments)
                {
                    result.Add(ParseComment(comment as JObject
                                            ?? throw IssueJson.Invalid(trackerName, "a comment is not an object")));
                }
                if (comments.Count == 0 || result.Count >= IssueJson.GetInt(body, "total"))
                {
                    return result;
                }
            }
        }

        /// <summary>
        /// Creates a new issue in the project with the issue type <see cref="IssueType"/>.
        /// </summary>
        /// <remarks>
        /// Jira assigns issues by account ID, hence the assignee is looked up first.
        /// The assignee must be given by display name or e-mail address and must
        /// match exactly one user. Jira labels must not contain spaces.
        /// </remarks>
        /// <param name="newIssue">The data of the issue to be created.</param>
        /// <param name="cancellationToken">Token to cancel the creation.</param>
        /// <returns>The created issue as stored by Jira.</returns>
        /// <exception cref="ArgumentNullException">If <paramref name="newIssue"/> is null.</exception>
        /// <exception cref="ArgumentException">If <paramref name="newIssue"/> has no title
        /// or more than one assignee, which Jira does not support.</exception>
        /// <exception cref="IssueTrackerException">If the assignee is unknown or ambiguous,
        /// or the issue could not be created.</exception>
        public async UniTask<Issue> CreateIssueAsync(NewIssue newIssue, CancellationToken cancellationToken = default)
        {
            if (newIssue == null)
            {
                throw new ArgumentNullException(nameof(newIssue));
            }
            if (string.IsNullOrWhiteSpace(newIssue.Title))
            {
                throw new ArgumentException("The title of a new issue must not be empty.", nameof(newIssue));
            }
            if (newIssue.Assignees is { Count: > 1 })
            {
                throw new ArgumentException("A Jira issue can have only one assignee.", nameof(newIssue));
            }

            JObject fields = new()
            {
                ["project"] = new JObject { ["key"] = ProjectKey },
                ["issuetype"] = new JObject { ["name"] = IssueType },
                ["summary"] = newIssue.Title
            };
            JObject description = AtlassianDocumentFormat.FromText(newIssue.Body);
            if (description != null)
            {
                fields["description"] = description;
            }
            if (newIssue.Labels is { Count: > 0 })
            {
                fields["labels"] = new JArray(newIssue.Labels);
            }
            if (newIssue.Assignees is { Count: 1 })
            {
                fields["assignee"] = new JObject
                {
                    ["accountId"] = await GetAccountIdAsync(newIssue.Assignees[0], cancellationToken)
                };
            }

            JObject payload = new() { ["fields"] = fields };
            HttpResponse created = await SendAsync(new HttpRequest("POST", $"{ApiBaseUrl}/issue",
                                                                   payload.ToString(Formatting.None)),
                                                   cancellationToken);
            // Jira answers with the key of the new issue only; fetch the issue itself.
            string key = IssueJson.GetString(IssueJson.ParseObject(created.Body, trackerName), "key");
            HttpResponse response = await SendAsync(new HttpRequest("GET", $"{ApiBaseUrl}/issue/{Uri.EscapeDataString(key)}"
                                                                            + $"?fields={issueFields}"),
                                                    cancellationToken);
            return ParseIssue(IssueJson.ParseObject(response.Body, trackerName), SiteUrl);
        }

        /// <summary>
        /// Returns the account ID of the Jira user whose display name or e-mail address
        /// is <paramref name="name"/> (compared case-insensitively).
        /// </summary>
        /// <param name="name">The display name or e-mail address of the user.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The account ID.</returns>
        /// <exception cref="IssueTrackerException">If no user or more than one user
        /// matches, or the users could not be searched.</exception>
        private async UniTask<string> GetAccountIdAsync(string name, CancellationToken cancellationToken)
        {
            string wanted = name.Trim();
            HttpResponse response = await SendAsync(new HttpRequest("GET", $"{ApiBaseUrl}/user/search?query={Uri.EscapeDataString(wanted)}"),
                                                    cancellationToken);
            List<JObject> matches = IssueJson.ParseArray(response.Body, trackerName)
                .OfType<JObject>()
                .Where(user => string.Equals(IssueJson.GetOptionalString(user, "displayName"), wanted, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(IssueJson.GetOptionalString(user, "emailAddress"), wanted, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return matches.Count switch
            {
                1 => IssueJson.GetString(matches[0], "accountId"),
                0 => throw new IssueTrackerException(IssueTrackerErrorKind.InvalidRequest,
                                                     $"There is no {trackerName} user named '{wanted}'."),
                _ => throw new IssueTrackerException(IssueTrackerErrorKind.InvalidRequest,
                                                     $"There are several {trackerName} users named '{wanted}'.")
            };
        }

        /// <summary>
        /// Adds the headers Jira expects to <paramref name="request"/>, sends it, and
        /// returns the response if it was successful.
        /// </summary>
        /// <param name="request">The request to be sent.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The successful response.</returns>
        /// <exception cref="IssueTrackerException">If no response was received or the
        /// response indicates a failure.</exception>
        private async UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken)
        {
            request.Headers["Accept"] = "application/json";
            if (authorization != null)
            {
                request.Headers["Authorization"] = authorization;
            }
            if (request.Body != null)
            {
                request.Headers["Content-Type"] = "application/json";
            }

            HttpResponse response = await transport.SendAsync(request, cancellationToken);
            if (!response.IsSuccess)
            {
                throw ToException(response);
            }
            return response;
        }

        /// <summary>
        /// Returns an exception describing the unsuccessful <paramref name="response"/>.
        /// </summary>
        /// <remarks>
        /// Jira explains failures in the properties "errorMessages" (a list of messages)
        /// and "errors" (an object mapping fields onto messages).
        /// </remarks>
        /// <param name="response">An unsuccessful response.</param>
        /// <returns>The exception describing the failure.</returns>
        internal static IssueTrackerException ToException(HttpResponse response)
        {
            string detail = null;
            try
            {
                JObject body = IssueJson.ParseObject(response.Body, trackerName);
                IEnumerable<string> messages = IssueJson.GetArray(body, "errorMessages").Select(m => m.ToString());
                if (IssueJson.GetOptionalObject(body, "errors") is JObject errors)
                {
                    messages = messages.Concat(errors.Properties().Select(p => $"{p.Name}: {p.Value}"));
                }
                detail = string.Join("; ", messages);
            }
            catch (IssueTrackerException)
            {
                // The body is not the usual error object; report the status code only.
            }
            return IssueTrackerException.FromResponse(response, trackerName, detail);
        }

        /// <summary>
        /// Converts the JSON representation of a Jira issue into an <see cref="Issue"/>.
        /// </summary>
        /// <param name="json">The issue as returned by the Jira API.</param>
        /// <param name="siteUrl">The address of the Jira site, used for <see cref="Issue.WebUrl"/>.</param>
        /// <returns>The corresponding issue.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static Issue ParseIssue(JObject json, string siteUrl)
        {
            string key = IssueJson.GetString(json, "key");
            JObject fields = IssueJson.GetOptionalObject(json, "fields")
                ?? throw IssueJson.Invalid(trackerName, $"issue {key} has no fields");
            JObject status = IssueJson.GetOptionalObject(fields, "status");
            JObject category = status == null ? null : IssueJson.GetOptionalObject(status, "statusCategory");
            bool done = category != null && IssueJson.GetOptionalString(category, "key") == "done";

            Issue issue = new()
            {
                Id = key,
                Key = key,
                Title = IssueJson.GetString(fields, "summary"),
                Body = AtlassianDocumentFormat.ToText(fields["description"]),
                State = done ? IssueState.Closed : IssueState.Open,
                Author = GetDisplayName(IssueJson.GetOptionalObject(fields, "reporter")),
                WebUrl = $"{siteUrl}/browse/{key}",
                CreatedAt = IssueJson.GetDate(fields, "created"),
                UpdatedAt = IssueJson.GetDate(fields, "updated"),
                ClosedAt = done ? IssueJson.GetOptionalDate(fields, "resolutiondate") : null,
                CommentCount = null
            };
            foreach (JToken label in IssueJson.GetArray(fields, "labels"))
            {
                issue.Labels.Add(label.ToString());
            }
            string assignee = GetDisplayName(IssueJson.GetOptionalObject(fields, "assignee"));
            if (assignee != null)
            {
                issue.Assignees.Add(assignee);
            }
            return issue;
        }

        /// <summary>
        /// Converts the JSON representation of a Jira comment into an <see cref="IssueComment"/>.
        /// </summary>
        /// <param name="json">The comment as returned by the Jira API.</param>
        /// <returns>The corresponding comment.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static IssueComment ParseComment(JObject json)
        {
            return new IssueComment
            {
                Author = GetDisplayName(IssueJson.GetOptionalObject(json, "author")),
                Body = AtlassianDocumentFormat.ToText(json["body"]),
                CreatedAt = IssueJson.GetDate(json, "created")
            };
        }

        /// <summary>
        /// Returns the display name of a Jira user object, or null if <paramref name="user"/>
        /// is null. Jira Cloud identifies users by account IDs and offers no user names.
        /// </summary>
        /// <param name="user">The user object; may be null.</param>
        /// <returns>The display name or null.</returns>
        private static string GetDisplayName(JObject user)
        {
            return user == null ? null : IssueJson.GetOptionalString(user, "displayName");
        }
    }
}
