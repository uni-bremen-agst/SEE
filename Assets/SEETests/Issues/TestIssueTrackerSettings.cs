using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SEE.Graphs.Config;
using SEE.Issues.Trackers;
using SEE.VCS;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="IssueTrackerSettings"/> and <see cref="IssueTrackerCredentials"/>.
    /// </summary>
    internal class TestIssueTrackerSettings
    {
        /// <summary>
        /// Sends no requests; the trackers created in these tests are never used.
        /// </summary>
        private readonly FakeHttpTransport transport = new();

        #region Creating trackers

        [Test]
        public void TestGitHub()
        {
            GitHubIssueTracker tracker = Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "", " uni-bremen-agst/SEE ");

            Assert.AreEqual("uni-bremen-agst", tracker.Owner);
            Assert.AreEqual("SEE", tracker.Repository);
            Assert.AreEqual(GitHubIssueTracker.DefaultApiBaseUrl, tracker.ApiBaseUrl);
            Assert.AreEqual(GitHubIssueTracker.DefaultApiBaseUrl,
                            Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "https://github.com/", "a/b").ApiBaseUrl);
        }

        [Test]
        public void TestGitHubEnterpriseServer()
        {
            Assert.AreEqual("https://github.example.org/api/v3",
                            Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "https://github.example.org", "a/b").ApiBaseUrl);
            Assert.AreEqual("https://github.example.org/api/v3",
                            Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "https://github.example.org/api/v3/", "a/b").ApiBaseUrl);
        }

        [Test]
        public void TestGitHubProjectMustNameOwnerAndRepository()
        {
            Assert.Throws<ArgumentException>(() => Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "", "SEE"));
            Assert.Throws<ArgumentException>(() => Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "", "a/b/c"));
            Assert.Throws<ArgumentException>(() => Create<GitHubIssueTracker>(IssueTrackerKind.GitHub, "", "/SEE"));
        }

        [Test]
        public void TestGitLab()
        {
            GitLabIssueTracker tracker = Create<GitLabIssueTracker>(IssueTrackerKind.GitLab, "", "gitlab-org/gitlab-runner");
            Assert.AreEqual("https://gitlab.com/api/v4", tracker.ApiBaseUrl);
            Assert.AreEqual("gitlab-org/gitlab-runner", tracker.Project);

            Assert.AreEqual("https://gitlab.example.org/api/v4",
                            Create<GitLabIssueTracker>(IssueTrackerKind.GitLab, "https://gitlab.example.org/api/v4", "42").ApiBaseUrl);
        }

        [Test]
        public void TestJira()
        {
            IssueTrackerSettings settings = new()
            {
                Kind = IssueTrackerKind.Jira,
                ServerUrl = "https://example.atlassian.net/",
                Project = "SEE",
                JiraIssueType = "Bug"
            };

            JiraIssueTracker tracker = (JiraIssueTracker)settings.CreateTracker(new IssueTrackerCredentials("me@example.org", "secret"),
                                                                                transport);

            Assert.AreEqual("https://example.atlassian.net", tracker.SiteUrl);
            Assert.AreEqual("SEE", tracker.ProjectKey);
            Assert.AreEqual("Bug", tracker.IssueType);
        }

        [Test]
        public void TestJiraNeedsServer()
        {
            Assert.Throws<ArgumentException>(() => Create<JiraIssueTracker>(IssueTrackerKind.Jira, "", "SEE"));
        }

        [Test]
        public void TestMissingProject()
        {
            Assert.Throws<ArgumentException>(() => Create<GitLabIssueTracker>(IssueTrackerKind.GitLab, "", " "));
        }

        [Test]
        public void TestNone()
        {
            IssueTrackerSettings settings = new();

            Assert.IsFalse(settings.IsEnabled);
            Assert.Throws<InvalidOperationException>(() => settings.CreateTracker(IssueTrackerCredentials.Anonymous, transport));
        }

        #endregion

        #region Link strategies

        [Test]
        public void TestDefaultLinkStrategies()
        {
            Assert.That(new IssueTrackerSettings().CreateLinkStrategies(new GitRepository()),
                        Has.Count.EqualTo(1).And.All.InstanceOf<MentionLinkStrategy>());
        }

        [Test]
        public void TestCommitLinkStrategyNeedsRepository()
        {
            IssueTrackerSettings settings = new() { LinkMentions = false, LinkCommits = true };

            Assert.That(settings.CreateLinkStrategies(null), Is.Empty);
            Assert.That(settings.CreateLinkStrategies(new GitRepository()),
                        Has.Count.EqualTo(1).And.All.InstanceOf<CommitLinkStrategy>());
        }

        #endregion

        #region Configuration I/O

        [Test]
        public void TestSaveAndRestore()
        {
            IssueTrackerSettings saved = new()
            {
                Kind = IssueTrackerKind.GitLab,
                ServerUrl = "https://gitlab.example.org",
                Project = "team/project",
                JiraIssueType = "Story",
                LinkMentions = false,
                LinkCommits = true
            };
            string filename = Path.GetTempFileName();
            try
            {
                const string label = "IssueTracker";
                {
                    using ConfigWriter writer = new(filename);
                    saved.Save(writer, label);
                }
                IssueTrackerSettings loaded = new();
                {
                    using ConfigReader reader = new(filename);
                    Assert.IsTrue(loaded.Restore(reader.Read(), label));
                }
                Assert.AreEqual(saved.Kind, loaded.Kind);
                Assert.AreEqual(saved.ServerUrl, loaded.ServerUrl);
                Assert.AreEqual(saved.Project, loaded.Project);
                Assert.AreEqual(saved.JiraIssueType, loaded.JiraIssueType);
                Assert.That(loaded.LinkMentions, Is.False);
                Assert.That(loaded.LinkCommits, Is.True);
                StringAssert.DoesNotContain("Token", File.ReadAllText(filename));
            }
            finally
            {
                File.Delete(filename);
            }
        }

        [Test]
        public void TestRestoreWithoutLabel()
        {
            IssueTrackerSettings settings = new();

            Assert.IsFalse(settings.Restore(new Dictionary<string, object>(), "IssueTracker"));
            Assert.AreEqual(IssueTrackerKind.None, settings.Kind);
        }

        #endregion

        #region Credentials

        [Test]
        public void TestCredentialsFromEnvironment()
        {
            Dictionary<string, string> environment = new()
            {
                { IssueTrackerCredentials.GitHubTokenVariable, "github-token" },
                { IssueTrackerCredentials.JiraUserVariable, "me@example.org" },
                { IssueTrackerCredentials.JiraTokenVariable, "jira-token" }
            };
            string Lookup(string name) => environment.TryGetValue(name, out string value) ? value : null;

            IssueTrackerCredentials gitHub = IssueTrackerCredentials.FromEnvironment(IssueTrackerKind.GitHub, Lookup);
            Assert.AreEqual("github-token", gitHub.Token);
            Assert.IsNull(gitHub.UserName);

            IssueTrackerCredentials gitLab = IssueTrackerCredentials.FromEnvironment(IssueTrackerKind.GitLab, Lookup);
            Assert.IsNull(gitLab.Token);

            IssueTrackerCredentials jira = IssueTrackerCredentials.FromEnvironment(IssueTrackerKind.Jira, Lookup);
            Assert.AreEqual("me@example.org", jira.UserName);
            Assert.AreEqual("jira-token", jira.Token);
            StringAssert.DoesNotContain("jira-token", jira.ToString());
        }

        [Test]
        public void TestBlankCredentialsAreAnonymous()
        {
            IssueTrackerCredentials credentials = new(" ", "");

            Assert.IsNull(credentials.UserName);
            Assert.IsNull(credentials.Token);
        }

        #endregion

        /// <summary>
        /// Returns the issue tracker created from settings with the given values.
        /// </summary>
        /// <typeparam name="T">The expected type of the issue tracker.</typeparam>
        /// <param name="kind">The kind of issue tracker.</param>
        /// <param name="serverUrl">The server address.</param>
        /// <param name="project">The project.</param>
        /// <returns>The created issue tracker.</returns>
        private T Create<T>(IssueTrackerKind kind, string serverUrl, string project) where T : IIssueTracker
        {
            IssueTrackerSettings settings = new() { Kind = kind, ServerUrl = serverUrl, Project = project };
            IIssueTracker tracker = settings.CreateTracker(IssueTrackerCredentials.Anonymous, transport);
            Assert.IsInstanceOf<T>(tracker);
            return (T)tracker;
        }
    }
}
