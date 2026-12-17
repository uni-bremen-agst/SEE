using System.Collections.Generic;

namespace SEE.Issues
{
    /// <summary>
    /// The data of an issue that is to be created by <see cref="IIssueTracker.CreateIssueAsync"/>.
    /// </summary>
    public class NewIssue
    {
        /// <summary>
        /// The title (summary) of the new issue. Must not be empty.
        /// </summary>
        public string Title { get; set; }

        /// <summary>
        /// The description of the new issue. May be empty.
        /// </summary>
        public string Body { get; set; } = string.Empty;

        /// <summary>
        /// The names of the labels to be attached to the new issue.
        /// </summary>
        /// <remarks>
        /// Some issue trackers silently ignore labels if the user lacks the
        /// permission to set them.
        /// </remarks>
        public IList<string> Labels { get; set; } = new List<string>();

        /// <summary>
        /// The user names of the people the new issue is to be assigned to.
        /// </summary>
        /// <remarks>
        /// Some issue trackers silently ignore assignees if the user lacks the
        /// permission to set them.
        /// </remarks>
        public IList<string> Assignees { get; set; } = new List<string>();
    }
}
