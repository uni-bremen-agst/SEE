using LibGit2Sharp;
using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// The outcome of a trial merge of two branches of a git repository: whether
    /// merging them would conflict, and in which files.
    /// </summary>
    /// <remarks>
    /// The merge is carried out by libgit2 on a transient index held in memory,
    /// which is discarded afterwards. HEAD, the index, the working tree and the
    /// references of the repository are left as they are.
    ///
    /// The object database is not guaranteed to be left as it is, though:
    /// libgit2 may write unreferenced objects into .git/objects, for instance
    /// the content of a file it has merged without conflict. No reference
    /// points at them, and git gc eventually removes them.
    ///
    /// Renames are detected (<see cref="MergeOptionsBase.FindRenames"/> is true
    /// by default). Where one branch renames a file and modifies it and the
    /// other modifies the same lines under the former name, the merge conflicts,
    /// and the file is listed once, under its new name, whichever branch renamed
    /// it, as git merge-tree lists it. libgit2 by itself would yield it twice:
    /// it groups the conflicting entries of the index by path, so the entry of
    /// the renaming side, under the new name, makes one conflict, and the
    /// entries of the ancestor and of the other side, under the former name,
    /// make another. The name entries of the index
    /// (<see cref="ConflictCollection.Names"/>) record which names belong
    /// together; the former name is dropped in favour of the new ones there.
    /// Where both branches rename the file differently, both new names are
    /// listed.
    /// </remarks>
    public sealed class TrialMerge
    {
        /// <summary>
        /// Whether merging the two branches would conflict.
        /// </summary>
        public bool HasConflicts => ConflictingPaths.Count > 0;

        /// <summary>
        /// The paths of the files the merge would conflict in, relative to the
        /// root of the repository, separated by <c>/</c>, sorted and each listed
        /// once. Empty where the merge would not conflict.
        /// </summary>
        public IReadOnlyList<string> ConflictingPaths { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="conflictingPaths">The paths of the conflicting files.</param>
        private TrialMerge(IReadOnlyList<string> conflictingPaths)
        {
            ConflictingPaths = conflictingPaths;
        }

        /// <summary>
        /// Merges the tips of the branches <paramref name="ours"/> and
        /// <paramref name="theirs"/> of <paramref name="repository"/> in memory
        /// and reports whether that would conflict, and where.
        /// </summary>
        /// <param name="repository">The repository holding both branches.</param>
        /// <param name="ours">The name of the branch merged into, e.g. <c>master</c>
        /// or <c>origin/master</c>.</param>
        /// <param name="theirs">The name of the branch to be merged.</param>
        /// <returns>The outcome of the trial merge.</returns>
        /// <exception cref="ArgumentNullException">Thrown if any argument is null.</exception>
        /// <exception cref="ArgumentException">Thrown if <paramref name="repository"/>
        /// has no branch named <paramref name="ours"/> or <paramref name="theirs"/>.</exception>
        public static TrialMerge Run(Repository repository, string ours, string theirs)
        {
            if (repository == null)
            {
                throw new ArgumentNullException(nameof(repository));
            }
            return Run(repository, TipOf(repository, ours, nameof(ours)),
                       TipOf(repository, theirs, nameof(theirs)));
        }

        /// <summary>
        /// Merges the commits <paramref name="ours"/> and <paramref name="theirs"/>
        /// of <paramref name="repository"/> in memory and reports whether that
        /// would conflict, and where.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="Run(Repository, string, string)"/>, this does not
        /// look up any branch, so that the outcome does not depend on where the
        /// branches point by the time it is called.
        /// </remarks>
        /// <param name="repository">The repository holding both commits.</param>
        /// <param name="ours">The commit merged into.</param>
        /// <param name="theirs">The commit to be merged.</param>
        /// <returns>The outcome of the trial merge.</returns>
        /// <exception cref="ArgumentNullException">Thrown if any argument is null.</exception>
        public static TrialMerge Run(Repository repository, Commit ours, Commit theirs)
        {
            if (repository == null)
            {
                throw new ArgumentNullException(nameof(repository));
            }
            if (ours == null)
            {
                throw new ArgumentNullException(nameof(ours));
            }
            if (theirs == null)
            {
                throw new ArgumentNullException(nameof(theirs));
            }

            SortedSet<string> paths = new(StringComparer.Ordinal);
            // FailOnConflict stays false, so that libgit2 goes on after the first
            // conflict and the index holds all of them.
            using (TransientIndex index = repository.ObjectDatabase.MergeCommitsIntoIndex
                       (ours, theirs, new MergeTreeOptions()))
            {
                foreach (Conflict conflict in index.Conflicts)
                {
                    paths.Add(PathOf(conflict));
                }
                FoldRenames(index.Conflicts.Names, paths);
            }
            return new TrialMerge(new List<string>(paths));
        }

        /// <summary>
        /// Lists every renamed file among <paramref name="paths"/> under its new
        /// name alone, as <paramref name="names"/> states the renames.
        /// </summary>
        /// <remarks>
        /// A name entry holds the path of the file in the ancestor and on either
        /// side. Where a side names the file differently from the ancestor, that
        /// side renamed it: the name in the ancestor is dropped, and the names the
        /// sides gave it are kept. An entry is only taken into account if its
        /// names are among the conflicting paths in the first place.
        /// </remarks>
        /// <param name="names">The name entries of the merged index.</param>
        /// <param name="paths">The conflicting paths; altered in place.</param>
        private static void FoldRenames(IEnumerable<IndexNameEntry> names, SortedSet<string> paths)
        {
            foreach (IndexNameEntry name in names)
            {
                if (name.Ancestor == null || !paths.Contains(name.Ancestor))
                {
                    continue;
                }
                bool renamedByOurs = name.Ours != null && name.Ours != name.Ancestor;
                bool renamedByTheirs = name.Theirs != null && name.Theirs != name.Ancestor;
                if (renamedByOurs || renamedByTheirs)
                {
                    paths.Remove(name.Ancestor);
                    if (renamedByOurs)
                    {
                        paths.Add(name.Ours);
                    }
                    if (renamedByTheirs)
                    {
                        paths.Add(name.Theirs);
                    }
                }
            }
        }

        /// <summary>
        /// The commit the branch <paramref name="branchName"/> of
        /// <paramref name="repository"/> points at.
        /// </summary>
        /// <param name="repository">The repository holding the branch.</param>
        /// <param name="branchName">The name of the branch.</param>
        /// <param name="parameterName">The name of the parameter the branch name was
        /// passed as, for the exception.</param>
        /// <returns>The tip of the branch.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="branchName"/>
        /// is null.</exception>
        /// <exception cref="ArgumentException">Thrown if there is no such branch.</exception>
        private static Commit TipOf(Repository repository, string branchName, string parameterName)
        {
            if (branchName == null)
            {
                throw new ArgumentNullException(parameterName);
            }
            Branch branch = repository.Branches[branchName];
            // A branch whose tip is null has no commit yet: there is nothing to merge.
            if (branch == null || branch.Tip == null)
            {
                throw new ArgumentException
                    ($"The repository at {repository.Info.Path} has no branch named '{branchName}'.",
                     parameterName);
            }
            return branch.Tip;
        }

        /// <summary>
        /// The path of the file <paramref name="conflict"/> is about.
        /// </summary>
        /// <remarks>
        /// Where a file is deleted on one side and modified on the other, the
        /// entry of the side that deleted it is null, hence the first entry that
        /// is not null is taken. Where the file is renamed, the paths may differ;
        /// ours is preferred. As stated in the remarks on this class, a renamed
        /// file in conflict yields two conflicts, one under each name, which
        /// <see cref="FoldRenames"/> reduces to the new name.
        /// </remarks>
        /// <param name="conflict">The conflict.</param>
        /// <returns>The path of the conflicting file.</returns>
        private static string PathOf(Conflict conflict)
        {
            IndexEntry entry = conflict.Ours ?? conflict.Theirs ?? conflict.Ancestor;
            return entry.Path;
        }
    }
}
