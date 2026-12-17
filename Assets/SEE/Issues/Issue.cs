using System;
using System.Collections.Generic;

namespace SEE.Issues
{
    /// <summary>
    /// An issue retrieved from an issue tracker.
    /// </summary>
    /// <remarks>
    /// This model is independent of any particular issue tracker. Each
    /// <see cref="IIssueTracker"/> maps the data of its tracker onto it.
    /// </remarks>
    public class Issue
    {
        /// <summary>
        /// The identifier the issue tracker uses to address this issue in its API,
        /// e.g., the issue number on GitHub.
        /// </summary>
        public string Id { get; set; }

        /// <summary>
        /// The human-readable reference to this issue as shown to users,
        /// e.g., "#42" on GitHub or "SEE-42" on Jira.
        /// </summary>
        public string Key { get; set; }

        /// <summary>
        /// The title (summary) of the issue.
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// The description of the issue. May be empty, but never null.
        /// The format depends on the issue tracker (usually Markdown).
        /// </summary>
        public string Body { get; set; } = string.Empty;

        /// <summary>
        /// The state of the issue.
        /// </summary>
        public IssueState State { get; set; }

        /// <summary>
        /// The names of the labels attached to the issue.
        /// </summary>
        public IList<string> Labels { get; set; } = new List<string>();

        /// <summary>
        /// The user names of the people the issue is assigned to.
        /// </summary>
        public IList<string> Assignees { get; set; } = new List<string>();

        /// <summary>
        /// The user name of the person who created the issue.
        /// </summary>
        public string Author { get; set; }

        /// <summary>
        /// The URL under which users can view the issue in a web browser.
        /// </summary>
        public string WebUrl { get; set; }

        /// <summary>
        /// The point in time when the issue was created.
        /// </summary>
        public DateTimeOffset CreatedAt { get; set; }

        /// <summary>
        /// The point in time when the issue was last changed.
        /// </summary>
        public DateTimeOffset UpdatedAt { get; set; }

        /// <summary>
        /// The point in time when the issue was closed, or null if it is open.
        /// </summary>
        public DateTimeOffset? ClosedAt { get; set; }

        /// <summary>
        /// The number of comments on the issue, or null if the issue tracker does not
        /// report it along with the issue (Jira).
        /// </summary>
        public int? CommentCount { get; set; }

        /// <summary>
        /// Returns <see cref="Key"/> followed by <see cref="Title"/>.
        /// </summary>
        /// <returns>A short human-readable representation of this issue.</returns>
        public override string ToString()
        {
            return $"{Key} {Title}";
        }
    }
}
