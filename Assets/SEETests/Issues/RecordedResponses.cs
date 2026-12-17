using System.IO;
using SEE.Utils.Paths;

namespace SEE.Issues
{
    /// <summary>
    /// Access to the issue tracker responses recorded in Data/IssueTrackers for tests.
    /// </summary>
    internal static class RecordedResponses
    {
        /// <summary>
        /// Returns the content of the recorded response <paramref name="name"/> of the
        /// issue tracker <paramref name="tracker"/>.
        /// </summary>
        /// <param name="tracker">The subdirectory of Data/IssueTrackers, e.g., "GitHub".</param>
        /// <param name="name">The file name of the recorded response.</param>
        /// <returns>The content of the file.</returns>
        public static string Read(string tracker, string name)
        {
            return File.ReadAllText(Path.Combine(DataPath.ProjectFolder(), "Data", "IssueTrackers", tracker, name));
        }
    }
}
