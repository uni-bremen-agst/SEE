using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SEE.Graphs;

namespace SEE.Issues
{
    /// <summary>
    /// Finds the nodes of one graph that <see cref="NodeReference"/>s refer to.
    /// </summary>
    /// <remarks>
    /// Paths and names are compared exactly, segment by segment and case-sensitively. An
    /// incomplete path or name that fits several different files or declarations is
    /// ambiguous and resolved to none of them.
    ///
    /// Later changes of the graph are not taken into account.
    /// </remarks>
    public class NodeReferenceResolver
    {
        /// <summary>
        /// Separates the segments of normalized names.
        /// </summary>
        private const string nameSeparator = ".";

        /// <summary>
        /// Separates the segments of normalized paths.
        /// </summary>
        private const string pathSeparator = "/";

        /// <summary>
        /// Matches innermost type arguments, e.g., "&lt;T&gt;".
        /// </summary>
        private static readonly Regex typeArgumentsRegex = new("<[^<>]*>", RegexOptions.Compiled);

        /// <summary>
        /// Matches the number of type parameters in names of .NET types, e.g., "`1".
        /// </summary>
        private static readonly Regex arityRegex = new(@"`+\d+", RegexOptions.Compiled);

        /// <summary>
        /// Matches the separators between the segments of a name in various languages.
        /// </summary>
        private static readonly Regex nameSeparatorRegex = new("::|[#+$]", RegexOptions.Compiled);

        /// <summary>
        /// The nodes by the normalized paths of their files. If nodes are nested in each
        /// other within a file, only the outermost ones are contained.
        /// </summary>
        private readonly Dictionary<string, List<Node>> nodesByPath = new();

        /// <summary>
        /// The keys of <see cref="nodesByPath"/> by their last segments, i.e., by file name.
        /// </summary>
        private readonly ILookup<string, string> pathsByLastSegment;

        /// <summary>
        /// The nodes by their normalized qualified names. Overloaded methods share a name.
        /// </summary>
        private readonly Dictionary<string, List<Node>> nodesByName = new();

        /// <summary>
        /// The keys of <see cref="nodesByName"/> by their last segments.
        /// </summary>
        private readonly ILookup<string, string> namesByLastSegment;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="graph">The graph whose nodes are to be found.</param>
        /// <exception cref="ArgumentNullException">If <paramref name="graph"/> is null.</exception>
        public NodeReferenceResolver(Graph graph)
        {
            if (graph == null)
            {
                throw new ArgumentNullException(nameof(graph));
            }
            foreach (Node node in graph.Nodes())
            {
                string path = PathOf(node);
                if (path.Length > 0 && (node.Parent == null || PathOf(node.Parent) != path))
                {
                    Add(nodesByPath, path, node);
                }
                string name = QualifiedNameOf(node);
                if (name.Length > 0)
                {
                    Add(nodesByName, name, node);
                }
            }
            pathsByLastSegment = nodesByPath.Keys.ToLookup(path => LastSegment(path, pathSeparator));
            namesByLastSegment = nodesByName.Keys.ToLookup(name => LastSegment(name, nameSeparator));
            return;

            static void Add(Dictionary<string, List<Node>> index, string key, Node node)
            {
                if (!index.TryGetValue(key, out List<Node> nodes))
                {
                    index[key] = nodes = new List<Node>();
                }
                nodes.Add(node);
            }
        }

        /// <summary>
        /// Returns the nodes <paramref name="reference"/> refers to.
        /// </summary>
        /// <param name="reference">The reference to be resolved.</param>
        /// <returns>The nodes referred to; empty if there are none or if the reference is
        /// ambiguous.</returns>
        /// <exception cref="ArgumentOutOfRangeException">If the kind of
        /// <paramref name="reference"/> is unknown.</exception>
        public IReadOnlyList<Node> Resolve(NodeReference reference)
        {
            return reference.Kind switch
            {
                NodeReferenceKind.MentionedPath => ResolvePath(NormalizePath(reference.Value), mayBeIncomplete: true),
                NodeReferenceKind.RepositoryPath => ResolvePath(NormalizePath(reference.Value), mayBeIncomplete: false),
                NodeReferenceKind.QualifiedName or NodeReferenceKind.SimpleName => ResolveName(NormalizeName(reference.Value)),
                _ => throw new ArgumentOutOfRangeException(nameof(reference), reference.Kind, "Unknown kind of reference.")
            };
        }

        /// <summary>
        /// Returns the outermost nodes declared in the file at <paramref name="path"/>.
        /// </summary>
        /// <param name="path">The normalized path.</param>
        /// <param name="mayBeIncomplete">Whether leading segments of <paramref name="path"/>
        /// may be missing.</param>
        /// <returns>The nodes; empty if there are none or if the path is ambiguous.</returns>
        private IReadOnlyList<Node> ResolvePath(string path, bool mayBeIncomplete)
        {
            if (nodesByPath.TryGetValue(path, out List<Node> nodes))
            {
                return nodes;
            }

            IList<string> candidates = pathsByLastSegment[LastSegment(path, pathSeparator)].ToList();
            if (mayBeIncomplete)
            {
                IList<string> longer = candidates.Where(candidate => EndsWith(candidate, path, pathSeparator)).ToList();
                if (longer.Count > 0)
                {
                    return longer.Count == 1 ? nodesByPath[longer[0]] : Array.Empty<Node>();
                }
            }
            // The paths in the graph may be relative to a subdirectory of the repository. A
            // mere file name in the graph is not enough to identify the file, however.
            string shorter = candidates.Where(candidate => candidate.Contains(pathSeparator)
                                                           && EndsWith(path, candidate, pathSeparator))
                                       .OrderByDescending(candidate => candidate.Length)
                                       .FirstOrDefault();
            return shorter != null ? nodesByPath[shorter] : Array.Empty<Node>();
        }

        /// <summary>
        /// Returns the nodes whose qualified name is <paramref name="name"/> or ends with it.
        /// </summary>
        /// <param name="name">The normalized name.</param>
        /// <returns>The nodes; empty if there are none or if the name is ambiguous.</returns>
        private IReadOnlyList<Node> ResolveName(string name)
        {
            if (nodesByName.TryGetValue(name, out List<Node> nodes))
            {
                return nodes;
            }
            IList<string> candidates = namesByLastSegment[LastSegment(name, nameSeparator)]
                .Where(candidate => EndsWith(candidate, name, nameSeparator))
                .OrderBy(candidate => candidate.Length)
                .ToList();
            // A constructor has the same name as its type; the type is meant then.
            bool isUnambiguous = candidates.Count > 0
                && candidates.Skip(1).All(candidate => candidate.StartsWith(candidates[0] + nameSeparator, StringComparison.Ordinal));
            return isUnambiguous ? nodesByName[candidates[0]] : Array.Empty<Node>();
        }

        /// <summary>
        /// Returns the normalized path of the file of <paramref name="node"/>.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>The path; empty if the node has no file.</returns>
        private static string PathOf(Node node)
        {
            return string.IsNullOrWhiteSpace(node.Filename) ? string.Empty : NormalizePath(node.Path());
        }

        /// <summary>
        /// Returns the normalized qualified name of <paramref name="node"/>. This is its ID
        /// unless the ID contains a path; in that case, it is composed of the names of the
        /// node and its ancestors.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>The qualified name; may be empty.</returns>
        private static string QualifiedNameOf(Node node)
        {
            if (node.ID.IndexOfAny(new[] { '/', '\\' }) < 0)
            {
                return NormalizeName(node.ID);
            }
            Stack<string> names = new();
            for (Node current = node; current != null; current = current.Parent)
            {
                if (!string.IsNullOrEmpty(current.SourceName))
                {
                    names.Push(NormalizeName(current.SourceName));
                }
            }
            return string.Join(nameSeparator, names);
        }

        /// <summary>
        /// Returns <paramref name="path"/> with "/" as separator and without leading "./"
        /// or separators at either end.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <returns>The normalized path.</returns>
        private static string NormalizePath(string path)
        {
            string result = path.Replace('\\', '/');
            while (result.StartsWith("./", StringComparison.Ordinal))
            {
                result = result.Substring(2);
            }
            return result.Trim('/');
        }

        /// <summary>
        /// Returns <paramref name="name"/> with "." as separator and without parameters and
        /// type parameters.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The normalized name.</returns>
        private static string NormalizeName(string name)
        {
            int parameters = name.IndexOf('(');
            string result = parameters >= 0 ? name.Substring(0, parameters) : name;
            string previous;
            do
            {
                previous = result;
                result = typeArgumentsRegex.Replace(result, string.Empty);
            }
            while (result != previous);
            result = arityRegex.Replace(result, string.Empty);
            return nameSeparatorRegex.Replace(result, nameSeparator).Trim();
        }

        /// <summary>
        /// Returns whether the last segments of <paramref name="text"/> are <paramref name="end"/>
        /// and preceded by at least one other segment.
        /// </summary>
        /// <param name="text">The path or name.</param>
        /// <param name="end">The expected last segments.</param>
        /// <param name="separator">Separates the segments.</param>
        /// <returns>True if <paramref name="text"/> ends with <paramref name="end"/>.</returns>
        private static bool EndsWith(string text, string end, string separator)
        {
            return text.EndsWith(separator + end, StringComparison.Ordinal);
        }

        /// <summary>
        /// Returns the last segment of <paramref name="text"/>.
        /// </summary>
        /// <param name="text">The path or name.</param>
        /// <param name="separator">Separates the segments.</param>
        /// <returns>The last segment.</returns>
        private static string LastSegment(string text, string separator)
        {
            return text.Substring(text.LastIndexOf(separator, StringComparison.Ordinal) + 1);
        }
    }
}
