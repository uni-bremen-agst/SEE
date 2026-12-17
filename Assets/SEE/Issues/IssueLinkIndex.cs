using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using SEE.Graphs;

namespace SEE.Issues
{
    /// <summary>
    /// The links between issues and the nodes of the graph currently shown by a code city,
    /// which can be looked up in both directions.
    /// </summary>
    /// <remarks>
    /// If the city moves on to another revision, <see cref="Show"/> updates the links
    /// without running the strategies again. This class is not thread-safe.
    /// </remarks>
    public class IssueLinkIndex
    {
        /// <summary>
        /// The strategies used to find out what an issue refers to.
        /// </summary>
        private readonly IList<IIssueLinkStrategy> strategies;

        /// <summary>
        /// The added issues and what they refer to, by <see cref="Issue.Id"/>.
        /// </summary>
        private readonly Dictionary<string, (Issue Issue, IList<NodeReference> References)> issues = new();

        /// <summary>
        /// The links to nodes of the graph currently shown, by <see cref="Issue.Id"/>.
        /// </summary>
        private readonly Dictionary<string, List<IssueLink>> linksByIssue = new();

        /// <summary>
        /// The resolvers created so far. Compares graphs by reference and does not keep
        /// them alive.
        /// </summary>
        private readonly ConditionalWeakTable<Graph, NodeReferenceResolver> resolvers = new();

        /// <summary>
        /// Resolves references to nodes of the graph currently shown. Null if there is none.
        /// </summary>
        private NodeReferenceResolver shown;

        /// <summary>
        /// The IDs of all nodes in the graph currently shown.
        /// </summary>
        private HashSet<string> shownNodeIDs = new();

        /// <summary>
        /// Resolves references to nodes of the other revisions of the city.
        /// </summary>
        private IList<NodeReferenceResolver> otherRevisions = new List<NodeReferenceResolver>();

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="strategies">The strategies used to find out what an issue refers to.</param>
        public IssueLinkIndex(IEnumerable<IIssueLinkStrategy> strategies)
        {
            this.strategies = strategies.ToList();
        }

        /// <summary>
        /// Determines what <paramref name="issue"/> refers to and links it to the nodes of the
        /// graph currently shown. Replaces an issue with the same <see cref="Issue.Id"/>.
        /// </summary>
        /// <param name="issue">The issue to be added.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Task completing when the issue has been added.</returns>
        public async UniTask AddAsync(Issue issue, CancellationToken cancellationToken = default)
        {
            List<NodeReference> references = new();
            foreach (IIssueLinkStrategy strategy in strategies)
            {
                references.AddRange(await strategy.FindReferencesAsync(issue, cancellationToken));
            }
            issues[issue.Id] = (issue, references);
            linksByIssue[issue.Id] = ComputeLinks(issue, references);
        }

        /// <summary>
        /// Links all issues to the nodes of <paramref name="graph"/>. To be called whenever
        /// the city shows another graph or the graph shown has changed.
        /// </summary>
        /// <param name="graph">The graph currently shown.</param>
        /// <param name="revisions">All graphs of an evolution city, which may include
        /// <paramref name="graph"/>; null for other kinds of cities.</param>
        /// <exception cref="ArgumentNullException">If <paramref name="graph"/> is null.</exception>
        public void Show(Graph graph, IEnumerable<Graph> revisions = null)
        {
            if (graph == null)
            {
                throw new ArgumentNullException(nameof(graph));
            }
            // The graph may have been edited since it was last shown.
            resolvers.Remove(graph);
            shown = ResolverFor(graph);
            shownNodeIDs = graph.Nodes().Select(node => node.ID).ToHashSet();
            otherRevisions = (revisions ?? Enumerable.Empty<Graph>())
                .Where(revision => !ReferenceEquals(revision, graph))
                .Select(ResolverFor)
                .ToList();

            foreach ((Issue issue, IList<NodeReference> references) in issues.Values)
            {
                linksByIssue[issue.Id] = ComputeLinks(issue, references);
            }
            return;

            NodeReferenceResolver ResolverFor(Graph key)
            {
                return resolvers.GetValue(key, revision => new NodeReferenceResolver(revision));
            }
        }

        /// <summary>
        /// Returns the links of <paramref name="issue"/> to nodes of the graph currently shown.
        /// There may be several links to the same node for different reasons.
        /// </summary>
        /// <param name="issue">The issue.</param>
        /// <returns>The links; empty if the issue was not added.</returns>
        public IReadOnlyList<IssueLink> LinksOf(Issue issue)
        {
            return linksByIssue.TryGetValue(issue.Id, out List<IssueLink> links) ? links : Array.Empty<IssueLink>();
        }

        /// <summary>
        /// Returns the links of all added issues to the node with ID <paramref name="nodeID"/>
        /// in the graph currently shown.
        /// </summary>
        /// <param name="nodeID">The ID of the node.</param>
        /// <returns>The links; may be empty.</returns>
        public IReadOnlyList<IssueLink> LinksTo(string nodeID)
        {
            return linksByIssue.Values.SelectMany(links => links).Where(link => link.NodeID == nodeID).ToList();
        }

        /// <summary>
        /// Returns the IDs of the nodes <paramref name="issue"/> is linked to in other revisions
        /// of an evolution city, but that do not exist in the graph currently shown.
        /// </summary>
        /// <param name="issue">The issue.</param>
        /// <returns>The IDs in alphabetical order; may be empty.</returns>
        public IReadOnlyList<string> MissingNodesOf(Issue issue)
        {
            if (!issues.TryGetValue(issue.Id, out (Issue Issue, IList<NodeReference> References) entry))
            {
                return Array.Empty<string>();
            }
            return otherRevisions.SelectMany(revision => entry.References.SelectMany(revision.Resolve))
                                 .Select(node => node.ID)
                                 .Where(id => !shownNodeIDs.Contains(id))
                                 .Distinct()
                                 .OrderBy(id => id, StringComparer.Ordinal)
                                 .ToList();
        }

        /// <summary>
        /// Returns the links of <paramref name="issue"/> to the nodes of the graph currently shown.
        /// </summary>
        /// <param name="issue">The issue.</param>
        /// <param name="references">What <paramref name="issue"/> refers to.</param>
        /// <returns>The links, each reason only once per node; empty if no graph is shown.</returns>
        private List<IssueLink> ComputeLinks(Issue issue, IEnumerable<NodeReference> references)
        {
            List<IssueLink> result = new();
            if (shown == null)
            {
                return result;
            }
            HashSet<(string, string)> known = new();
            foreach (NodeReference reference in references)
            {
                foreach (Node node in shown.Resolve(reference))
                {
                    IssueLink link = new(issue, node.ID, reference);
                    if (known.Add((link.NodeID, link.Reason)))
                    {
                        result.Add(link);
                    }
                }
            }
            return result;
        }
    }
}
