using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Tells which of the branches a BranchCity selects take part in its trial
    /// merges: those with a recent commit, without those merged already.
    /// </summary>
    /// <remarks>
    /// A branch is active if its last commit is recent enough. An active branch is
    /// merged if its tip is an ancestor of the tip of the default branch, or that
    /// tip itself. The default branch is always active and never counts as merged.
    ///
    /// Two consequences of telling merged branches by their tips alone:
    /// <list type="bullet">
    /// <item><description>A branch merged by a squash or a rebase is not detected:
    /// its changes are in the default branch, but under other commits, so that its
    /// own tip is no ancestor. It stays in the lists.</description></item>
    /// <item><description>A new branch without a commit of its own counts as merged:
    /// its tip is a commit of the default branch. It is listed once it has a first
    /// commit.</description></item>
    /// </list>
    ///
    /// Without a default branch, that is, if origin/HEAD is not set or refers to a
    /// branch the city does not select, no branch counts as merged.
    /// </remarks>
    public sealed class ActiveBranchSelection
    {
        /// <summary>
        /// A branch the city selects, as read once.
        /// </summary>
        public sealed class Branch
        {
            /// <summary>
            /// The friendly name, e.g. <c>origin/master</c>.
            /// </summary>
            public string Name { get; }

            /// <summary>
            /// The SHA of the tip.
            /// </summary>
            public string Sha { get; }

            /// <summary>
            /// Whether origin/HEAD refers to this branch.
            /// </summary>
            public bool IsDefault { get; }

            /// <summary>
            /// When the tip was committed.
            /// </summary>
            public DateTimeOffset When { get; }

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="name">The friendly name.</param>
            /// <param name="sha">The SHA of the tip.</param>
            /// <param name="isDefault">Whether origin/HEAD refers to this branch.</param>
            /// <param name="when">When the tip was committed.</param>
            public Branch(string name, string sha, bool isDefault, DateTimeOffset when)
            {
                Name = name;
                Sha = sha;
                IsDefault = isDefault;
                When = when;
            }
        }

        /// <summary>
        /// The branches that take part, in the order given.
        /// </summary>
        public IReadOnlyList<Branch> Active { get; }

        /// <summary>
        /// The names of the branches left out because they are merged, in the order
        /// given; empty if merged branches are to take part.
        /// </summary>
        public IReadOnlyList<string> MergedLeftOut { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="active">The branches that take part.</param>
        /// <param name="mergedLeftOut">The names of the merged branches left out.</param>
        private ActiveBranchSelection(IReadOnlyList<Branch> active, IReadOnlyList<string> mergedLeftOut)
        {
            Active = active;
            MergedLeftOut = mergedLeftOut;
        }

        /// <summary>
        /// Tells which of <paramref name="branches"/> take part.
        /// </summary>
        /// <param name="branches">The branches the city selects.</param>
        /// <param name="oldest">The earliest date the last commit of an active branch may have.</param>
        /// <param name="includeMerged">Whether merged branches take part, too.</param>
        /// <param name="isAncestor">Whether the commit with the SHA given first is an ancestor
        /// of the one given second, or the same. Asked for active branches only, and not at
        /// all if merged branches take part, as the answer takes time.</param>
        /// <returns>The branches that take part and those left out.</returns>
        /// <exception cref="ArgumentNullException">Thrown if <paramref name="branches"/> or
        /// <paramref name="isAncestor"/> is null.</exception>
        public static ActiveBranchSelection Compute(IReadOnlyCollection<Branch> branches, DateTimeOffset oldest,
                                                    bool includeMerged, Func<string, string, bool> isAncestor)
        {
            if (branches == null)
            {
                throw new ArgumentNullException(nameof(branches));
            }
            if (isAncestor == null)
            {
                throw new ArgumentNullException(nameof(isAncestor));
            }

            string defaultSha = null;
            foreach (Branch branch in branches)
            {
                if (branch.IsDefault)
                {
                    defaultSha = branch.Sha;
                }
            }

            List<Branch> active = new();
            List<string> mergedLeftOut = new();
            foreach (Branch branch in branches)
            {
                if (branch.IsDefault)
                {
                    active.Add(branch);
                }
                else if (branch.When >= oldest)
                {
                    if (!includeMerged && defaultSha != null && isAncestor(branch.Sha, defaultSha))
                    {
                        mergedLeftOut.Add(branch.Name);
                    }
                    else
                    {
                        active.Add(branch);
                    }
                }
            }
            return new ActiveBranchSelection(active, mergedLeftOut);
        }
    }
}
