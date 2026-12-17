using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SEE.Utils.Paths;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Tests for <see cref="GitHubIssueTracker"/>.
    /// </summary>
    /// <remarks>
    /// The responses in Data/IssueTrackers/GitHub were recorded from the public SEE
    /// repository on GitHub. No request is sent over the network.
    /// </remarks>
    internal class TestGitHubIssueTracker
    {
        /// <summary>
        /// The URL of the SEE repository in the GitHub REST API.
        /// </summary>
        private const string repositoryUrl = "https://api.github.com/repos/uni-bremen-agst/SEE";

        /// <summary>
        /// The URL of the first page of all issues of the SEE repository.
        /// </summary>
        private const string allIssuesUrl = repositoryUrl + "/issues?state=all&per_page=100";

        /// <summary>
        /// The URL of the second page of all issues of the SEE repository as GitHub
        /// sends it in the Link header of the first page.
        /// </summary>
        private const string secondPageUrl = "https://api.github.com/repositories/202318786/issues?state=all&per_page=100&page=2";

        /// <summary>
        /// Answers the requests of the tracker under test.
        /// </summary>
        private FakeHttpTransport transport;

        [SetUp]
        public void SetUp()
        {
            transport = new FakeHttpTransport();
        }

        #region Retrieving issues

        [Test]
        public async Task TestGetIssuesFollowsPaginationAndSkipsPullRequestsAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok(Fixture("issues-page1.json"), NextLink(secondPageUrl)));
            transport.Respond("GET", secondPageUrl, Ok(Fixture("issues-page2.json")));

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            // #1105 on the first page is a pull request.
            CollectionAssert.AreEqual(new[] { "#1107", "#1106", "#1097", "#1044" }, issues.Select(i => i.Key));
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public async Task TestIssueFieldsAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok(Fixture("issues-page1.json"), NextLink(secondPageUrl)));
            transport.Respond("GET", secondPageUrl, Ok(Fixture("issues-page2.json")));

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            Issue open = issues.Single(i => i.Id == "1107");
            Assert.AreEqual("#1107", open.Key);
            Assert.AreEqual("Issue tracker integration", open.Title);
            StringAssert.StartsWith("## Issue tracker integration", open.Body);
            Assert.AreEqual(IssueState.Open, open.State);
            CollectionAssert.AreEqual(new[] { "enhancement" }, open.Labels);
            CollectionAssert.AreEqual(new[] { "koschke" }, open.Assignees);
            Assert.AreEqual("koschke", open.Author);
            Assert.AreEqual("https://github.com/uni-bremen-agst/SEE/issues/1107", open.WebUrl);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 17, 8, 28, 42, TimeSpan.Zero), open.CreatedAt);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 17, 8, 28, 43, TimeSpan.Zero), open.UpdatedAt);
            Assert.IsNull(open.ClosedAt);
            Assert.AreEqual(0, open.CommentCount);

            Issue closed = issues.Single(i => i.Id == "1044");
            Assert.AreEqual(IssueState.Closed, closed.State);
            CollectionAssert.AreEqual(new[] { "Improvement" }, closed.Labels);
            CollectionAssert.AreEqual(new[] { "Noah4ever", "TRISTEYS" }, closed.Assignees);
            Assert.AreEqual("TRISTEYS", closed.Author);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 16, 13, 33, 56, TimeSpan.Zero), closed.ClosedAt);
        }

        [Test]
        public async Task TestStateFilterAsync()
        {
            transport.Respond("GET", repositoryUrl + "/issues?state=open&per_page=100", Ok("[]"));
            transport.Respond("GET", repositoryUrl + "/issues?state=closed&per_page=100", Ok("[]"));
            GitHubIssueTracker tracker = NewTracker();

            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Open));
            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Closed));
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public async Task TestRequestHeadersWithTokenAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("[]"));

            await NewTracker(token: "secret").GetIssuesAsync(IssueStateFilter.All);

            IDictionary<string, string> headers = transport.Requests.Single().Headers;
            Assert.AreEqual("Bearer secret", headers["Authorization"]);
            Assert.AreEqual("application/vnd.github+json", headers["Accept"]);
            Assert.AreEqual(GitHubIssueTracker.ApiVersion, headers["X-GitHub-Api-Version"]);
            Assert.IsTrue(headers.ContainsKey("User-Agent"));
        }

        [Test]
        public async Task TestAnonymousRequestAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("[]"));

            await NewTracker(token: null).GetIssuesAsync(IssueStateFilter.All);

            Assert.IsFalse(transport.Requests.Single().Headers.ContainsKey("Authorization"));
        }

        [Test]
        public async Task TestEnterpriseServerAsync()
        {
            const string baseUrl = "https://github.example.org/api/v3";
            const string firstUrl = baseUrl + "/repos/team/project/issues?state=all&per_page=100";
            const string nextUrl = baseUrl + "/repositories/7/issues?state=all&per_page=100&page=2";
            transport.Respond("GET", firstUrl, Ok(Fixture("issues-page1.json"), NextLink(nextUrl)));
            transport.Respond("GET", nextUrl, Ok(Fixture("issues-page2.json")));
            GitHubIssueTracker tracker = new("team", "project", "secret", transport, baseUrl + "/");

            IList<Issue> issues = await tracker.GetIssuesAsync(IssueStateFilter.All);

            Assert.AreEqual(4, issues.Count);
        }

        [Test]
        public async Task TestNextLinkToOtherHostIsNotFollowedAsync()
        {
            transport.Respond("GET", allIssuesUrl,
                              Ok(Fixture("issues-page1.json"), NextLink("https://api.github.com.example.org/issues?page=2")));

            IssueTrackerException e = await CatchAsync(() => NewTracker(token: "secret").GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
            Assert.AreEqual(1, transport.Requests.Count);
        }

        [Test]
        public async Task TestNextLinkOutsideOfApiPathIsNotFollowedAsync()
        {
            const string baseUrl = "https://github.example.org/api/v3";
            transport.Respond("GET", baseUrl + "/repos/team/project/issues?state=all&per_page=100",
                              Ok("[]", NextLink("https://github.example.org/api/v3x/issues?page=2")));
            GitHubIssueTracker tracker = new("team", "project", "secret", transport, baseUrl);

            IssueTrackerException e = await CatchAsync(() => tracker.GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
        }

        #endregion

        #region Failures

        [Test]
        public async Task TestRepositoryNotFoundAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(404, Fixture("not-found.json")));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.NotFound, e.Kind);
            Assert.AreEqual(404, e.StatusCode);
            StringAssert.Contains("Not Found", e.Message);
        }

        [Test]
        public async Task TestBadCredentialsAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(401, "{\"message\":\"Bad credentials\"}"));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.Authentication, e.Kind);
            StringAssert.Contains("Bad credentials", e.Message);
        }

        [Test]
        public async Task TestRateLimitExceededAsync()
        {
            Dictionary<string, string> headers = new() { { "x-ratelimit-remaining", "0" } };
            transport.Respond("GET", allIssuesUrl,
                              new HttpResponse(403, "{\"message\":\"API rate limit exceeded\"}", headers));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.RateLimit, e.Kind);
        }

        [Test]
        public async Task TestSecondaryRateLimitExceededAsync()
        {
            Dictionary<string, string> headers = new() { { "Retry-After", "60" } };
            transport.Respond("GET", allIssuesUrl, new HttpResponse(429, string.Empty, headers));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.RateLimit, e.Kind);
        }

        [Test]
        public async Task TestForbiddenAsync()
        {
            transport.Respond("GET", allIssuesUrl,
                              new HttpResponse(403, "{\"message\":\"Resource not accessible by personal access token\"}"));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.Authorization, e.Kind);
        }

        [Test]
        public async Task TestServerErrorWithoutJsonBodyAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(502, "<html>Bad Gateway</html>"));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.Server, e.Kind);
            Assert.AreEqual(502, e.StatusCode);
        }

        [Test]
        public async Task TestMalformedJsonAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("<html>Maintenance</html>"));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
        }

        [Test]
        public async Task TestObjectInsteadOfArrayAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("{\"message\":\"surprise\"}"));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
        }

        [Test]
        public async Task TestIssueWithoutTitleAsync()
        {
            JArray issues = JArray.Parse(Fixture("issues-page2.json"));
            ((JObject)issues[0]).Remove("title");
            transport.Respond("GET", allIssuesUrl, Ok(issues.ToString()));

            IssueTrackerException e = await CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
            StringAssert.Contains("title", e.Message);
        }

        #endregion

        #region Comments

        [Test]
        public async Task TestGetCommentsAsync()
        {
            transport.Respond("GET", repositoryUrl + "/issues/1048/comments?per_page=100", Ok(Fixture("comments.json")));

            IList<IssueComment> comments = await NewTracker().GetCommentsAsync(new Issue { Id = "1048" });

            Assert.AreEqual(2, comments.Count);
            Assert.AreEqual("koschke", comments[0].Author);
            Assert.AreEqual(new DateTimeOffset(2026, 11, 27, 13, 56, 8, TimeSpan.Zero), comments[0].CreatedAt);
            Assert.IsNotEmpty(comments[0].Body);
            Assert.AreEqual("kozdailyy", comments[1].Author);
        }

        #endregion

        #region Creating issues

        [Test]
        public async Task TestCreateIssueAsync()
        {
            transport.Respond("POST", repositoryUrl + "/issues", new HttpResponse(201, Fixture("issue.json")));
            NewIssue newIssue = new()
            {
                Title = "Add back missing generateCSProject.sh",
                Body = "Concerns SEE.Game.City.SEECity",
                Labels = new List<string> { "documentation", "enhancement" },
                Assignees = new List<string> { "M4nt0" }
            };

            Issue created = await NewTracker(token: "secret").CreateIssueAsync(newIssue);

            HttpRequest request = transport.Requests.Single();
            Assert.AreEqual("application/json", request.Headers["Content-Type"]);
            JObject payload = JObject.Parse(request.Body);
            Assert.AreEqual(newIssue.Title, (string)payload["title"]);
            Assert.AreEqual(newIssue.Body, (string)payload["body"]);
            CollectionAssert.AreEqual(newIssue.Labels, payload["labels"].Select(l => (string)l));
            CollectionAssert.AreEqual(newIssue.Assignees, payload["assignees"].Select(a => (string)a));

            Assert.AreEqual("#1029", created.Key);
            Assert.AreEqual(newIssue.Title, created.Title);
        }

        [Test]
        public async Task TestCreateIssueWithoutLabelsAndAssigneesAsync()
        {
            transport.Respond("POST", repositoryUrl + "/issues", new HttpResponse(201, Fixture("issue.json")));

            await NewTracker(token: "secret").CreateIssueAsync(new NewIssue { Title = "Title" });

            JObject payload = JObject.Parse(transport.Requests.Single().Body);
            Assert.IsNull(payload["labels"]);
            Assert.IsNull(payload["assignees"]);
            Assert.AreEqual(string.Empty, (string)payload["body"]);
        }

        [Test]
        public async Task TestCreateIssueWithInvalidAssigneeAsync()
        {
            transport.Respond("POST", repositoryUrl + "/issues",
                              new HttpResponse(422, "{\"message\":\"Validation Failed\"}"));

            IssueTrackerException e = await CatchAsync(
                () => NewTracker(token: "secret").CreateIssueAsync(new NewIssue { Title = "Title",
                                                                                  Assignees = new List<string> { "nobody" } }));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidRequest, e.Kind);
            StringAssert.Contains("Validation Failed", e.Message);
        }

        [Test]
        public async Task TestCreateIssueRequiresTitleAsync()
        {
            ArgumentException e = await CatchAsync<ArgumentException, Issue>(
                () => NewTracker(token: "secret").CreateIssueAsync(new NewIssue { Title = " " }));

            Assert.IsNotNull(e);
            Assert.IsEmpty(transport.Requests);
        }

        #endregion

        #region Construction

        [Test]
        public void TestConstructorRejectsInvalidArguments()
        {
            Assert.Throws<ArgumentException>(() => new GitHubIssueTracker(" ", "SEE", null, transport));
            Assert.Throws<ArgumentException>(() => new GitHubIssueTracker("uni-bremen-agst", "", null, transport));
            Assert.Throws<ArgumentException>(() => new GitHubIssueTracker("uni-bremen-agst", "SEE", null, transport,
                                                                          "api.github.com"));
            Assert.Throws<ArgumentException>(() => new GitHubIssueTracker("uni-bremen-agst", "SEE", null, transport,
                                                                          "ftp://api.github.com"));
            Assert.Throws<ArgumentNullException>(() => new GitHubIssueTracker("uni-bremen-agst", "SEE", null, null));
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Returns a tracker for the SEE repository that uses <see cref="transport"/>.
        /// </summary>
        /// <param name="token">The access token, or null for anonymous access.</param>
        /// <returns>The new tracker.</returns>
        private GitHubIssueTracker NewTracker(string token = null)
        {
            return new GitHubIssueTracker("uni-bremen-agst", "SEE", token, transport);
        }

        /// <summary>
        /// Returns the content of the recorded response <paramref name="name"/>
        /// in Data/IssueTrackers/GitHub.
        /// </summary>
        /// <param name="name">The file name of the recorded response.</param>
        /// <returns>The content of the file.</returns>
        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(DataPath.ProjectFolder(), "Data", "IssueTrackers", "GitHub", name));
        }

        /// <summary>
        /// Returns a successful response (200) with the given <paramref name="body"/>
        /// and the given <paramref name="headers"/>.
        /// </summary>
        /// <param name="body">The response body.</param>
        /// <param name="headers">The response headers; may be null.</param>
        /// <returns>The response.</returns>
        private static HttpResponse Ok(string body, IDictionary<string, string> headers = null)
        {
            return new HttpResponse(200, body, headers);
        }

        /// <summary>
        /// Returns response headers containing a Link header that refers to
        /// <paramref name="url"/> as the next page, as GitHub sends it.
        /// </summary>
        /// <param name="url">The URL of the next page.</param>
        /// <returns>The headers.</returns>
        private static IDictionary<string, string> NextLink(string url)
        {
            return new Dictionary<string, string> { { "link", $"<{url}>; rel=\"next\"" } };
        }

        /// <summary>
        /// Awaits <paramref name="action"/> and returns the <see cref="IssueTrackerException"/>
        /// it throws. Fails the test if it throws none.
        /// </summary>
        /// <typeparam name="T">The result type of <paramref name="action"/>.</typeparam>
        /// <param name="action">The action expected to fail.</param>
        /// <returns>The thrown exception.</returns>
        private static Task<IssueTrackerException> CatchAsync<T>(Func<UniTask<T>> action)
        {
            return CatchAsync<IssueTrackerException, T>(action);
        }

        /// <summary>
        /// Awaits <paramref name="action"/> and returns the exception of type
        /// <typeparamref name="TException"/> it throws. Fails the test if it throws none.
        /// </summary>
        /// <typeparam name="TException">The type of the expected exception.</typeparam>
        /// <typeparam name="T">The result type of <paramref name="action"/>.</typeparam>
        /// <param name="action">The action expected to fail.</param>
        /// <returns>The thrown exception.</returns>
        private static async Task<TException> CatchAsync<TException, T>(Func<UniTask<T>> action)
            where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException e)
            {
                return e;
            }
            Assert.Fail($"Expected an exception of type {typeof(TException).Name}.");
            return null;
        }

        #endregion
    }
}
