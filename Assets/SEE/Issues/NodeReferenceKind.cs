namespace SEE.Issues
{
    /// <summary>
    /// How the <see cref="NodeReference.Value"/> of a <see cref="NodeReference"/> is to
    /// be matched against the nodes of a graph.
    /// </summary>
    public enum NodeReferenceKind
    {
        /// <summary>
        /// A path or file name as written by a person. It may be incomplete, e.g.,
        /// "City/SEECity.cs" for "Assets/SEE/Game/City/SEECity.cs", or have additional
        /// leading parts, e.g., because it was taken from a URL.
        /// </summary>
        MentionedPath,

        /// <summary>
        /// The complete path of a file relative to the root of the version control repository.
        /// </summary>
        RepositoryPath,

        /// <summary>
        /// The qualified name of a type or member. Leading segments may be missing,
        /// e.g., "SEECity.LoadData".
        /// </summary>
        QualifiedName,

        /// <summary>
        /// The unqualified name of a type or member, e.g., "SEECity".
        /// </summary>
        SimpleName
    }
}
