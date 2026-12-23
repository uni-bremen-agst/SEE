using System;
using System.Collections.Generic;

namespace SEE.VCS
{
    /// <summary>
    /// Which nodes of a BranchCity stay as they are when the city is shown as seen
    /// by one branch, and which are hidden or grayed: the files of the branch, the
    /// files it would conflict in, and the nodes containing any of them.
    /// </summary>
    /// <remarks>
    /// Pure logic, independent of Unity, so that it can be tested on its own. A
    /// node is known by its ID, which for a file is its path, as for the game node
    /// named after it.
    /// </remarks>
    public sealed class BranchViewSelection
    {
        /// <summary>
        /// The files of the branch and the files it would conflict in that have a
        /// node.
        /// </summary>
        public IReadOnlyCollection<string> KeptFiles { get; }

        /// <summary>
        /// The nodes that stay as they are: <see cref="KeptFiles"/>, every node that
        /// contains one of them, and the roots, the plate of the city included.
        /// </summary>
        public IReadOnlyCollection<string> KeptNodes { get; }

        /// <summary>
        /// The nodes not kept whose parent is kept: hiding these hides all nodes not
        /// kept, every other one lying beneath one of them.
        /// </summary>
        public IReadOnlyCollection<string> TopmostOthers { get; }

        /// <summary>
        /// The nodes not kept, <see cref="TopmostOthers"/> and all beneath them.
        /// </summary>
        public IReadOnlyCollection<string> Others { get; }

        /// <summary>
        /// How many files of the branch have no node, such as those the branch
        /// adds, which the city may not show.
        /// </summary>
        public int BranchFilesWithoutNode { get; }

        /// <summary>
        /// How many files the branch would conflict in have no node.
        /// </summary>
        public int ConflictFilesWithoutNode { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="keptFiles">The kept files.</param>
        /// <param name="keptNodes">The kept nodes.</param>
        /// <param name="topmostOthers">The topmost nodes not kept.</param>
        /// <param name="others">The nodes not kept.</param>
        /// <param name="branchFilesWithoutNode">The files of the branch without a node.</param>
        /// <param name="conflictFilesWithoutNode">The conflicting files without a node.</param>
        private BranchViewSelection(IReadOnlyCollection<string> keptFiles, IReadOnlyCollection<string> keptNodes,
                                    IReadOnlyCollection<string> topmostOthers, IReadOnlyCollection<string> others,
                                    int branchFilesWithoutNode, int conflictFilesWithoutNode)
        {
            KeptFiles = keptFiles;
            KeptNodes = keptNodes;
            TopmostOthers = topmostOthers;
            Others = others;
            BranchFilesWithoutNode = branchFilesWithoutNode;
            ConflictFilesWithoutNode = conflictFilesWithoutNode;
        }

        /// <summary>
        /// Works out the selection.
        /// </summary>
        /// <param name="parentOf">The ID of the parent of every node, by the ID of the
        /// node; null for a root.</param>
        /// <param name="branchFiles">The files of the branch; none for a branch
        /// merged already.</param>
        /// <param name="conflictFiles">The files the branch would conflict in, which
        /// are kept whether files of the branch or not.</param>
        /// <returns>The selection.</returns>
        /// <exception cref="ArgumentNullException">Thrown if any argument is null.</exception>
        public static BranchViewSelection Compute(IReadOnlyDictionary<string, string> parentOf,
                                                  IEnumerable<string> branchFiles,
                                                  IEnumerable<string> conflictFiles)
        {
            if (parentOf == null)
            {
                throw new ArgumentNullException(nameof(parentOf));
            }
            if (branchFiles == null || conflictFiles == null)
            {
                throw new ArgumentNullException(branchFiles == null ? nameof(branchFiles) : nameof(conflictFiles));
            }

            HashSet<string> keptFiles = new(StringComparer.Ordinal);
            HashSet<string> keptNodes = new(StringComparer.Ordinal);
            int branchFilesWithoutNode = Keep(branchFiles);
            int conflictFilesWithoutNode = Keep(conflictFiles);
            foreach (KeyValuePair<string, string> node in parentOf)
            {
                if (node.Value == null)
                {
                    keptNodes.Add(node.Key);
                }
            }

            HashSet<string> topmostOthers = new(StringComparer.Ordinal);
            HashSet<string> others = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> node in parentOf)
            {
                if (keptNodes.Contains(node.Key))
                {
                    continue;
                }
                others.Add(node.Key);
                // A node whose parent is unknown is treated as topmost, too, so that
                // it is hidden all the same.
                if (node.Value == null || keptNodes.Contains(node.Value) || !parentOf.ContainsKey(node.Value))
                {
                    topmostOthers.Add(node.Key);
                }
            }
            return new BranchViewSelection(keptFiles, keptNodes, topmostOthers, others,
                                           branchFilesWithoutNode, conflictFilesWithoutNode);

            // Keeps every one of files that has a node and all that contain it;
            // returns how many have no node.
            int Keep(IEnumerable<string> files)
            {
                int withoutNode = 0;
                foreach (string file in files)
                {
                    if (file == null || !parentOf.ContainsKey(file))
                    {
                        withoutNode++;
                        continue;
                    }
                    keptFiles.Add(file);
                    // Up to a root or to a node kept already, whose ancestors are
                    // kept, too.
                    string current = file;
                    while (current != null && keptNodes.Add(current))
                    {
                        parentOf.TryGetValue(current, out current);
                    }
                }
                return withoutNode;
            }
        }
    }
}
