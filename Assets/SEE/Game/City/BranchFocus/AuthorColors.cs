using SEE.Graphs;
using SEE.VCS;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// The colors of the authors of a branch in the focus view.
    /// </summary>
    /// <remarks>
    /// Nothing here has any effect on the scene, so that it can be tested on its own.
    /// A color never tells an author alone: the name is always shown with it.
    ///
    /// An author has the same color for every branch, as far as possible: it follows from their
    /// rank among all authors of the city. Only if two authors of a branch would have the same
    /// color, one of them gets another one there.
    /// </remarks>
    internal static class AuthorColors
    {
        /// <summary>
        /// The colors in the order of the ranks of the authors. They can be told apart by people
        /// with any type of color blindness and differ from the colors the city uses already: green,
        /// red and blue of the antennas, white to red of the buildings, magenta of the conflicts.
        /// </summary>
        internal static readonly IReadOnlyList<Color> Palette = new[]
        {
            FromHex(0xFFD166), // yellow
            FromHex(0x8C6BFF), // violet
            FromHex(0x00A08A), // teal
            FromHex(0xFF8C1A), // orange
            FromHex(0x5BC8F5), // sky blue
            FromHex(0xB07A2A)  // brown
        };

        /// <summary>
        /// The color of all authors for whom the <see cref="Palette"/> does not suffice.
        /// </summary>
        internal static readonly Color Others = FromHex(0x9AA3B5);

        /// <summary>
        /// An author of a branch.
        /// </summary>
        internal readonly struct Entry
        {
            /// <summary>
            /// The author as <see cref="BranchAuthorSelection.Normalized"/>.
            /// </summary>
            internal readonly string Author;

            /// <summary>
            /// How many files of the branch the author has changed there.
            /// </summary>
            internal readonly int Files;

            /// <summary>
            /// The color.
            /// </summary>
            internal readonly Color Color;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="author">The author.</param>
            /// <param name="files">How many files the author has changed.</param>
            /// <param name="color">The color.</param>
            internal Entry(string author, int files, Color color)
            {
                Author = author;
                Files = files;
                Color = color;
            }
        }

        /// <summary>
        /// The authors of the chosen branch of <paramref name="city"/> with their colors, those
        /// with the most files first.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <returns>The authors.</returns>
        internal static IReadOnlyList<Entry> Of(BranchCity city)
        {
            List<string> authorsOfFiles = new();
            if (city.LoadedGraph != null)
            {
                foreach (Node node in city.LoadedGraph.Nodes())
                {
                    if (node.TryGetString(Graphs.VCS.AuthorsAttributeName, out string authors))
                    {
                        authorsOfFiles.Add(authors);
                    }
                }
            }
            return Of(city.SelectedBranchSummary, Ranks(authorsOfFiles));
        }

        /// <summary>
        /// The ranks of all authors of the city: those who have changed the most files come first,
        /// and among equals the order of the names decides.
        /// </summary>
        /// <remarks>
        /// The number of commits would be another measure of how active an author is, but
        /// the city only knows the number of commits of every file, not that of every author.
        /// </remarks>
        /// <param name="authorsOfFiles">For every file its authors, separated by commas.</param>
        /// <returns>The rank, starting at 0, by author as <see cref="BranchAuthorSelection.Normalized"/>.</returns>
        internal static IReadOnlyDictionary<string, int> Ranks(IEnumerable<string> authorsOfFiles)
        {
            // Normalized only afterwards, because that is slow and there are few authors but many files.
            Dictionary<string, int> filesByText = new(StringComparer.Ordinal);
            foreach (string authorsOfFile in authorsOfFiles)
            {
                foreach (string author in authorsOfFile.Split(','))
                {
                    filesByText.TryGetValue(author, out int count);
                    filesByText[author] = count + 1;
                }
            }
            Dictionary<string, int> files = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> author in filesByText)
            {
                string normalized = BranchAuthorSelection.Normalized(author.Key);
                files.TryGetValue(normalized, out int count);
                files[normalized] = count + author.Value;
            }

            Dictionary<string, int> result = new(StringComparer.Ordinal);
            foreach (string author in MostFilesFirst(files))
            {
                result[author] = result.Count;
            }
            return result;
        }

        /// <summary>
        /// The authors of a branch with their colors, those with the most files first.
        /// </summary>
        /// <param name="summary">The summary of the branch; may be null.</param>
        /// <param name="ranks">The ranks of the authors of the city; see <see cref="Ranks"/>.</param>
        /// <returns>The authors; the same for the same arguments.</returns>
        internal static IReadOnlyList<Entry> Of(BranchSummary summary, IReadOnlyDictionary<string, int> ranks)
        {
            List<Entry> result = new();
            if (summary == null)
            {
                return result;
            }
            Dictionary<string, int> files = new(StringComparer.Ordinal);
            foreach (string author in summary.Authors)
            {
                files[BranchAuthorSelection.Normalized(author)] = 0;
            }
            foreach (IReadOnlyList<string> authorsOfFile in summary.AuthorsByFile.Values)
            {
                foreach (string author in authorsOfFile)
                {
                    string normalized = BranchAuthorSelection.Normalized(author);
                    files.TryGetValue(normalized, out int count);
                    files[normalized] = count + 1;
                }
            }

            IReadOnlyDictionary<string, Color> colors = Colors(files.Keys, ranks);
            foreach (string author in MostFilesFirst(files))
            {
                result.Add(new Entry(author, files[author], colors[author]));
            }
            return result;
        }

        /// <summary>
        /// Assigns a color to every author of a branch. No two have the same, save
        /// <see cref="Others"/>.
        /// </summary>
        /// <param name="authors">The authors.</param>
        /// <param name="ranks">The ranks of the authors of the city.</param>
        /// <returns>The colors by author.</returns>
        private static IReadOnlyDictionary<string, Color> Colors(IEnumerable<string> authors, IReadOnlyDictionary<string, int> ranks)
        {
            // An author of the branch may be missing in the city. Such authors come last.
            List<string> sorted = new(authors);
            sorted.Sort((left, right) =>
            {
                int difference = Rank(left).CompareTo(Rank(right));
                return difference != 0 ? difference : string.CompareOrdinal(left, right);
            });

            Dictionary<string, Color> result = new(StringComparer.Ordinal);
            bool[] isTaken = new bool[Palette.Count];
            // All preferred colors first, so that nobody loses theirs to an author who has to
            // do with another one.
            foreach (string author in sorted)
            {
                if (ranks.TryGetValue(author, out int rank) && !isTaken[rank % Palette.Count])
                {
                    isTaken[rank % Palette.Count] = true;
                    result[author] = Palette[rank % Palette.Count];
                }
            }
            foreach (string author in sorted)
            {
                if (!result.ContainsKey(author))
                {
                    int free = Array.IndexOf(isTaken, false);
                    if (free >= 0)
                    {
                        isTaken[free] = true;
                    }
                    result[author] = free >= 0 ? Palette[free] : Others;
                }
            }
            return result;

            int Rank(string author) => ranks.TryGetValue(author, out int rank) ? rank : int.MaxValue;
        }

        /// <summary>
        /// Sorts authors by the number of their files in descending order, then by name.
        /// </summary>
        /// <param name="files">The number of files by author.</param>
        /// <returns>The authors.</returns>
        private static List<string> MostFilesFirst(Dictionary<string, int> files)
        {
            List<string> result = new(files.Keys);
            result.Sort((left, right) => files[left] != files[right]
                            ? files[right].CompareTo(files[left]) : string.CompareOrdinal(left, right));
            return result;
        }

        /// <summary>
        /// The color given as a hexadecimal number.
        /// </summary>
        /// <param name="hex">Red, green and blue with two digits each.</param>
        /// <returns>The color.</returns>
        private static Color FromHex(int hex)
        {
            return new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        }
    }
}
