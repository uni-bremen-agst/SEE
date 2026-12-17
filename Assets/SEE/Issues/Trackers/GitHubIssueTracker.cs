using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Access to the issues of one GitHub repository via the GitHub REST API.
    /// Works with github.com and with GitHub Enterprise Server.
    /// </summary>
    /// <remarks>
    /// See https://docs.github.com/rest/issues for the API.
    /// </remarks>
    public class GitHubIssueTracker : IIssueTracker
    {
        /// <summary>
        /// The base URL of the REST API of github.com. For GitHub Enterprise Server,
        /// it is "https://HOST/api/v3".
        /// </summary>
        public const string DefaultApiBaseUrl = "https://api.github.com";

        /// <summary>
        /// The version of the GitHub REST API this class was written for.
        /// </summary>
        public const string ApiVersion = "2026-03-10";

        /// <summary>
        /// The name of this issue tracker as used in messages.
        /// </summary>
        private const string trackerName = "GitHub";

        /// <summary>
        /// The number of items requested per page. 100 is the maximum GitHub allows.
        /// </summary>
        private const int pageSize = 100;

        /// <summary>
        /// The maximal number of pages retrieved for one list. Guards against
        /// pagination that never ends.
        /// </summary>
        private const int maxPages = 1000;

        /// <summary>
        /// The owner (user or organization) of the repository.
        /// </summary>
        public string Owner { get; }

        /// <summary>
        /// The name of the repository.
        /// </summary>
        public string Repository { get; }

        /// <summary>
        /// The base URL of the REST API without a trailing slash.
        /// </summary>
        public string ApiBaseUrl { get; }

        /// <summary>
        /// The personal access token used for authentication, or null or empty if
        /// requests are sent anonymously.
        /// </summary>
        private readonly string token;

        /// <summary>
        /// Sends the HTTP requests.
        /// </summary>
        private readonly IHttpTransport transport;

        /// <summary>
        /// <see cref="ApiBaseUrl"/> as a URI.
        /// </summary>
        private readonly Uri apiBaseUri;

        /// <summary>
        /// The URL of the repository in the REST API.
        /// </summary>
        private string RepositoryUrl => $"{ApiBaseUrl}/repos/{Uri.EscapeDataString(Owner)}/{Uri.EscapeDataString(Repository)}";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="owner">The owner (user or organization) of the repository.</param>
        /// <param name="repository">The name of the repository.</param>
        /// <param name="token">A personal access token, or null or empty for anonymous access.
        /// Anonymous access is limited to public repositories and a low request rate,
        /// and does not allow creating issues.</param>
        /// <param name="transport">Sends the HTTP requests.</param>
        /// <param name="apiBaseUrl">The base URL of the REST API.</param>
        /// <exception cref="ArgumentException">If <paramref name="owner"/> or
        /// <paramref name="repository"/> is empty, or <paramref name="apiBaseUrl"/>
        /// is not an absolute HTTP(S) URL.</exception>
        /// <exception cref="ArgumentNullException">If <paramref name="transport"/> is null.</exception>
        public GitHubIssueTracker(string owner, string repository, string token, IHttpTransport transport,
                                  string apiBaseUrl = DefaultApiBaseUrl)
        {
            if (string.IsNullOrWhiteSpace(owner))
            {
                throw new ArgumentException("The repository owner must not be empty.", nameof(owner));
            }
            if (string.IsNullOrWhiteSpace(repository))
            {
                throw new ArgumentException("The repository name must not be empty.", nameof(repository));
            }
            if (!Uri.TryCreate(apiBaseUrl?.TrimEnd('/'), UriKind.Absolute, out Uri baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
            {
                throw new ArgumentException($"Not an absolute HTTP(S) URL: '{apiBaseUrl}'.", nameof(apiBaseUrl));
            }
            Owner = owner.Trim();
            Repository = repository.Trim();
            ApiBaseUrl = apiBaseUrl.TrimEnd('/');
            apiBaseUri = baseUri;
            this.token = token;
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Retrieves all issues of the repository that satisfy <paramref name="stateFilter"/>.
        /// Pull requests, which GitHub lists among the issues, are excluded.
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
                IssueStateFilter.Open => "open",
                IssueStateFilter.Closed => "closed",
                IssueStateFilter.All => "all",
                _ => throw new ArgumentOutOfRangeException(nameof(stateFilter), stateFilter, null)
            };
            string url = $"{RepositoryUrl}/issues?state={state}&per_page={pageSize}";

            List<Issue> result = new();
            foreach (JObject item in await GetAllPagesAsync(url, cancellationToken))
            {
                if (item["pull_request"] == null)
                {
                    result.Add(ParseIssue(item));
                }
            }
            return result;
        }

        /// <summary>
        /// Retrieves the comments on <paramref name="issue"/> in chronological order.
        /// </summary>
        /// <param name="issue">The issue whose comments are to be retrieved. Its
        /// <see cref="Issue.Id"/> must be a GitHub issue number.</param>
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
            string url = $"{RepositoryUrl}/issues/{Uri.EscapeDataString(issue.Id)}/comments?per_page={pageSize}";

            List<IssueComment> result = new();
            foreach (JObject item in await GetAllPagesAsync(url, cancellationToken))
            {
                result.Add(ParseComment(item));
            }
            return result;
        }

        /// <summary>
        /// Creates a new issue in the repository.
        /// </summary>
        /// <remarks>
        /// GitHub silently drops labels and assignees if the token lacks push access
        /// to the repository.
        /// </remarks>
        /// <param name="newIssue">The data of the issue to be created.</param>
        /// <param name="cancellationToken">Token to cancel the creation.</param>
        /// <returns>The created issue as stored by GitHub.</returns>
        /// <exception cref="ArgumentNullException">If <paramref name="newIssue"/> is null.</exception>
        /// <exception cref="ArgumentException">If <paramref name="newIssue"/> has no title.</exception>
        /// <exception cref="IssueTrackerException">If the issue could not be created.</exception>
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
                ["body"] = newIssue.Body ?? string.Empty
            };
            if (newIssue.Labels is { Count: > 0 })
            {
                payload["labels"] = new JArray(newIssue.Labels);
            }
            if (newIssue.Assignees is { Count: > 0 })
            {
                payload["assignees"] = new JArray(newIssue.Assignees);
            }

            HttpRequest request = new("POST", $"{RepositoryUrl}/issues", payload.ToString(Formatting.None));
            HttpResponse response = await SendAsync(request, cancellationToken);
            return ParseIssue(IssueJson.ParseObject(response.Body, trackerName));
        }

        /// <summary>
        /// Retrieves a paginated list starting at <paramref name="firstPageUrl"/>,
        /// following the "next" links GitHub sends in the Link header.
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
                if (url != null && !IsApiUrl(url))
                {
                    throw IssueJson.Invalid(trackerName, $"the next page is outside of the API: {url}");
                }
            }
            return items;
        }

        /// <summary>
        /// Whether <paramref name="url"/> refers to the same API as <see cref="ApiBaseUrl"/>,
        /// i.e., has the same scheme, host, and port, and a path below its path.
        /// </summary>
        /// <param name="url">The URL to be checked.</param>
        /// <returns>True if <paramref name="url"/> belongs to the API.</returns>
        private bool IsApiUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri))
            {
                return false;
            }
            string basePath = apiBaseUri.AbsolutePath.TrimEnd('/') + "/";
            return uri.Scheme == apiBaseUri.Scheme
                && string.Equals(uri.Host, apiBaseUri.Host, StringComparison.OrdinalIgnoreCase)
                && uri.Port == apiBaseUri.Port
                && uri.AbsolutePath.StartsWith(basePath, StringComparison.Ordinal);
        }

        /// <summary>
        /// Adds the headers GitHub expects to <paramref name="request"/>, sends it, and
        /// returns the response if it was successful.
        /// </summary>
        /// <param name="request">The request to be sent.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        /// <returns>The successful response.</returns>
        /// <exception cref="IssueTrackerException">If no response was received or the
        /// response indicates a failure.</exception>
        private async UniTask<HttpResponse> SendAsync(HttpRequest request, CancellationToken cancellationToken)
        {
            request.Headers["Accept"] = "application/vnd.github+json";
            request.Headers["X-GitHub-Api-Version"] = ApiVersion;
            request.Headers["User-Agent"] = "SEE";
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers["Authorization"] = $"Bearer {token}";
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
        /// GitHub reports exceeded rate limits with status 403 or 429 and the header
        /// X-RateLimit-Remaining set to 0, or with a Retry-After header for secondary
        /// rate limits. It reports repositories that are not visible with the given
        /// token as not found (404).
        /// </remarks>
        /// <param name="response">An unsuccessful response.</param>
        /// <returns>The exception describing the failure.</returns>
        internal static IssueTrackerException ToException(HttpResponse response)
        {
            string detail = null;
            try
            {
                detail = IssueJson.GetOptionalString(IssueJson.ParseObject(response.Body, trackerName), "message");
            }
            catch (IssueTrackerException)
            {
                // The body is not the usual error object; report the status code only.
            }

            if (response.StatusCode is 403 or 429
                && (response.GetHeader("X-RateLimit-Remaining") == "0" || response.GetHeader("Retry-After") != null))
            {
                return new IssueTrackerException(IssueTrackerErrorKind.RateLimit,
                                                 $"{trackerName} rate limit exceeded. Try again later"
                                                 + " or use an access token, which allows more requests.",
                                                 response.StatusCode);
            }
            return IssueTrackerException.FromResponse(response, trackerName, detail);
        }

        /// <summary>
        /// Converts the JSON representation of a GitHub issue into an <see cref="Issue"/>.
        /// </summary>
        /// <param name="json">The issue as returned by the GitHub API.</param>
        /// <returns>The corresponding issue.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static Issue ParseIssue(JObject json)
        {
            string number = IssueJson.GetString(json, "number");
            Issue issue = new()
            {
                Id = number,
                Key = $"#{number}",
                Title = IssueJson.GetString(json, "title"),
                Body = IssueJson.GetOptionalString(json, "body") ?? string.Empty,
                State = IssueJson.GetString(json, "state") == "closed" ? IssueState.Closed : IssueState.Open,
                Author = GetLogin(IssueJson.GetOptionalObject(json, "user")),
                WebUrl = IssueJson.GetOptionalString(json, "html_url"),
                CreatedAt = IssueJson.GetDate(json, "created_at"),
                UpdatedAt = IssueJson.GetDate(json, "updated_at"),
                ClosedAt = IssueJson.GetOptionalDate(json, "closed_at"),
                CommentCount = IssueJson.GetInt(json, "comments")
            };
            foreach (JToken label in IssueJson.GetArray(json, "labels"))
            {
                // GitHub represents labels as objects, but also accepts plain names.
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
                string login = GetLogin(assignee as JObject);
                if (login != null)
                {
                    issue.Assignees.Add(login);
                }
            }
            return issue;
        }

        /// <summary>
        /// Converts the JSON representation of a GitHub issue comment into an
        /// <see cref="IssueComment"/>.
        /// </summary>
        /// <param name="json">The comment as returned by the GitHub API.</param>
        /// <returns>The corresponding comment.</returns>
        /// <exception cref="IssueTrackerException">If <paramref name="json"/> lacks a
        /// required property or has a property of the wrong type.</exception>
        internal static IssueComment ParseComment(JObject json)
        {
            return new IssueComment
            {
                Author = GetLogin(IssueJson.GetOptionalObject(json, "user")),
                Body = IssueJson.GetOptionalString(json, "body") ?? string.Empty,
                CreatedAt = IssueJson.GetDate(json, "created_at")
            };
        }

        /// <summary>
        /// Returns the login name of a GitHub user object, or null if
        /// <paramref name="user"/> is null or has no login (e.g., a deleted account).
        /// </summary>
        /// <param name="user">The user object; may be null.</param>
        /// <returns>The login name or null.</returns>
        private static string GetLogin(JObject user)
        {
            return user == null ? null : IssueJson.GetOptionalString(user, "login");
        }
    }
}
