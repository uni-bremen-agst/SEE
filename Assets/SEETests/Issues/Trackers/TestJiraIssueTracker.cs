using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace SEE.Issues.Trackers
{
    /// <summary>
    /// Tests for <see cref="JiraIssueTracker"/>.
    /// </summary>
    /// <remarks>
    /// The responses in Data/IssueTrackers/Jira were mostly recorded from the public
    /// CACHE project on ecosystem.atlassian.net (see the README there). No request is
    /// sent over the network.
    /// </remarks>
    internal class TestJiraIssueTracker
    {
        /// <summary>
        /// The address of the Jira site.
        /// </summary>
        private const string siteUrl = "https://ecosystem.atlassian.net";

        /// <summary>
        /// The base URL of the Jira REST API of the site.
        /// </summary>
        private const string apiUrl = siteUrl + "/rest/api/3";

        /// <summary>
        /// The fields requested for each issue.
        /// </summary>
        private const string fields = "summary,description,status,labels,assignee,reporter,created,updated,resolutiondate";

        /// <summary>
        /// The URL of the first page of all issues of the CACHE project.
        /// </summary>
        private const string allIssuesUrl = apiUrl + "/search/jql?jql=project%20%3D%20%22CACHE%22%20ORDER%20BY%20created%20DESC"
            + "&fields=" + fields + "&maxResults=100";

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
        public async Task TestGetIssuesFollowsNextPageTokenAsync()
        {
            RespondWithBothPages();

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            CollectionAssert.AreEqual(new[] { "CACHE-247", "CACHE-244", "CACHE-256" }, issues.Select(i => i.Key));
            Assert.AreEqual(2, transport.Requests.Count);
        }

        [Test]
        public async Task TestIssueFieldsAsync()
        {
            RespondWithBothPages();

            IList<Issue> issues = await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            Issue deadlock = issues.Single(i => i.Key == "CACHE-247");
            Assert.AreEqual("CACHE-247", deadlock.Id);
            Assert.AreEqual("Deadlock between ehcache DelegatingCachedReference.getIfPresent and reset", deadlock.Title);
            Assert.AreEqual(IssueState.Closed, deadlock.State);
            Assert.AreEqual("Richard Atkins", deadlock.Author);
            CollectionAssert.AreEqual(new[] { "Richard Atkins" }, deadlock.Assignees);
            Assert.AreEqual("https://ecosystem.atlassian.net/browse/CACHE-247", deadlock.WebUrl);
            Assert.AreEqual(new DateTimeOffset(2021, 3, 23, 5, 7, 54, TimeSpan.FromHours(-5)), deadlock.CreatedAt);
            Assert.AreEqual(new DateTimeOffset(2021, 3, 24, 22, 6, 55, 968, TimeSpan.FromHours(-5)), deadlock.ClosedAt);
            Assert.IsNull(deadlock.CommentCount);
            StringAssert.StartsWith("Inside ehcache `DelegatingCachedReference.getIfPresent`, we attempt", deadlock.Body);
            StringAssert.Contains("these two threads.\n\nThis needs to be fixed", deadlock.Body);

            Issue bump = issues.Single(i => i.Key == "CACHE-244");
            CollectionAssert.AreEqual(new[] { "resolved-in-vf", "security", "security-imported" }, bump.Labels);
            StringAssert.EndsWith("depends on vulnerable libraries:\n\n- jackson-databind\n- jetty", bump.Body);

            Issue open = issues.Single(i => i.Key == "CACHE-256");
            Assert.AreEqual("\"EAP\"", open.Title);
            Assert.AreEqual(IssueState.Open, open.State);
            Assert.AreEqual(string.Empty, open.Body);
            Assert.IsEmpty(open.Assignees);
            Assert.IsNull(open.ClosedAt);
        }

        [Test]
        public async Task TestStateFilterAsync()
        {
            const string open = apiUrl + "/search/jql?jql=project%20%3D%20%22CACHE%22%20AND%20statusCategory%20%21%3D%20Done"
                + "%20ORDER%20BY%20created%20DESC&fields=" + fields + "&maxResults=100";
            const string closed = apiUrl + "/search/jql?jql=project%20%3D%20%22CACHE%22%20AND%20statusCategory%20%3D%20Done"
                + "%20ORDER%20BY%20created%20DESC&fields=" + fields + "&maxResults=100";
            transport.Respond("GET", open, Ok("{\"issues\":[],\"isLast\":true}"));
            transport.Respond("GET", closed, Ok("{\"issues\":[],\"isLast\":true}"));
            JiraIssueTracker tracker = NewTracker();

            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Open));
            Assert.IsEmpty(await tracker.GetIssuesAsync(IssueStateFilter.Closed));
        }

        [Test]
        public async Task TestRequestHeadersAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("{\"issues\":[],\"isLast\":true}"));

            await NewTracker("me@example.org", "secret").GetIssuesAsync(IssueStateFilter.All);
            await NewTracker().GetIssuesAsync(IssueStateFilter.All);

            string expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("me@example.org:secret"));
            Assert.AreEqual(expected, transport.Requests[0].Headers["Authorization"]);
            Assert.IsFalse(transport.Requests[1].Headers.ContainsKey("Authorization"));
        }

        #endregion

        #region Failures

        [Test]
        public async Task TestBadRequestAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(400, Recorded("bad-request.json")));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidRequest, e.Kind);
            StringAssert.Contains("labels: The label 'bad label' contains spaces which is invalid.", e.Message);
        }

        [Test]
        public async Task TestUnauthorizedAsync()
        {
            transport.Respond("GET", allIssuesUrl, new HttpResponse(401, string.Empty));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.Authentication, e.Kind);
        }

        [Test]
        public async Task TestResponseWithoutIssueFieldsAsync()
        {
            transport.Respond("GET", allIssuesUrl, Ok("{\"issues\":[{\"id\":\"1\",\"key\":\"CACHE-1\"}],\"isLast\":true}"));

            IssueTrackerException e = await AsyncAssert.CatchAsync(() => NewTracker().GetIssuesAsync(IssueStateFilter.All));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidResponse, e.Kind);
        }

        #endregion

        #region Comments

        [Test]
        public async Task TestGetCommentsAsync()
        {
            transport.Respond("GET", apiUrl + "/issue/CACHE-232/comment?startAt=0&maxResults=100&orderBy=created",
                              Ok(Recorded("comments.json")));

            IList<IssueComment> comments = await NewTracker().GetCommentsAsync(new Issue { Id = "CACHE-232" });

            Assert.AreEqual(2, comments.Count);
            Assert.AreEqual("Giuseppe Taroni", comments[0].Author);
            Assert.AreEqual("Tracked in https://bulldog.internal.atlassian.com/browse/BSP-1398", comments[0].Body);
            Assert.AreEqual(new DateTimeOffset(2020, 6, 22, 2, 30, 24, 641, TimeSpan.FromHours(-5)), comments[0].CreatedAt);
            Assert.AreEqual("Krystian Brazulewicz", comments[1].Author);
            StringAssert.StartsWith("Hi,\nThank you for raising this issue.\n\nWe know", comments[1].Body);
            Assert.AreEqual(1, transport.Requests.Count);
        }

        [Test]
        public async Task TestGetCommentsOverSeveralPagesAsync()
        {
            JObject page = JObject.Parse(Recorded("comments.json"));
            page["total"] = 3;
            transport.Respond("GET", apiUrl + "/issue/CACHE-232/comment?startAt=0&maxResults=100&orderBy=created",
                              Ok(page.ToString()));
            JObject secondPage = JObject.Parse(Recorded("comments.json"));
            secondPage["startAt"] = 2;
            secondPage["total"] = 3;
            secondPage["comments"] = new JArray(secondPage["comments"][0]);
            transport.Respond("GET", apiUrl + "/issue/CACHE-232/comment?startAt=2&maxResults=100&orderBy=created",
                              Ok(secondPage.ToString()));

            IList<IssueComment> comments = await NewTracker().GetCommentsAsync(new Issue { Id = "CACHE-232" });

            Assert.AreEqual(3, comments.Count);
            Assert.AreEqual(2, transport.Requests.Count);
        }

        #endregion

        #region Creating issues

        [Test]
        public async Task TestCreateIssueAsync()
        {
            transport.Respond("GET", apiUrl + "/user/search?query=richard%20atkins", Ok(Recorded("user-search.json")));
            transport.Respond("POST", apiUrl + "/issue", new HttpResponse(201, Recorded("created.json")));
            transport.Respond("GET", apiUrl + "/issue/CACHE-244?fields=" + fields, Ok(Recorded("issue.json")));
            NewIssue newIssue = new()
            {
                Title = "Bump EhCache version due to security vulnerabilities",
                Body = "Bumping EhCache version to 2.10.8.4.3\n\nCurrently used ehcache version\ndepends on vulnerable libraries.",
                Labels = new List<string> { "security" },
                Assignees = new List<string> { "richard atkins" }
            };

            Issue created = await NewTracker("me@example.org", "secret").CreateIssueAsync(newIssue);

            JObject payload = JObject.Parse(transport.Requests.Single(r => r.Method == "POST").Body);
            JObject fieldsSent = (JObject)payload["fields"];
            Assert.AreEqual("CACHE", (string)fieldsSent["project"]["key"]);
            Assert.AreEqual("Task", (string)fieldsSent["issuetype"]["name"]);
            Assert.AreEqual(newIssue.Title, (string)fieldsSent["summary"]);
            Assert.AreEqual(newIssue.Body, AtlassianDocumentFormat.ToText(fieldsSent["description"]));
            CollectionAssert.AreEqual(new[] { "security" }, fieldsSent["labels"].Select(l => (string)l));
            Assert.AreEqual("557057:b345d451-4f10-4ff5-813a-97a6fd1d0b52", (string)fieldsSent["assignee"]["accountId"]);

            Assert.AreEqual("CACHE-244", created.Key);
            Assert.AreEqual(newIssue.Title, created.Title);
        }

        [Test]
        public async Task TestCreateIssueWithUnknownAssigneeAsync()
        {
            transport.Respond("GET", apiUrl + "/user/search?query=Richard", Ok(Recorded("user-search.json")));

            IssueTrackerException e = await AsyncAssert.CatchAsync(
                () => NewTracker("me@example.org", "secret")
                      .CreateIssueAsync(new NewIssue { Title = "Title", Assignees = new List<string> { "Richard" } }));

            Assert.AreEqual(IssueTrackerErrorKind.InvalidRequest, e.Kind);
            Assert.IsFalse(transport.Requests.Any(r => r.Method == "POST"));
        }

        [Test]
        public async Task TestCreateIssueWithTwoAssigneesAsync()
        {
            ArgumentException e = await AsyncAssert.CatchAsync<ArgumentException, Issue>(
                () => NewTracker("me@example.org", "secret")
                      .CreateIssueAsync(new NewIssue { Title = "Title", Assignees = new List<string> { "A", "B" } }));

            Assert.IsNotNull(e);
            Assert.IsEmpty(transport.Requests);
        }

        [Test]
        public async Task TestCreateIssueWithoutDescriptionAsync()
        {
            transport.Respond("POST", apiUrl + "/issue", new HttpResponse(201, Recorded("created.json")));
            transport.Respond("GET", apiUrl + "/issue/CACHE-244?fields=" + fields, Ok(Recorded("issue.json")));

            await new JiraIssueTracker(siteUrl, "CACHE", "me@example.org", "secret", transport, "Bug")
                .CreateIssueAsync(new NewIssue { Title = "Title" });

            JObject fieldsSent = (JObject)JObject.Parse(transport.Requests[0].Body)["fields"];
            Assert.IsNull(fieldsSent["description"]);
            Assert.IsNull(fieldsSent["labels"]);
            Assert.IsNull(fieldsSent["assignee"]);
            Assert.AreEqual("Bug", (string)fieldsSent["issuetype"]["name"]);
        }

        #endregion

        [Test]
        public void TestConstructorRejectsInvalidArguments()
        {
            Assert.Throws<ArgumentException>(() => new JiraIssueTracker(siteUrl, "CA CHE", null, null, transport));
            Assert.Throws<ArgumentException>(() => new JiraIssueTracker(siteUrl, "", null, null, transport));
            Assert.Throws<ArgumentException>(() => new JiraIssueTracker("ecosystem.atlassian.net", "CACHE", null, null, transport));
            Assert.Throws<ArgumentException>(() => new JiraIssueTracker(siteUrl, "CACHE", null, null, transport, " "));
            Assert.Throws<ArgumentNullException>(() => new JiraIssueTracker(siteUrl, "CACHE", null, null, null));
        }

        #region Helpers

        /// <summary>
        /// Registers the two recorded pages of issues as responses.
        /// </summary>
        private void RespondWithBothPages()
        {
            string token = (string)JObject.Parse(Recorded("search-page1.json"))["nextPageToken"];
            transport.Respond("GET", allIssuesUrl, Ok(Recorded("search-page1.json")));
            transport.Respond("GET", allIssuesUrl + "&nextPageToken=" + Uri.EscapeDataString(token),
                              Ok(Recorded("search-page2.json")));
        }

        /// <summary>
        /// Returns a tracker for the CACHE project that uses <see cref="transport"/>.
        /// </summary>
        /// <param name="email">The e-mail address of the account, or null for anonymous access.</param>
        /// <param name="token">The API token, or null for anonymous access.</param>
        /// <returns>The new tracker.</returns>
        private JiraIssueTracker NewTracker(string email = null, string token = null)
        {
            return new JiraIssueTracker(siteUrl + "/", "CACHE", email, token, transport);
        }

        /// <summary>
        /// Returns the content of the recorded response <paramref name="name"/> in
        /// Data/IssueTrackers/Jira.
        /// </summary>
        /// <param name="name">The file name of the recorded response.</param>
        /// <returns>The content of the file.</returns>
        private static string Recorded(string name)
        {
            return RecordedResponses.Read("Jira", name);
        }

        /// <summary>
        /// Returns a successful response (200) with the given <paramref name="body"/>.
        /// </summary>
        /// <param name="body">The response body.</param>
        /// <returns>The response.</returns>
        private static HttpResponse Ok(string body)
        {
            return new HttpResponse(200, body);
        }

        #endregion
    }
}
