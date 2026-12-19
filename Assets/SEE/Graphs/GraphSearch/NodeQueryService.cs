using System;
using System.Collections.Generic;

namespace SEE.Graphs.GraphSearch
{
    /// <summary>
    /// Read-only index of one city snapshot for Ask SEE and the meeting secretary.
    /// Build while the graph is stable and replace after any query-visible change.
    /// The caller owns instance/revision checks and transport cursor lifetimes.
    /// </summary>
    public sealed class NodeQueryService
    {
        /// <summary>A detached search result.</summary>
        public readonly struct Hit
        {
            /// <summary>Persistent project, snapshot and mapped node identifiers.</summary>
            public readonly (string CityId, string ProjectRevision, string NodeId) Key;

            /// <summary>Source name, or the empty string if missing.</summary>
            public readonly string Name;

            /// <summary>Graph node type.</summary>
            public readonly string Type;

            /// <summary>Repository-relative file path, or null if unavailable.</summary>
            public readonly string SourcePath;

            internal Hit(string cityId, string projectRevision, string nodeId, Node node)
            {
                Key = (cityId, projectRevision, nodeId);
                Name = node.SourceName ?? string.Empty;
                Type = node.Type ?? Graph.UnknownType;
                SourcePath = RelativePath(node);
            }
        }

        /// <summary>A bounded page with a repeatable, in-process continuation.</summary>
        public sealed class Page
        {
            /// <summary>Matches ordered by persistent node ID.</summary>
            public readonly IReadOnlyList<Hit> Items;

            /// <summary>Fetches the next page of this snapshot, or null on the last page.</summary>
            public readonly Func<Page> Next;

            internal Page(List<Hit> items, Func<Page> next)
            {
                Items = items.AsReadOnly();
                Next = next;
            }
        }

        private readonly Hit[] index;

        /// <summary>Captures every node, including nodes without a rendered representation.</summary>
        /// <param name="graph">Loaded graph for this snapshot.</param>
        /// <param name="cityId">Durable dataset ID from stored configuration, never a table name.</param>
        /// <param name="projectRevision">Immutable project revision from the manifest or history.</param>
        /// <param name="persistentId">Resolves each node through the provider's durable mapping.
        /// Return null for unverified identities. Raw Node.ID is valid only for providers that
        /// guarantee continuity. Generated IDs may change on reload and require a stored mapping.</param>
        /// <exception cref="ArgumentException">Missing input, invalid or duplicate persistent ID.</exception>
        public NodeQueryService(Graph graph, string cityId, string projectRevision, Func<Node, string> persistentId)
        {
            if (graph == null || persistentId == null)
            {
                throw new ArgumentNullException(graph == null ? nameof(graph) : nameof(persistentId));
            }
            ValidateText(cityId, nameof(cityId));
            ValidateText(projectRevision, nameof(projectRevision));
            IList<Node> nodes = graph.Nodes();
            index = new Hit[nodes.Count];
            for (int i = 0; i < nodes.Count; i++)
            {
                string id = persistentId(nodes[i]);
                ValidateText(id, nameof(persistentId));
                index[i] = new Hit(cityId, projectRevision, id, nodes[i]);
            }
            Array.Sort(index, (left, right) => string.CompareOrdinal(left.Key.NodeId, right.Key.NodeId));
            for (int i = 1; i < index.Length; i++)
            {
                if (index[i - 1].Key.NodeId == index[i].Key.NodeId)
                {
                    throw new ArgumentException("Duplicate persistent node ID.", nameof(persistentId));
                }
            }
        }

        /// <summary>
        /// Searches names using ordinal, case-sensitive matching. Path search is a separate
        /// C# option and must remain disabled for the proposed v1 find_nodes tool.
        /// </summary>
        /// <param name="query">Nonempty search text of at most 256 Unicode characters.</param>
        /// <param name="exact">Require equality instead of substring matching.</param>
        /// <param name="types">Up to 20 distinct node types, or null for all types.</param>
        /// <param name="limit">Page size from 1 through 100.</param>
        /// <param name="bySourcePath">Search only available file paths instead of names.</param>
        /// <returns>The first page, possibly empty.</returns>
        /// <exception cref="ArgumentException">Invalid text, filter or page size.</exception>
        public Page FindNodes(string query, bool exact = false, IEnumerable<string> types = null,
                              int limit = 50, bool bySourcePath = false)
        {
            ValidateText(query, nameof(query));
            if (limit < 1 || limit > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(limit));
            }
            if (bySourcePath)
            {
                query = query.Replace('\\', '/');
            }
            HashSet<string> filter = null;
            if (types != null)
            {
                filter = new HashSet<string>(StringComparer.Ordinal);
                foreach (string type in types)
                {
                    ValidateText(type, nameof(types));
                    if (!filter.Add(type) || filter.Count > 20)
                    {
                        throw new ArgumentException("Expected up to 20 unique types.", nameof(types));
                    }
                }
            }
            return ReadPage(0);

            Page ReadPage(int start)
            {
                List<Hit> items = new(limit);
                for (int i = start; i < index.Length; i++)
                {
                    Hit hit = index[i];
                    string value = bySourcePath ? hit.SourcePath : hit.Name;
                    if (value == null || (filter != null && !filter.Contains(hit.Type))
                        || (exact ? value != query : value.IndexOf(query, StringComparison.Ordinal) < 0))
                    {
                        continue;
                    }
                    // Look ahead so the final page never has an empty successor.
                    if (items.Count == limit)
                    {
                        int next = i;
                        return new Page(items, () => ReadPage(next));
                    }
                    items.Add(hit);
                }
                return new Page(items, null);
            }
        }

        private static void ValidateText(string value, string parameter)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 512)
            {
                throw new ArgumentException("Expected 1 to 256 Unicode characters.", parameter);
            }
            int count = 0;
            for (int i = 0; i < value.Length; i++)
            {
                if (++count > 256)
                {
                    throw new ArgumentException("Expected at most 256 Unicode characters.", parameter);
                }
                if (char.IsSurrogatePair(value, i))
                {
                    i++;
                }
                else if (char.IsSurrogate(value[i]))
                {
                    throw new ArgumentException("Invalid Unicode character.", parameter);
                }
            }
        }

        private static string RelativePath(Node node)
        {
            if (string.IsNullOrWhiteSpace(node.Filename))
            {
                return null;
            }
            string path = node.Path().Replace('\\', '/');
            if (path.StartsWith("/", StringComparison.Ordinal) || path.Contains(":")
                || path.EndsWith("/", StringComparison.Ordinal))
            {
                return null;
            }
            List<string> parts = new();
            foreach (string part in path.Split('/'))
            {
                if (part == "..")
                {
                    return null;
                }
                if (part != "." && part.Length > 0)
                {
                    parts.Add(part);
                }
            }
            return parts.Count == 0 ? null : string.Join("/", parts);
        }
    }
}
