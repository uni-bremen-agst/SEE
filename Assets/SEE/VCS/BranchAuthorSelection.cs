using SEE.GraphProviders.VCS;
using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Which author spheres of a BranchCity stay visible when the city is shown as
    /// seen by one branch, and which of their files they are linked to: the authors
    /// of the commits of the branch, linked to the visible files they changed there.
    /// </summary>
    /// <remarks>
    /// Pure logic, independent of Unity, so that it can be tested on its own.
    ///
    /// An author is known by the text <see cref="FileAuthor.ToString"/> gives, after
    /// the .mailmap: the city names its spheres so, and
    /// <see cref="BranchSummaryAnalysis"/> its authors. Both are read through
    /// <see cref="FileAuthor"/>, which trims the name and the address, before they
    /// are compared. An author of the branch has no sphere if none of their commits
    /// within the period of the city touches a file within its scope.
    /// </remarks>
    public sealed class BranchAuthorSelection
    {
        /// <summary>
        /// A line to be drawn from the sphere of an author to a file.
        /// </summary>
        public sealed class Link
        {
            /// <summary>
            /// The author, as their sphere names them.
            /// </summary>
            public string Author { get; }

            /// <summary>
            /// The path of the file.
            /// </summary>
            public string File { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="author">The author, as their sphere names them.</param>
            /// <param name="file">The path of the file.</param>
            internal Link(string author, string file)
            {
                Author = author;
                File = file;
            }
        }

        /// <summary>
        /// The authors whose spheres stay visible, as the spheres name them.
        /// </summary>
        public IReadOnlyCollection<string> VisibleAuthors { get; }

        /// <summary>
        /// The lines to be drawn, sorted by file and author.
        /// </summary>
        public IReadOnlyList<Link> Links { get; }

        /// <summary>
        /// The authors of the branch who have no sphere, sorted.
        /// </summary>
        public IReadOnlyList<string> AuthorsWithoutSphere { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="visibleAuthors">The authors whose spheres stay visible.</param>
        /// <param name="links">The lines to be drawn.</param>
        /// <param name="authorsWithoutSphere">The authors of the branch without a sphere.</param>
        private BranchAuthorSelection(IReadOnlyCollection<string> visibleAuthors, IReadOnlyList<Link> links,
                                      IReadOnlyList<string> authorsWithoutSphere)
        {
            VisibleAuthors = visibleAuthors;
            Links = links;
            AuthorsWithoutSphere = authorsWithoutSphere;
        }

        /// <summary>
        /// Works out the selection.
        /// </summary>
        /// <param name="sphereAuthors">The authors the spheres of the city stand for,
        /// as they name them.</param>
        /// <param name="branchAuthors">The authors of all commits of the branch;
        /// see <see cref="BranchSummary.Authors"/>.</param>
        /// <param name="authorsByFile">The authors of every file of the branch; see
        /// <see cref="BranchSummary.AuthorsByFile"/>.</param>
        /// <param name="visibleFiles">The files whose game nodes stay visible.</param>
        /// <returns>The selection.</returns>
        /// <exception cref="ArgumentNullException">Thrown if any argument is null.</exception>
        public static BranchAuthorSelection Compute(IEnumerable<string> sphereAuthors,
                                                    IEnumerable<string> branchAuthors,
                                                    IReadOnlyDictionary<string, IReadOnlyList<string>> authorsByFile,
                                                    IReadOnlyCollection<string> visibleFiles)
        {
            if (sphereAuthors == null || branchAuthors == null)
            {
                throw new ArgumentNullException(sphereAuthors == null ? nameof(sphereAuthors) : nameof(branchAuthors));
            }
            if (authorsByFile == null || visibleFiles == null)
            {
                throw new ArgumentNullException(authorsByFile == null ? nameof(authorsByFile) : nameof(visibleFiles));
            }

            // The sphere of every author, by the author read through FileAuthor.
            Dictionary<string, string> sphereOf = new(StringComparer.Ordinal);
            foreach (string sphereAuthor in sphereAuthors)
            {
                if (sphereAuthor != null)
                {
                    sphereOf[Normalized(sphereAuthor)] = sphereAuthor;
                }
            }

            HashSet<string> visibleAuthors = new(StringComparer.Ordinal);
            SortedSet<string> withoutSphere = new(StringComparer.Ordinal);
            foreach (string branchAuthor in branchAuthors)
            {
                if (branchAuthor == null)
                {
                    continue;
                }
                if (sphereOf.TryGetValue(Normalized(branchAuthor), out string sphereAuthor))
                {
                    visibleAuthors.Add(sphereAuthor);
                }
                else
                {
                    withoutSphere.Add(branchAuthor);
                }
            }

            SortedSet<string> files = new(visibleFiles, StringComparer.Ordinal);
            List<Link> links = new();
            foreach (string file in files)
            {
                if (!authorsByFile.TryGetValue(file, out IReadOnlyList<string> authorsOfFile))
                {
                    continue;
                }
                SortedSet<string> linked = new(StringComparer.Ordinal);
                foreach (string author in authorsOfFile)
                {
                    if (author != null && sphereOf.TryGetValue(Normalized(author), out string sphereAuthor)
                        && visibleAuthors.Contains(sphereAuthor))
                    {
                        linked.Add(sphereAuthor);
                    }
                }
                foreach (string sphereAuthor in linked)
                {
                    links.Add(new Link(sphereAuthor, file));
                }
            }
            return new BranchAuthorSelection(visibleAuthors, links, new List<string>(withoutSphere));
        }

        /// <summary>
        /// <paramref name="author"/> read through <see cref="FileAuthor"/>, as the
        /// city reads the authors of its spheres; trimmed as it is if it cannot be
        /// read so.
        /// </summary>
        /// <param name="author">The author, as Name&lt;Email&gt;.</param>
        /// <returns>The author as <see cref="FileAuthor.ToString"/> gives it.</returns>
        internal static string Normalized(string author)
        {
            try
            {
                return new FileAuthor(author).ToString();
            }
            catch (ArgumentException)
            {
                return author.Trim();
            }
        }
    }
}
