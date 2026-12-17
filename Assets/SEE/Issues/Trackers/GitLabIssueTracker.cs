using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Access to the issues of one GitLab project via the GitLab REST API (version 4).
    /// Works with gitlab.com and with self-managed GitLab instances.
    /// </summary>
    /// <remarks>
    /// See https://docs.gitlab.com/api/issues/ for the API.
    /// </remarks>
    public class GitLabIssueTracker : IIssueTracker
    {
        /// <summary>
        /// The address of gitlab.com.
        /// </summary>
        public const string DefaultServerUrl = "https://gitlab.com";

        /// <summary>
        /// The name of this issue tracker as used in messages.
        /// </summary>
        private const string trackerName = "GitLab";

        /// <summary>
        /// The number of items requested per page. 100 is the maximum GitLab allows.
        /// </summary>
        private const int pageSize = 100;

        /// <summary>
        /// The maximal number of pages retrieved for one list. Guards against
        /// pagination that never ends.
        /// </summary>
        private const int maxPages = 1000;

        /// <summary>
        /// The project: either its path with namespace (e.g., "gitlab-org/gitlab-runner")
        /// or its numeric ID.
        /// </summary>
        public string Project { get; }

        /// <summary>
        /// The base URL of the REST API, i.e., the server address followed by "/api/v4".
        /// </summary>
        public string ApiBaseUrl { get; }

        /// <summary>
        /// The personal, project, or group access token used for authentication, or
        /// null or empty if requests are sent anonymously.
        /// </summary>
        private readonly string token;

        /// <summary>
        /// Sends the HTTP requests.
        /// </summary>
        private readonly IHttpTransport transport;

        /// <summary>
        /// The URL of the project in the REST API.
        /// </summary>
        private string ProjectUrl => $"{ApiBaseUrl}/projects/{Uri.EscapeDataString(Project)}";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="project">The project: either its path with namespace
        /// (e.g., "gitlab-org/gitlab-runner") or its numeric ID.</param>
        /// <param name="token">An access token, or null or empty for anonymous access.
        /// Anonymous access is limited to public projects, does not include comments,
        /// and does not allow creating issues.</param>
        /// <param name="transport">Sends the HTTP requests.</param>
        /// <param name="serverUrl">The address of the GitLab server, e.g., "https://gitlab.com".</param>
        /// <exception cref="ArgumentException">If <paramref name="project"/> is empty or
        /// <paramref name="serverUrl"/> is not an absolute HTTP(S) URL.</exception>
        /// <exception cref="ArgumentNullException">If <paramref name="transport"/> is null.</exception>
        public GitLabIssueTracker(string project, string token, IHttpTransport transport,
                                  string serverUrl = DefaultServerUrl)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                throw new ArgumentException("The project must not be empty.", nameof(project));
            }
            Project = project.Trim().Trim('/');
            ApiBaseUrl = ApiUrl.Normalize(serverUrl, nameof(serverUrl)) + "/api/v4";
            this.token = token;
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Retrieves all issues of the project that satisfy <paramref name="stateFilter"/>.
        /// </summary>
        /// <param name="stateFilter">Selects the issues by their state.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The retrieved issues.</returns>
        /// <exception cref="IssueTrackerException">If the issues could not be retrieved.</exception>
        public async UniTask<IList<Issue>> GetIssuesAsync(IssueStateFilter stateFilter,
                                                          CancellationToken cancellationToken = default)
        {
            string state = stateFilter switch
            {
                IssueStateFilter.Open => "opened",
                IssueStateFilter.Closed => "closed",
                IssueStateFilter.All => "all",
                _ => throw new ArgumentOutOfRangeException(nameof(stateFilter), stateFilter, null)
            };
            string url = $"{ProjectUrl}/issues?state={state}&per_page={pageSize}";

            return (await GetAllPagesAsync(url, cancellationToken)).Select(ParseIssue).ToList();
        }

        /// <summary>
        /// Retrieves the comments on <paramref name="issue"/> in chronological order.
        /// Notes generated by GitLab itself (e.g., "added label") are excluded.
        /// </summary>
        /// <param name="issue">The issue whose comments are to be retrieved. Its
        /// <see cref="Issue.Id"/> must be a GitLab issue IID.</param>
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
            string url = $"{ProjectUrl}/issues/{Uri.EscapeDataString(issue.Id)}/notes"
                + $"?sort=asc&order_by=created_at&per_page={pageSize}";

            return (await GetAllPagesAsync(url, cancellationToken))
                   .Where(note => !IsSystemNote(note))
                   .Select(ParseComment)
                   .ToList();
        }

        /// <summary>
        /// Creates a new issue in the project.
        /// </summary>
        /// <remarks>
        /// GitLab assigns issues by user ID, hence the user names in
        /// <see cref="NewIssue.Assignees"/> are looked up first.
        /// </remarks>
        /// <param name="newIssue">The data of the issue to be created.</param>
        /// <param name="cancellationToken">Token to cancel the creation.</param>
        /// <returns>The created issue as stored by GitLab.</returns>
        /// <exception cref="ArgumentNullException">If <paramref name="newIssue"/> is null.</exception>
        /// <exception cref="ArgumentException">If <paramref name="newIssue"/> has no title.</exception>
        /// <exception cref="IssueTrackerException">If an assignee is unknown or the
        /// issue could not be created.</exception>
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

            JObject payload = new()
            {
                ["title"] = newIssue.Title,
                ["description"] = newIssue.Body ?? string.Empty
            };
            if (newIssue.Labels is { Count: > 0 })
            {
                payload["labels"] = string.Join(",", newIssue.Labels);
            }
            if (newIssue.Assignees is { Count: > 0 })
            {
                JArray assigneeIds = new();
                foreach (string userName in newIssue.Assignees)
                {
                    assigneeIds.Add(await GetUserIdAsync(userName, cancellationToken));
                }
                payload["assignee_ids"] = assigneeIds;
            }

            HttpRequest request = new("POST", $"{ProjectUrl}/issues", payload.ToString(Formatting.None));
            HttpResponse response = await SendAsync(request, cancellationToken);
            return ParseIssue(IssueJson.ParseObject(response.Body, trackerName));
        }

        /// <summary>
        /// Returns the ID of the GitLab user with the given <paramref name="userName"/>.
        /// </summary>
        /// <param name="userName">The user name (without leading "@").</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The ID of the user.</returns>
        /// <exception cref="IssueTrackerException">If there is no such user or the
        /// user could not be looked up.</exception>
        private async UniTask<long> GetUserIdAsync(string userName, CancellationToken cancellationToken)
        {
            string name = userName.Trim().TrimStart('@');
            HttpResponse response = await SendAsync(new HttpRequest("GET", $"{ApiBaseUrl}/users?username={Uri.EscapeDataString(name)}"),
                                                    cancellationToken);
            JArray users = IssueJson.ParseArray(response.Body, trackerName);
            if (users.Count == 0 || users[0] is not JObject user)
            {
                throw new IssueTrackerException(IssueTrackerErrorKind.InvalidRequest,
                                                $"There is no {trackerName} user named '{name}'.");
            }
            string id = IssueJson.GetString(user, "id");
            if (!long.TryParse(id, out long result))
            {
                throw IssueJson.Invalid(trackerName, $"the ID of user '{name}' is not a number: '{id}'");
            }
            return result;
        }

        /// <summary>
        /// Retrieves a paginated list starting at <paramref name="firstPageUrl"/>,
        /// following the "next" links GitLab sends in the Link header.
        /// </summary>
        /// <param name="firstPageUrl">The URL of the first page.</param>
        /// <param name="cancellationToken">Token to cancel the retrieval.</param>
        /// <returns>The items of all pages.</returns>
        /// <exception cref="IssueTrackerException">If a page could not be retrieved,
        /// is not a JSON array of objects, or links to a URL outside of the API.</exception>
        private async UniTask<IList<JObject>> GetAllPagesAsync(string firstPageUrl, CancellationToken cancellationToken)
        {
            List<JObject> items = new();
            string url = firstPageUrl;
            for (int page = 1; url != null; page++)
            {
                if (page > maxPages)
                {
                    throw IssueJson.Invalid(trackerName, $"the list has more than {maxPages} pages");
                }
                cancellationToken.ThrowIfCancellationRequested();

                HttpResponse response = await SendAsync(new HttpRequest("GET", url), cancellationToken);
                foreach (JToken item in IssueJson.ParseArray(response.Body, trackerName))
                {
                    items.Add(item as JObject ?? throw IssueJson.Invalid(trackerName, "a list item is not an object"));
                }

                url = LinkHeader.GetNextUrl(response.GetHeader("Link"));
                // The token is sent along with each request, hence we must not follow
                // links that lead elsewhere.
                if (url != null && !ApiUrl.IsBelow(url, ApiBaseUrl))
                {
                    throw IssueJson.Invalid(trackerName, $"the next page is outside of the API: {url}");
                }
            }
            return items;
        }

        /// <summary>
        /// Adds the headers GitLab expects to <paramref name="request"/>, sends it, and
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
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers["PRIVATE-TOKEN"] = token;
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
        /// GitLab explains failures in the property "message", which is a string or,
        /// for rejected attributes, an object mapping attributes onto messages, or in
        /// the property "error".
        /// </remarks>
        /// <param name="response">An unsuccessful response.</param>
        /// <returns>The exception describing the failure.</returns>
        internal static IssueTrackerException ToException(HttpResponse response)
        {
            string detail = null;
            try
            {
                JObject body = IssueJson.ParseObject(response.Body, trackerName);
                JToken message = body["message"] ?? body["error"];
                detail = message switch
                {
                    null => null,
                    JValue value => value.ToString(),
                    JObject messages => string.Join("; ", messages.Properties()
                                                                  .Select(p => $"{p.Name} {FlattenMessages(p.Value)}")),
                    _ => FlattenMessages(message)
                };
            }
            catch (IssueTrackerException)
            {
                // The body is not the usual error object; report the status code only.
            }
            return IssueTrackerException.FromResponse(response, trackerName, detail);
        }

        /// <summary>
        /// Returns the messages in <paramref name="messages"/>, which may be a single
        /// message or an array of messages, separated by commas.
        /// </summary>
        /// <param name="messages">A message or an array of messages.</param>
        /// <returns>The messages as one string.</returns>
        private static string FlattenMessages(JToken messages)
        {
            return messages is JArray array
                ? string.Join(", ", array.Select(m => m.ToString()))
                : messages.ToString();
        }

        /// <summary>
        /// Converts the JSON representation of a GitLab issue into an <see cref="Issue"/>.
        /// </summary>
        /// <param name="json">The issue as returned by the GitLab API.</param>
        /// <returns>The corresponding issue.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static Issue ParseIssue(JObject json)
        {
            string iid = IssueJson.GetString(json, "iid");
            JObject references = IssueJson.GetOptionalObject(json, "references");
            Issue issue = new()
            {
                Id = iid,
                Key = (references == null ? null : IssueJson.GetOptionalString(references, "short")) ?? $"#{iid}",
                Title = IssueJson.GetString(json, "title"),
                Body = IssueJson.GetOptionalString(json, "description") ?? string.Empty,
                State = IssueJson.GetString(json, "state") == "closed" ? IssueState.Closed : IssueState.Open,
                Author = GetUserName(IssueJson.GetOptionalObject(json, "author")),
                WebUrl = IssueJson.GetOptionalString(json, "web_url"),
                CreatedAt = IssueJson.GetDate(json, "created_at"),
                UpdatedAt = IssueJson.GetDate(json, "updated_at"),
                ClosedAt = IssueJson.GetOptionalDate(json, "closed_at"),
                CommentCount = IssueJson.GetInt(json, "user_notes_count")
            };
            foreach (JToken label in IssueJson.GetArray(json, "labels"))
            {
                // Labels are names, or objects if the request asked for label details.
                string name = label switch
                {
                    JObject labelObject => IssueJson.GetOptionalString(labelObject, "name"),
                    JValue { Type: JTokenType.String } labelName => (string)labelName,
                    _ => throw IssueJson.Invalid(trackerName, "a label is neither an object nor a string")
                };
                if (!string.IsNullOrEmpty(name))
                {
                    issue.Labels.Add(name);
                }
            }
            foreach (JToken assignee in IssueJson.GetArray(json, "assignees"))
            {
                string userName = GetUserName(assignee as JObject);
                if (userName != null)
                {
                    issue.Assignees.Add(userName);
                }
            }
            return issue;
        }

        /// <summary>
        /// Converts the JSON representation of a GitLab note into an <see cref="IssueComment"/>.
        /// </summary>
        /// <param name="json">The note as returned by the GitLab API.</param>
        /// <returns>The corresponding comment.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static IssueComment ParseComment(JObject json)
        {
            return new IssueComment
            {
                Author = GetUserName(IssueJson.GetOptionalObject(json, "author")),
                Body = IssueJson.GetOptionalString(json, "body") ?? string.Empty,
                CreatedAt = IssueJson.GetDate(json, "created_at")
            };
        }

        /// <summary>
        /// Whether <paramref name="note"/> was generated by GitLab itself to record a
        /// change of the issue (e.g., "added label") rather than written by a user.
        /// </summary>
        /// <param name="note">The note as returned by the GitLab API.</param>
        /// <returns>True for a system note.</returns>
        private static bool IsSystemNote(JObject note)
        {
            return note["system"] is JValue { Type: JTokenType.Boolean } system && (bool)system;
        }

        /// <summary>
        /// Returns the user name of a GitLab user object, or null if
        /// <paramref name="user"/> is null or has no user name.
        /// </summary>
        /// <param name="user">The user object; may be null.</param>
        /// <returns>The user name or null.</returns>
        private static string GetUserName(JObject user)
        {
            return user == null ? null : IssueJson.GetOptionalString(user, "username");
        }
    }
}
