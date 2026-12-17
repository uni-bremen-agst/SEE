using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SEE.Issues
{
    /// <summary>
    /// Finds the file paths and the names of types and members mentioned in the title and
    /// the description of an issue.
    /// </summary>
    /// <remarks>
    /// Unqualified names are taken into account only if they are marked as code
    /// (`SEECity`), because many of them are also ordinary words.
    /// </remarks>
    public class MentionLinkStrategy : IIssueLinkStrategy
    {
        /// <summary>
        /// Matches an inline code span. Group "code" is its content.
        /// </summary>
        private static readonly Regex codeSpanRegex = new(@"`(?<code>[^`\r\n]+)`", RegexOptions.Compiled);

        /// <summary>
        /// Matches an unqualified identifier, optionally followed by empty parentheses.
        /// Group "name" is the identifier.
        /// </summary>
        private static readonly Regex simpleNameRegex
            = new(@"^\s*(?<name>[\p{L}_]\w*)(\(\))?\s*$", RegexOptions.Compiled);

        /// <summary>
        /// Matches identifiers joined by ".", "::", or "#" that are not part of a path.
        /// </summary>
        private static readonly Regex qualifiedNameRegex
            = new(@"(?<![\w/\\.])[\p{L}_]\w*(?:(?:\.|::|#)[\p{L}_]\w*)+(?![\w/\\]|\.\w|::)", RegexOptions.Compiled);

        /// <summary>
        /// Matches everything consisting only of characters common in paths.
        /// </summary>
        private static readonly Regex pathRegex = new(@"[\w.+@\-/\\]+", RegexOptions.Compiled);

        /// <summary>
        /// The separators between the segments of a path.
        /// </summary>
        private static readonly char[] directorySeparators = { '/', '\\' };

        /// <summary>
        /// The name of this strategy as shown to users.
        /// </summary>
        public string Name => "Mentioned in text";

        /// <summary>
        /// Returns the paths and names mentioned in <paramref name="issue"/>.
        /// </summary>
        /// <param name="issue">The issue whose title and description are to be searched.</param>
        /// <param name="cancellationToken">Token to cancel the search.</param>
        /// <returns>The references found; may be empty.</returns>
        public UniTask<IList<NodeReference>> FindReferencesAsync(Issue issue, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<NodeReference> result = new();
            HashSet<(NodeReferenceKind, string)> known = new();
            Search(issue.Title, "title");
            Search(issue.Body, "description");
            return UniTask.FromResult<IList<NodeReference>>(result);

            // Adds everything mentioned in the given part of the issue to the result.
            void Search(string text, string part)
            {
                if (string.IsNullOrEmpty(text))
                {
                    return;
                }
                foreach (Match match in codeSpanRegex.Matches(text))
                {
                    string code = match.Groups["code"].Value;
                    Match simpleName = simpleNameRegex.Match(code);
                    if (simpleName.Success)
                    {
                        Add(NodeReferenceKind.SimpleName, simpleName.Groups["name"].Value, part);
                    }
                    else if (code.IndexOfAny(directorySeparators) >= 0)
                    {
                        // Unlike in running text, a path marked as code may contain blanks.
                        Add(NodeReferenceKind.MentionedPath, code.Trim(), part);
                    }
                }
                foreach (Match match in qualifiedNameRegex.Matches(text))
                {
                    Add(NodeReferenceKind.QualifiedName, match.Value, part);
                }
                foreach (Match match in pathRegex.Matches(text))
                {
                    // A trailing period ends the sentence.
                    string path = match.Value.TrimEnd('.');
                    if (path.Contains('.') || path.IndexOfAny(directorySeparators) >= 0)
                    {
                        Add(NodeReferenceKind.MentionedPath, path, part);
                    }
                }
            }

            // Adds a reference to the result unless it is already contained.
            void Add(NodeReferenceKind kind, string value, string part)
            {
                if (known.Add((kind, value)))
                {
                    result.Add(new NodeReference(kind, value, Name, $"\"{value}\" in the {part}"));
                }
            }
        }
    }
}
