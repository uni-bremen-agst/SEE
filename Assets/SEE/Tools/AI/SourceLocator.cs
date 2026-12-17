#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using SEE.Game.City;
using SEE.Graphs;
using SEE.Utils;
using SEE.Utils.Paths;
using Range = SEE.Graphs.Range;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Maps a source location (file and line) onto the graph node declared there, for the
    /// <c>node_at</c> tool of <see cref="AgentCommandServer"/>.
    ///
    /// The nodes of each city's loaded graph are grouped by their path (see
    /// <see cref="GraphElement.Path()"/>); the groups are built when a city is first asked
    /// and rebuilt when the city has loaded another graph.
    ///
    /// <see cref="Graphs.GraphIndex.SourceRangeIndex"/> is not used because it throws
    /// an exception for overlapping source ranges, which would make the whole city unusable.
    /// </summary>
    internal class SourceLocator
    {
        /// <summary>How a node was found for a line.</summary>
        internal enum MatchKind
        {
            /// <summary>The node's source range encloses the line; the innermost such node is used.</summary>
            Range,

            /// <summary>
            /// No source range encloses the line; the node declared last at or before the line is used.
            /// It may be wrong if the line lies behind the end of that node.
            /// </summary>
            NearestDeclaration
        }

        /// <summary>The nodes of a loaded graph declared in one file.</summary>
        private class SourceFile
        {
            /// <summary>The path of the nodes (see <see cref="GraphElement.Path()"/>) with '/' as separator.</summary>
            internal string Path;

            /// <summary>
            /// The absolute path of the file with '/' as separator: <see cref="Path"/> resolved
            /// against the city's source code directory. Null if the city has no source code
            /// directory and <see cref="Path"/> is relative.
            /// </summary>
            internal string Qualified;

            /// <summary>The nodes with a source line declared in the file.</summary>
            internal List<Node> Nodes;

            /// <summary>
            /// Identifies the file across cities: <see cref="Qualified"/>, or <see cref="Path"/> if
            /// that is unknown. Two cities of different projects that both have a node path
            /// "src/Program.cs" have different identities.
            /// </summary>
            internal string Identity => Qualified ?? Path;
        }

        /// <summary>The nodes of a loaded graph, grouped by file.</summary>
        private class CityFiles
        {
            /// <summary>The graph the groups were built from.</summary>
            internal Graph Graph;

            /// <summary>The <see cref="Attributable.Version"/> of <see cref="Graph"/> then.</summary>
            internal Guid Version;

            /// <summary>The number of nodes of <see cref="Graph"/> then.</summary>
            internal int NodeCount;

            /// <summary>The source code directory the paths were qualified with, or null.</summary>
            internal string SourceDirectory;

            /// <summary>The files.</summary>
            internal List<SourceFile> Files;
        }

        /// <summary>The groups per city.</summary>
        private readonly Dictionary<AbstractSEECity, CityFiles> cache = new();

        /// <summary>
        /// Finds the node declared at <paramref name="line"/> of <paramref name="file"/>.
        /// </summary>
        /// <param name="file">Absolute or relative path of the file, with '/' or '\' as separator.
        /// The file of a city is identified by its absolute path: its node path resolved against
        /// the city's source code directory. An absolute <paramref name="file"/> must equal that
        /// path; a relative one must match its end at a directory boundary, and the longest such
        /// match is used. Only if no file matches this way, node paths of a relative
        /// <paramref name="file"/> are matched as given. An absolute path outside every city's
        /// source code directory (e.g. of another checkout ending with a node path) matches
        /// nothing; <paramref name="problem"/> then names the files with that node path.</param>
        /// <param name="line">The line (1-based).</param>
        /// <param name="cityName">Name of the only city to search, or null for all cities.</param>
        /// <param name="node">The node found, or null.</param>
        /// <param name="match">How <paramref name="node"/> was found.</param>
        /// <param name="city">The city whose graph contains <paramref name="node"/>, or null.
        /// If the same file is in several cities, the first one is used.</param>
        /// <param name="problem">Why no node was found, or the candidate files if the file is
        /// ambiguous (e.g. a relative path found in two projects); null on success.</param>
        /// <returns>Whether a node was found.</returns>
        internal bool TryLocate(string file, int line, string cityName,
                                out Node node, out MatchKind match, out AbstractSEECity city, out string problem)
        {
            node = null;
            match = MatchKind.Range;
            city = null;
            if (string.IsNullOrWhiteSpace(file))
            {
                problem = "No file given.";
                return false;
            }
            if (line < 1)
            {
                problem = "The line must be at least 1.";
                return false;
            }

            string absolute = System.IO.Path.IsPathRooted(file.Trim()) ? FullPath(file.Trim()) : null;
            string wanted = absolute ?? Normalize(file);
            List<(int score, int fallbackScore, (SourceFile file, AbstractSEECity city) item)> all = new();
            foreach (AbstractSEECity candidateCity in UnityEngine.Object.FindObjectsByType<AbstractSEECity>(FindObjectsSortMode.None))
            {
                if (cityName != null && !string.Equals(candidateCity.name, cityName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (SourceFile sourceFile in FilesOf(candidateCity))
                {
                    int score = sourceFile.Qualified != null
                        ? Score(wanted, sourceFile.Qualified, exactIsBest: true)
                        : Score(wanted, sourceFile.Path, exactIsBest: false);
                    int fallbackScore = Score(wanted, sourceFile.Path, exactIsBest: false);
                    if (score > 0 || fallbackScore > 0)
                    {
                        all.Add((score, fallbackScore, (sourceFile, candidateCity)));
                    }
                }
            }
            List<(int score, SourceFile file, AbstractSEECity city)> candidates =
                Candidates(all, absolute != null, out List<(SourceFile file, AbstractSEECity city)> elsewhere)
                    .Select(c => (c.score, c.item.file, c.item.city)).ToList();

            if (candidates.Count == 0)
            {
                problem = $"No node of {(cityName != null ? $"city '{cityName}'" : "any city")} is declared in '{file}'.";
                if (elsewhere.Count > 0)
                {
                    // Another checkout or copy of a project: guessing would show the wrong project's
                    // node, or let probe_run run the wrong project.
                    problem += " It lies outside the source code directory of every city. These files of loaded cities "
                               + "have the same relative path: "
                               + string.Join(", ", elsewhere.Select(c => c.file.Identity).Distinct(StringComparer.OrdinalIgnoreCase))
                               + ". Use one of them if it is the same file.";
                }
                return false;
            }
            int best = candidates.Max(c => c.score);
            List<(int score, SourceFile file, AbstractSEECity city)> bestCandidates =
                candidates.Where(c => c.score == best).ToList();
            // The same file in several cities is fine; different files are not, even if their
            // node paths are equal (the same relative path in two projects).
            List<string> bestPaths = bestCandidates.Select(c => c.file.Identity).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (bestPaths.Count > 1)
            {
                problem = $"'{file}' matches several files: {string.Join(", ", bestPaths)}. "
                          + "Give a longer or an absolute path, or the city.";
                return false;
            }

            List<Node> inFile = bestCandidates.SelectMany(c => c.file.Nodes).ToList();
            node = InnermostEnclosing(inFile, line);
            if (node == null)
            {
                match = MatchKind.NearestDeclaration;
                node = NearestDeclaration(inFile, line);
            }
            if (node == null)
            {
                problem = $"No node in '{bestPaths[0]}' is declared at or before line {line}.";
                return false;
            }
            Graph graph = node.ItsGraph;
            city = bestCandidates.Select(c => c.city).FirstOrDefault(c => c.LoadedGraph == graph);
            problem = null;
            return true;
        }

        /// <summary>
        /// The files that may be the requested one, with the score of their match.
        /// </summary>
        /// <remarks>
        /// Matches of the qualified paths come first; the node paths are used only if there are none.
        /// For an absolute request, matching a node path means that the request lies outside the
        /// source code directory of the city (e.g. in another checkout of a project with the same
        /// layout). That is no match: such a file is returned in <paramref name="elsewhere"/> only.
        /// </remarks>
        /// <typeparam name="T">The type of the files.</typeparam>
        /// <param name="all">Each file with its <see cref="Score"/> against the qualified path
        /// (or the node path if there is none) and against the node path.</param>
        /// <param name="wantedIsAbsolute">Whether the requested file is an absolute path.</param>
        /// <param name="elsewhere">The files whose node path matches an absolute request that lies
        /// outside their city's source code directory; empty if there are candidates.</param>
        /// <returns>The candidates with their score; empty if no file matches.</returns>
        internal static List<(int score, T item)> Candidates<T>(IEnumerable<(int score, int fallbackScore, T item)> all,
                                                              bool wantedIsAbsolute, out List<T> elsewhere)
        {
            List<(int score, int fallbackScore, T item)> list = all.ToList();
            List<(int score, T item)> result = list.Where(c => c.score > 0).Select(c => (c.score, c.item)).ToList();
            elsewhere = new();
            if (result.Count == 0)
            {
                List<(int score, T item)> byNodePath =
                    list.Where(c => c.fallbackScore > 0).Select(c => (c.fallbackScore, c.item)).ToList();
                if (wantedIsAbsolute)
                {
                    elsewhere = byNodePath.Select(c => c.item).ToList();
                }
                else
                {
                    result = byNodePath;
                }
            }
            return result;
        }

        /// <summary>
        /// The folder with the source code of <paramref name="city"/> (its
        /// <see cref="AbstractSEECity.SourceCodeDirectory"/>) as an absolute path.
        /// </summary>
        /// <param name="city">The city, or null.</param>
        /// <returns>The absolute path, or null if the city is null, has no source code
        /// directory, or its source code is behind a URL.</returns>
        internal static string SourceDirectoryOf(AbstractSEECity city)
        {
            DataPath directory = city != null ? city.SourceCodeDirectory : null;
            if (directory == null || directory.Root == DataPath.RootKind.Url)
            {
                return null;
            }
            string path = directory.Path;
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }

        /// <summary>
        /// The innermost drawn node containing <paramref name="node"/>: the node itself if it is
        /// drawn, otherwise its nearest drawn ancestor.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>The drawn node, or null if neither the node nor an ancestor is drawn.</returns>
        internal static Node DrawnNodeOrAncestor(Node node)
        {
            for (Node current = node; current != null; current = current.Parent)
            {
                GameObject gameNode = current.GameObject();
                if (gameNode != null && gameNode.activeInHierarchy)
                {
                    return current;
                }
            }
            return null;
        }

        /// <summary>
        /// The nodes of <paramref name="city"/>'s loaded graph grouped by file; built on first use
        /// and whenever the city has loaded another graph, the graph has changed (its version, which
        /// moving nodes changes, or its number of nodes, which adding or deleting nodes changes),
        /// or the city has changed its source code directory.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <returns>The files; empty if the city has no loaded graph.</returns>
        private List<SourceFile> FilesOf(AbstractSEECity city)
        {
            Graph graph = city.LoadedGraph;
            if (graph == null)
            {
                cache.Remove(city);
                return new();
            }
            string directory = SourceDirectoryOf(city);
            if (cache.TryGetValue(city, out CityFiles cached) && cached.Graph == graph && cached.SourceDirectory == directory
                && cached.Version == graph.Version && cached.NodeCount == graph.NodeCount)
            {
                return cached.Files;
            }

            Dictionary<string, SourceFile> files = new(StringComparer.OrdinalIgnoreCase);
            foreach (Node node in graph.Nodes())
            {
                if (string.IsNullOrEmpty(node.Filename) || !node.SourceLine.HasValue)
                {
                    continue;
                }
                string path = Normalize(node.Path());
                if (!files.TryGetValue(path, out SourceFile sourceFile))
                {
                    files.Add(path, sourceFile = new() { Path = path, Qualified = Qualify(directory, path), Nodes = new() });
                }
                sourceFile.Nodes.Add(node);
            }
            cache[city] = new()
            {
                Graph = graph, Version = graph.Version, NodeCount = graph.NodeCount,
                SourceDirectory = directory, Files = files.Values.ToList()
            };
            return cache[city].Files;
        }

        /// <summary>
        /// The absolute path of <paramref name="path"/> resolved against <paramref name="directory"/>,
        /// with '/' as separator.
        /// </summary>
        /// <param name="directory">The source code directory of a city, or null.</param>
        /// <param name="path">A node path, relative to <paramref name="directory"/> or absolute.</param>
        /// <returns>The absolute path, or null if it cannot be determined.</returns>
        internal static string Qualify(string directory, string path)
        {
            if (System.IO.Path.IsPathRooted(path))
            {
                return FullPath(path);
            }
            return directory == null ? null : FullPath(System.IO.Path.Combine(directory, path));
        }

        /// <summary>The absolute, normalized form of <paramref name="path"/> with '/' as separator.</summary>
        /// <param name="path">A path.</param>
        /// <returns>The full path, or null if <paramref name="path"/> is not a valid path.</returns>
        private static string FullPath(string path)
        {
            try
            {
                return Normalize(System.IO.Path.GetFullPath(path));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or System.IO.PathTooLongException
                                          or System.Security.SecurityException)
            {
                return null;
            }
        }

        /// <summary>
        /// How well the path <paramref name="path"/> of a file matches the requested file
        /// <paramref name="wanted"/>; both use '/' as separator.
        /// </summary>
        /// <param name="wanted">The requested file, absolute or relative.</param>
        /// <param name="path">The absolute path of a file, or the path of a node, usually relative
        /// to the city's source directory.</param>
        /// <param name="exactIsBest">Whether equal paths identify the file for sure (true for
        /// absolute paths). A relative node path equal to a relative request is only as good as
        /// a match of its end, because another project may have the same relative path.</param>
        /// <returns><see cref="int.MaxValue"/> if both are equal and <paramref name="exactIsBest"/>;
        /// the length of the shorter one if one ends with the other at a directory boundary or both
        /// are equal; otherwise 0.</returns>
        internal static int Score(string wanted, string path, bool exactIsBest)
        {
            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            if (wanted.Equals(path, ignoreCase))
            {
                return exactIsBest ? int.MaxValue : path.Length;
            }
            if (wanted.EndsWith("/" + path, ignoreCase))
            {
                return path.Length;
            }
            return path.EndsWith("/" + wanted, ignoreCase) ? wanted.Length : 0;
        }

        /// <summary>
        /// The node with the smallest explicit source range that encloses <paramref name="line"/>.
        /// </summary>
        /// <param name="nodes">The nodes declared in one file.</param>
        /// <param name="line">The line.</param>
        /// <returns>The node, or null if no explicit range encloses the line.</returns>
        private static Node InnermostEnclosing(IEnumerable<Node> nodes, int line)
        {
            Node result = null;
            int resultLines = int.MaxValue;
            foreach (Node node in nodes)
            {
                if (node.TryGetRange(GraphElement.SourceRangeAttribute, out Range range)
                    && Encloses(range, line)
                    && (result == null || range.Lines < resultLines
                        || (range.Lines == resultLines && node.Level > result.Level)))
                {
                    result = node;
                    resultLines = range.Lines;
                }
            }
            return result;

            // The end line is exclusive, unless the range ends within that line
            // (see Range.Lines).
            static bool Encloses(Range range, int line) =>
                line >= range.StartLine
                && (line < range.EndLine || (line == range.EndLine && range.EndCharacter is > 0));
        }

        /// <summary>
        /// The node declared last at or before <paramref name="line"/>; of several on the
        /// same line, the deepest one in the node hierarchy.
        /// </summary>
        /// <param name="nodes">The nodes declared in one file; all have a source line.</param>
        /// <param name="line">The line.</param>
        /// <returns>The node, or null if all nodes are declared after the line.</returns>
        private static Node NearestDeclaration(IEnumerable<Node> nodes, int line) =>
            nodes.Where(n => n.SourceLine.Value <= line)
                 .OrderByDescending(n => n.SourceLine.Value)
                 .ThenByDescending(n => n.Level)
                 .FirstOrDefault();

        /// <summary>A path with '/' as separator and without surrounding blanks.</summary>
        /// <param name="path">The path.</param>
        /// <returns>The normalized path.</returns>
        private static string Normalize(string path) => path.Trim().Replace('\\', '/');
    }
}
#endif
