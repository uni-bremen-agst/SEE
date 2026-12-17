namespace SEE.Issues
{
    /// <summary>
    /// Something an issue refers to that may be represented by nodes of a code city.
    /// </summary>
    /// <remarks>
    /// A reference does not depend on a particular graph. Hence, the references of an
    /// issue need to be determined only once and can then be resolved against every
    /// revision of an evolution city; see <see cref="NodeReferenceResolver"/>.
    /// </remarks>
    public class NodeReference
    {
        /// <summary>
        /// How <see cref="Value"/> is to be matched against the nodes of a graph.
        /// </summary>
        public NodeReferenceKind Kind { get; }

        /// <summary>
        /// The path or name referred to.
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// The name of the strategy that found this reference
        /// (see <see cref="IIssueLinkStrategy.Name"/>).
        /// </summary>
        public string Strategy { get; }

        /// <summary>
        /// Human-readable description of where the reference was found.
        /// </summary>
        public string Evidence { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="kind">How <paramref name="value"/> is to be matched.</param>
        /// <param name="value">The path or name referred to.</param>
        /// <param name="strategy">The name of the strategy that found the reference.</param>
        /// <param name="evidence">Where the reference was found.</param>
        public NodeReference(NodeReferenceKind kind, string value, string strategy, string evidence)
        {
            Kind = kind;
            Value = value;
            Strategy = strategy;
            Evidence = evidence;
        }
    }
}
