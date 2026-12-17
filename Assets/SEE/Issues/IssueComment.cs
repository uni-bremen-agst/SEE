using System;

namespace SEE.Issues
{
    /// <summary>
    /// A comment on an <see cref="Issue"/>.
    /// </summary>
    public class IssueComment
    {
        /// <summary>
        /// The user name of the person who wrote the comment.
        /// </summary>
        public string Author { get; set; }

        /// <summary>
        /// The text of the comment. May be empty, but never null.
        /// The format depends on the issue tracker (usually Markdown).
        /// </summary>
        public string Body { get; set; } = string.Empty;

        /// <summary>
        /// The point in time when the comment was written.
        /// </summary>
        public DateTimeOffset CreatedAt { get; set; }
    }
}
