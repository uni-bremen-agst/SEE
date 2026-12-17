using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Tests for <see cref="GitLabIssueTracker"/>.
    /// </summary>
    /// <remarks>
    /// The responses in Data/IssueTrackers/GitLab were recorded from the public GitLab
    /// Runner project on gitlab.com (see the README there). No request is sent over
    /// the network.
    /// </remarks>
    internal class TestGitLabIssueTracker
    {
        /// <summary>
        /// The URL of the GitLab Runner project in the GitLab REST API.
        /// </summary>
        private const string projectUrl = "https://gitlab.com/api/v4/projects/gitlab-org%2Fgitlab-runner";

        /// <summary>
        /// The URL of the first page of all issues of the GitLab Runner project.
        /// </summary>
        private const string allIssuesUrl = projectUrl + "/issues?state=all&per_page=100";

        /// <summary>
        /// The URL of the second page as GitLab sends it in the Link header of the first page.
        /// </summary>
        private const string secondPageUrl = "https://gitlab.com/api/v4/projects/250833/issues?id=250833&page=2&per_page=100&state=all";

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
        public async Task TestGetIssuesFollowsPaginationAsync()
        {
            RespondWithBothPages();

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            CollectionAssert.AreEqual(new[] { "#40900", "#40817", "#40905" }, issues.Select(i => i.Key));
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public async Task TestIssueFieldsAsync()
        {
            RespondWithBothPages();

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            Issue closed = issues.Single(i => i.Id == "40900");
            Assert.AreEqual("ubi-fips runner image has no gitlab-runner user, so shell executor jobs fail", closed.Title);
            StringAssert.StartsWith("## Summary", closed.Body);
            Assert.AreEqual(IssueState.Closed, closed.State);
            Assert.AreEqual(12, closed.Labels.Count);
            CollectionAssert.Contains(closed.Labels, "type::bug");
            CollectionAssert.AreEqual(new[] { "stanhu" }, closed.Assignees);
            Assert.AreEqual("stanhu", closed.Author);
            Assert.AreEqual("https://gitlab.com/gitlab-org/gitlab-runner/-/work_items/40900", closed.WebUrl);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 15, 6, 28, 18, 625, TimeSpan.Zero), closed.CreatedAt);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 15, 18, 42, 18, 908, TimeSpan.Zero), closed.ClosedAt);
            Assert.AreEqual(3, closed.CommentCount);

            Issue open = issues.Single(i => i.Id == "40905");
            Assert.AreEqual(IssueState.Open, open.State);
            Assert.IsEmpty(open.Assignees);
            Assert.AreEqual("lachie-gitlab", open.Author);
            Assert.IsNull(open.ClosedAt);
        }

        [Test]
        public async Task TestStateFilterAsync()
        {
            transport.Respond("GET", projectUrl + "/issues?state=opened&per_page=100", Ok("[]"));
            transport.Respond("GET", projectUrl + "/issues?state=closed&per_page=100", Ok("[]"));
            GitLabIssueTracker tracker = NewTracker();

            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Open));
            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Closed));
        }

        [Test]
        public async Task TestRequestHeadersAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("[]"));
            await NewTracker(token: "secret").GetIssuesAsync(IssueStateFilter.All);
            await NewTracker(token: null).GetIssuesAsync(IssueStateFilter.All);

            Assert.AreEqual("secret", transport.Requests[0].Headers["PRIVATE-TOKEN"]);
            Assert.IsFalse(transport.Requests[1].Headers.ContainsKey("PRIVATE-TOKEN"));
        }

        [Test]
        public async Task TestSelfManagedServerAndNumericProjectAsync()
        {
            transport.Respond("GET", "https://gitlab.example.org/api/v4/projects/42/issues?state=all&per_page=100", Ok("[]"));

            await new GitLabIssueTracker("42", null, transport, "https://gitlab.example.org/").GetIssuesAsync(IssueStateFilter.All);

            Assert.AreEqual(1, transport.Requests.Count);
        }

        [Test]
        public async Task TestNextLinkToOtherHostIsNotFollowedAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("[]", NextLink("https://evil.example.org/api/v4/projects/1/issues?page=2")));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker(token: "secret").GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
            Assert.AreEqual(1, transport.Requests.Count);
        }

        #endregion

        #region Failures

        [Test]
        public async Task TestProjectNotFoundAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(404, Recorded("not-found.json")));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.NotFound, e.Kind);
            StringAssert.Contains("404 Project Not Found", e.Message);
        }

        [Test]
        public async Task TestUnauthorizedAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(401, Recorded("unauthorized.json")));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.Authentication, e.Kind);
        }

        [Test]
        public async Task TestRejectedAttributesAsync()
        {
            transport.Respond("POST", projectUrl + "/issues",
                              new HttpResponse(400, "{\"message\":{\"title\":[\"can't be blank\"]}}"));

            IssueTrackerException e = await AsyncAssert.CatchAsync(
                () => NewTracker(token: "secret").CreateIssueAsync(new NewIssue { Title = "Title" }));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidRequest, e.Kind);
            StringAssert.Contains("title can't be blank", e.Message);
        }

        [Test]
        public async Task TestRateLimitAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(429, "Retry later"));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.RateLimit, e.Kind);
        }

        #endregion

        #region Comments

        [Test]
        public async Task TestGetCommentsSkipsSystemNotesAsync()
        {
            transport.Respond("GET", projectUrl + "/issues/40900/notes?sort=asc&order_by=created_at&per_page=100",
                              Ok(Recorded("notes.json")));

            IList<IssueComment> comments = await NewTracker(token: "secret").GetCommentsAsync(new Issue { Id = "40900" });

            CollectionAssert.AreEqual(new[] { "stanhu", "takax" }, comments.Select(c => c.Author));
            Assert.AreEqual("Reproduced with the ubi-fips image from 19.7.0.", comments[0].Body);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 15, 7, 2, 11, 120, TimeSpan.Zero), comments[0].CreatedAt);
        }

        #endregion

        #region Creating issues

        [Test]
        public async Task TestCreateIssueAsync()
        {
            transport.Respond("GET", "https://gitlab.com/api/v4/users?username=stanhu", Ok(Recorded("users.json")));
            transport.Respond("POST", projectUrl + "/issues", new HttpResponse(201, SingleIssue()));
            NewIssue newIssue = new()
            {
                Title = "Windows helpers/process integration tests run past the 55 minute timeout",
                Body = "Concerns helpers/process",
                Labels = new List<string> { "type::maintenance", "os::Windows" },
                Assignees = new List<string> { "@stanhu" }
            };

            Issue created = await NewTracker(token: "secret").CreateIssueAsync(newIssue);

            HttpRequest post = transport.Requests.Single(r => r.Method == "POST");
            JObject payload = JObject.Parse(post.Body);
            Assert.AreEqual(newIssue.Title, (string)payload["title"]);
            Assert.AreEqual(newIssue.Body, (string)payload["description"]);
            Assert.AreEqual("type::maintenance,os::Windows", (string)payload["labels"]);
            CollectionAssert.AreEqual(new[] { 64248L }, payload["assignee_ids"].Select(id => (long)id));
            Assert.AreEqual("#40905", created.Key);
        }

        [Test]
        public async Task TestCreateIssueWithUnknownAssigneeAsync()
        {
            transport.Respond("GET", "https://gitlab.com/api/v4/users?username=nobody", Ok("[]"));

            IssueTrackerException e = await AsyncAssert.CatchAsync(
                () => NewTracker(token: "secret").CreateIssueAsync(new NewIssue { Title = "Title",
                                                                                  Assignees = new List<string> { "nobody" } }));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidRequest, e.Kind);
            Assert.IsFalse(transport.Requests.Any(r => r.Method == "POST"));
        }

        [Test]
        public async Task TestCreateIssueRequiresTitleAsync()
        {
            ArgumentException e = await AsyncAssert.CatchAsync<ArgumentException, Issue>(
                () => NewTracker(token: "secret").CreateIssueAsync(new NewIssue()));

            Assert.IsNotNull(e);
            Assert.IsEmpty(transport.Requests);
        }

        #endregion

        [Test]
        public void TestConstructorRejectsInvalidArguments()
        {
            Assert.Throws<ArgumentException>(() => new GitLabIssueTracker(" ", null, transport));
            Assert.Throws<ArgumentException>(() => new GitLabIssueTracker("group/project", null, transport, "gitlab.com"));
            Assert.Throws<ArgumentNullException>(() => new GitLabIssueTracker("group/project", null, null));
        }

        #region Helpers

        /// <summary>
        /// Registers the two recorded pages of issues as responses.
        /// </summary>
        private void RespondWithBothPages()
        {
            transport.Respond("GET", allIssuesUrl, Ok(Recorded("issues-page1.json"), NextLink(secondPageUrl)));
            transport.Respond("GET", secondPageUrl, Ok(Recorded("issues-page2.json")));
        }

        /// <summary>
        /// Returns a tracker for the GitLab Runner project that uses <see cref="transport"/>.
        /// </summary>
        /// <param name="token">The access token, or null for anonymous access.</param>
        /// <returns>The new tracker.</returns>
        private GitLabIssueTracker NewTracker(string token = null)
        {
            return new GitLabIssueTracker("gitlab-org/gitlab-runner", token, transport);
        }

        /// <summary>
        /// Returns the recorded issue #40905 as GitLab returns a single issue.
        /// </summary>
        /// <returns>The JSON text of the issue.</returns>
        private static string SingleIssue()
        {
            return JArray.Parse(Recorded("issues-page2.json"))[0].ToString();
        }

        /// <summary>
        /// Returns the content of the recorded response <paramref name="name"/> in
        /// Data/IssueTrackers/GitLab.
        /// </summary>
        /// <param name="name">The file name of the recorded response.</param>
        /// <returns>The content of the file.</returns>
        private static string Recorded(string name)
        {
            return RecordedResponses.Read("GitLab", name);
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
        /// <paramref name="url"/> as the next page.
        /// </summary>
        /// <param name="url">The URL of the next page.</param>
        /// <returns>The headers.</returns>
        private static IDictionary<string, string> NextLink(string url)
        {
            return new Dictionary<string, string> { { "Link", $"<{url}>; rel=\"next\"" } };
        }

        #endregion
    }
}
