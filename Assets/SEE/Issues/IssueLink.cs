namespace SEE.Issues
{
    /// <summary>
    /// A link between an issue and a node of a code city, including the reason for it.
    /// </summary>
    public class IssueLink
    {
        /// <summary>
        /// The linked issue.
        /// </summary>
        public Issue Issue { get; }

        /// <summary>
        /// The ID of the linked node.
        /// </summary>
        public string NodeID { get; }

        /// <summary>
        /// The reference that gave rise to this link.
        /// </summary>
        public NodeReference Reference { get; }

        /// <summary>
        /// Why the issue is linked to the node, as shown to users.
        /// </summary>
        public string Reason => $"{Reference.Strategy}: {Reference.Evidence}";

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="issue">The linked issue.</param>
        /// <param name="nodeID">The ID of the linked node.</param>
        /// <param name="reference">The reference that gave rise to the link.</param>
        public IssueLink(Issue issue, string nodeID, NodeReference reference)
        {
            Issue = issue;
            NodeID = nodeID;
            Reference = reference;
        }
    }
}
