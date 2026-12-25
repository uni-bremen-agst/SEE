using System;
using System.Collections.Generic;
using System.Linq;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// In which order the files of a branch are considered for having their name shown all the
    /// time in the focus view, and how they are called.
    /// </summary>
    /// <remarks>
    /// Pure logic without any effect on the scene, so that it can be tested on its own. How many of
    /// the files are named depends on the space on the screen; see <see cref="LabelPlacement"/>.
    /// </remarks>
    internal static class LabelChoice
    {
        /// <summary>
        /// A file to be named.
        /// </summary>
        internal readonly struct Choice
        {
            /// <summary>
            /// The path of the file.
            /// </summary>
            internal readonly string Path;

            /// <summary>
            /// The text to be shown.
            /// </summary>
            internal readonly string Text;

            /// <summary>
            /// Whether the branch would conflict in the file.
            /// </summary>
            internal readonly bool IsConflicting;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="path">The path of the file.</param>
            /// <param name="text">The text to be shown.</param>
            /// <param name="isConflicting">Whether the branch would conflict in the file.</param>
            internal Choice(string path, string text, bool isConflicting)
            {
                Path = path;
                Text = text;
                IsConflicting = isConflicting;
            }
        }

        /// <summary>
        /// All files, the most important first: the conflicting ones, then the others, each with
        /// the most lines added and deleted in the branch first.
        /// </summary>
        /// <param name="files">The paths of the files that have a visible building.</param>
        /// <param name="isConflicting">Whether the branch would conflict in a file.</param>
        /// <param name="lines">The number of lines added and deleted in a file.</param>
        /// <returns>The files.</returns>
        internal static IReadOnlyList<Choice> Choose(IEnumerable<string> files, Func<string, bool> isConflicting,
                                                     Func<string, int> lines)
        {
            List<string> conflicting = new();
            List<string> others = new();
            foreach (string file in files)
            {
                if (isConflicting(file))
                {
                    conflicting.Add(file);
                }
                else
                {
                    others.Add(file);
                }
            }
            conflicting.Sort(ByLines);
            others.Sort(ByLines);

            List<string> sorted = new(conflicting);
            sorted.AddRange(others);
            // Only files of the same name can be mistaken for one another.
            ILookup<string, string> byName = sorted.ToLookup(file => file[(file.LastIndexOf('/') + 1)..]);
            List<Choice> result = new();
            foreach (string file in sorted)
            {
                string name = ShortName(file, byName[file[(file.LastIndexOf('/') + 1)..]]);
                result.Add(new Choice(file, name, result.Count < conflicting.Count));
            }
            return result;

            int ByLines(string left, string right)
            {
                int difference = lines(right).CompareTo(lines(left));
                return difference != 0 ? difference : string.CompareOrdinal(left, right);
            }
        }

        /// <summary>
        /// The name of a file with as many of its directories as are needed to tell it from
        /// all others.
        /// </summary>
        /// <param name="file">The path of the file.</param>
        /// <param name="others">The paths of all files, <paramref name="file"/> included or not.</param>
        /// <returns>The name.</returns>
        internal static string ShortName(string file, IEnumerable<string> others)
        {
            int start = file.LastIndexOf('/') + 1;
            while (start > 0 && IsAmbiguous(file[start..]))
            {
                start = start < 2 ? 0 : file.LastIndexOf('/', start - 2) + 1;
            }
            return file[start..];

            bool IsAmbiguous(string name)
            {
                foreach (string other in others)
                {
                    if (other != file && (other == name || other.EndsWith("/" + name, StringComparison.Ordinal)))
                    {
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
