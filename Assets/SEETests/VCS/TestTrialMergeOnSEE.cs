using LibGit2Sharp;
using NUnit.Framework;
using SEE.Graphs.Utils;
using SEE.Utils.Paths;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SEE.VCS
{
    /// <summary>
    /// Measures <see cref="TrialMergeMatrix"/> on the repository of SEE itself,
    /// for the branches the BranchCity shows, and writes the outcome for every
    /// pair into a CSV file in the temporary directory.
    /// </summary>
    /// <remarks>
    /// Not run on CI: the outcome depends on the remote-tracking branches the
    /// local clone happens to hold, and working out all pairs takes a while.
    /// Nothing is fetched.
    ///
    /// libgit2 may write unreferenced objects while merging. So that none land
    /// in the repository of SEE, the merges are carried out in a temporary bare
    /// repository that reads the objects of SEE through objects/info/alternates
    /// and holds the same references for the selected branches; whatever libgit2
    /// writes goes there and is deleted with it.
    /// </remarks>
    [Category("SkipOnCI")]
    internal class TestTrialMergeOnSEE
    {
        /// <summary>
        /// The expressions selecting the branches, as stated in
        /// Assets/StreamingAssets/SEE/BranchCity.cfg.
        /// </summary>
        private static readonly string[] branchPatterns = { "origin/.*" };

        /// <summary>
        /// The directories the BranchCity shows, as stated in
        /// Assets/StreamingAssets/SEE/BranchCity.cfg, each ended by <c>/</c>.
        /// </summary>
        private static readonly string[] cityDirectories = { "Assets/SEE/", "Assets/SEETests/" };

        /// <summary>
        /// How the content of a Git LFS pointer file starts.
        /// </summary>
        private const string lfsPointerStart = "version https://git-lfs.github.com/spec/v1";

        /// <summary>
        /// The CSV file the outcome for every pair is written to.
        /// </summary>
        private static readonly string csvPath = Path.Combine(Path.GetTempPath(), "SEE-TrialMergeMatrix.csv");

        /// <summary>
        /// The text file the summary is written to, besides the log.
        /// </summary>
        private static readonly string summaryPath = Path.Combine(Path.GetTempPath(), "SEE-TrialMergeMatrix-summary.txt");

        /// <summary>
        /// The directory of the temporary bare repository; null until created.
        /// </summary>
        private string location;

        /// <summary>
        /// What sort of file a conflict is about.
        /// </summary>
        private enum FileKind
        {
            /// <summary>
            /// A text file.
            /// </summary>
            Text,
            /// <summary>
            /// A Git LFS pointer, on at least one side.
            /// </summary>
            Lfs,
            /// <summary>
            /// A binary file, on at least one side, that is not a Git LFS pointer.
            /// </summary>
            Binary
        }

        /// <summary>
        /// A branch selected, read out while the session that selected it was open.
        /// </summary>
        private readonly struct SelectedBranch
        {
            /// <summary>
            /// The friendly name, e.g. <c>origin/master</c>.
            /// </summary>
            public readonly string Name;

            /// <summary>
            /// The canonical name, e.g. <c>refs/remotes/origin/master</c>.
            /// </summary>
            public readonly string CanonicalName;

            /// <summary>
            /// The SHA of the tip.
            /// </summary>
            public readonly string Sha;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="name">The friendly name.</param>
            /// <param name="canonicalName">The canonical name.</param>
            /// <param name="sha">The SHA of the tip.</param>
            public SelectedBranch(string name, string canonicalName, string sha)
            {
                Name = name;
                CanonicalName = canonicalName;
                Sha = sha;
            }
        }

        /// <summary>
        /// Deletes the temporary bare repository, whether the test passed or not.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (location != null && Directory.Exists(location))
            {
                Filenames.DeleteReadOnlyDirectory(location);
            }
            location = null;
        }

        /// <summary>
        /// Works out the trial merge of every pair of the branches the BranchCity
        /// shows, logs a summary and writes the details into <see cref="csvPath"/>.
        /// </summary>
        [Test, Timeout(3600000)]
        public void MeasureForBranchCityBranches()
        {
            string projectFolder = Path.GetDirectoryName(Application.dataPath);
            string sourceObjects = Path.Combine(Repository.Discover(projectFolder), "objects");
            int sourceObjectsBefore = CountObjectFiles(sourceObjects);

            IList<SelectedBranch> branches = BranchCityBranches(projectFolder);
            List<string> names = branches.Select(branch => branch.Name).ToList();
            Assert.That(names, Is.Not.Empty, "No branch is selected; are there remote-tracking branches?");

            location = Path.Combine(Path.GetTempPath(), nameof(TestTrialMergeOnSEE) + "-" + Guid.NewGuid().ToString("N"));
            using Repository repo = BorrowingRepository(sourceObjects, location, branches);
            string ownObjects = Path.Combine(repo.Info.Path, "objects");
            int ownObjectsBefore = CountObjectFiles(ownObjects);

            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            TrialMergeMatrix matrix = TrialMergeMatrix.Compute(repo, names, CancellationToken.None);
            stopwatch.Stop();

            int objectsWritten = CountObjectFiles(ownObjects) - ownObjectsBefore;
            List<Row> rows = matrix.Pairs.Select(pair => new Row(repo, pair)).ToList();
            string summary = Summary(names.Count, matrix, rows, stopwatch.Elapsed, objectsWritten);
            WriteCsv(rows);
            File.WriteAllText(summaryPath, summary);
            Debug.Log(summary);

            Assert.That(matrix.Pairs.Count, Is.EqualTo(names.Count * (names.Count - 1) / 2));
            Assert.That(CountObjectFiles(sourceObjects), Is.EqualTo(sourceObjectsBefore),
                        "The objects of the repository of SEE must be left alone.");
        }

        /// <summary>
        /// The branches the BranchCity shows: those its session holds relevant
        /// for <see cref="branchPatterns"/>, save symbolic ones such as origin/HEAD,
        /// which <see cref="SEE.GraphProviders.VCS.ChurnGraphGenerator"/> leaves
        /// out as well, as they only point at another branch.
        /// </summary>
        /// <param name="projectFolder">The root of the repository of SEE.</param>
        /// <returns>The branches, in the order of preference of the session.</returns>
        private static IList<SelectedBranch> BranchCityBranches(string projectFolder)
        {
            GitRepository configuration = new(new DataPath(projectFolder), new Filter(branches: branchPatterns));
            using GitRepositorySession session = configuration.OpenGitSession();
            List<SelectedBranch> result = new();
            // A Branch must not outlive the session, so what is needed is read out here.
            foreach (Branch branch in session.RelevantBranches())
            {
                if (!branch.FriendlyName.EndsWith("/HEAD", StringComparison.Ordinal))
                {
                    result.Add(new SelectedBranch(branch.FriendlyName, branch.CanonicalName, branch.Tip.Sha));
                }
            }
            return result;
        }

        /// <summary>
        /// Creates a bare repository in <paramref name="directory"/> that reads
        /// the objects in <paramref name="sourceObjects"/> through
        /// objects/info/alternates and holds a reference for each of
        /// <paramref name="branches"/>, with the same canonical name and tip.
        /// </summary>
        /// <param name="sourceObjects">The objects directory of the repository of SEE.</param>
        /// <param name="directory">The directory to create the repository in.</param>
        /// <param name="branches">The branches to be referenced.</param>
        /// <returns>The repository.</returns>
        private static Repository BorrowingRepository(string sourceObjects, string directory,
                                                      IEnumerable<SelectedBranch> branches)
        {
            string gitDirectory = Repository.Init(directory, isBare: true);
            string info = Path.Combine(gitDirectory, "objects", "info");
            Directory.CreateDirectory(info);
            File.WriteAllText(Path.Combine(info, "alternates"), sourceObjects + "\n");

            Repository repo = new(gitDirectory);
            foreach (SelectedBranch branch in branches)
            {
                repo.Refs.Add(branch.CanonicalName, new ObjectId(branch.Sha));
            }
            return repo;
        }

        /// <summary>
        /// The number of loose objects and pack files in <paramref name="objects"/>,
        /// that is, of the files there outside its directory info.
        /// </summary>
        /// <param name="objects">An objects directory.</param>
        /// <returns>The number of files.</returns>
        private static int CountObjectFiles(string objects)
        {
            string info = Path.Combine(objects, "info") + Path.DirectorySeparatorChar;
            return Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories)
                            .Count(file => !file.StartsWith(info, StringComparison.Ordinal));
        }

        /// <summary>
        /// The outcome for a pair together with what the measurement adds to it.
        /// </summary>
        private sealed class Row
        {
            /// <summary>
            /// The outcome for the pair.
            /// </summary>
            public readonly TrialMergeMatrix.Pair Pair;

            /// <summary>
            /// The number of conflicting files in the directories the BranchCity shows.
            /// </summary>
            public readonly int InCity;

            /// <summary>
            /// The number of conflicting files that are Git LFS pointers.
            /// </summary>
            public readonly int Lfs;

            /// <summary>
            /// The number of conflicting files that are binary, not counting Git LFS pointers.
            /// </summary>
            public readonly int Binary;

            /// <summary>
            /// The conflicting paths that are Git LFS pointers.
            /// </summary>
            public readonly List<string> LfsPaths = new();

            /// <summary>
            /// The conflicting paths that are binary, not counting Git LFS pointers.
            /// </summary>
            public readonly List<string> BinaryPaths = new();

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="repo">The repository holding the branches of <paramref name="pair"/>.</param>
            /// <param name="pair">The outcome for the pair.</param>
            public Row(Repository repo, TrialMergeMatrix.Pair pair)
            {
                Pair = pair;
                InCity = pair.ConflictingPaths.Count(IsInCity);
                Commit first = repo.Branches[pair.First].Tip;
                Commit second = repo.Branches[pair.Second].Tip;
                foreach (string path in pair.ConflictingPaths)
                {
                    switch (KindOf(path, first, second))
                    {
                        case FileKind.Lfs:
                            LfsPaths.Add(path);
                            break;
                        case FileKind.Binary:
                            BinaryPaths.Add(path);
                            break;
                    }
                }
                Lfs = LfsPaths.Count;
                Binary = BinaryPaths.Count;
            }

            /// <summary>
            /// A description of the outcome: conflict, merged, or why it was skipped.
            /// </summary>
            public string Status
                => Pair.Skipped switch
                {
                    TrialMergeMatrix.SkipReason.SameCommit => "skipped: same commit",
                    TrialMergeMatrix.SkipReason.Ancestor => "skipped: ancestor",
                    _ => Pair.HasConflicts ? "conflict" : "merged"
                };

            /// <summary>
            /// The time the pair took, in milliseconds.
            /// </summary>
            public double Milliseconds => Pair.Elapsed.TotalMilliseconds;
        }

        /// <summary>
        /// Whether <paramref name="path"/> lies in one of <see cref="cityDirectories"/>.
        /// </summary>
        /// <param name="path">A path relative to the root of the repository.</param>
        /// <returns>True if the BranchCity shows the directory of the file.</returns>
        private static bool IsInCity(string path)
        {
            return cityDirectories.Any(directory => path.StartsWith(directory, StringComparison.Ordinal));
        }

        /// <summary>
        /// What sort of file <paramref name="path"/> is at the tips <paramref name="first"/>
        /// and <paramref name="second"/>: a Git LFS pointer if it is one at either
        /// tip, otherwise binary if it is binary at either tip, otherwise text. A
        /// tip lacking the file, for instance because it deleted it, is not considered.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <param name="first">One tip.</param>
        /// <param name="second">The other tip.</param>
        /// <returns>The sort of file.</returns>
        private static FileKind KindOf(string path, Commit first, Commit second)
        {
            FileKind result = FileKind.Text;
            foreach (Commit tip in new[] { first, second })
            {
                if (tip[path]?.Target is Blob blob)
                {
                    if (IsLfsPointer(blob))
                    {
                        return FileKind.Lfs;
                    }
                    if (blob.IsBinary)
                    {
                        result = FileKind.Binary;
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Whether <paramref name="blob"/> is a Git LFS pointer. Such pointers are
        /// small text files starting with <see cref="lfsPointerStart"/>.
        /// </summary>
        /// <param name="blob">The blob.</param>
        /// <returns>True if it is a Git LFS pointer.</returns>
        private static bool IsLfsPointer(Blob blob)
        {
            return blob.Size < 1024 && blob.GetContentText().StartsWith(lfsPointerStart, StringComparison.Ordinal);
        }

        /// <summary>
        /// The summary of the measurement.
        /// </summary>
        /// <param name="branchCount">The number of branches.</param>
        /// <param name="matrix">The outcome for every pair.</param>
        /// <param name="rows">The rows for the pairs of <paramref name="matrix"/>.</param>
        /// <param name="total">How long the whole computation took.</param>
        /// <param name="objectsWritten">The number of object files libgit2 wrote.</param>
        /// <returns>The summary.</returns>
        private static string Summary(int branchCount, TrialMergeMatrix matrix, IList<Row> rows,
                                      TimeSpan total, int objectsWritten)
        {
            List<Row> merged = rows.Where(row => row.Pair.Skipped == TrialMergeMatrix.SkipReason.None).ToList();
            List<Row> conflicting = merged.Where(row => row.Pair.HasConflicts).ToList();
            CultureInfo invariant = CultureInfo.InvariantCulture;

            StringBuilder text = new();
            text.Append("Trial merge of the BranchCity branches of SEE\n");
            text.Append($"Branches: {branchCount}\n");
            text.Append($"Pairs: {matrix.Pairs.Count}\n");
            text.Append($"Skipped, same commit: {matrix.Count(TrialMergeMatrix.SkipReason.SameCommit)}\n");
            text.Append($"Skipped, ancestor: {matrix.Count(TrialMergeMatrix.SkipReason.Ancestor)}\n");
            text.Append($"Merged: {merged.Count}\n");
            text.Append($"Pairs in conflict: {conflicting.Count}\n");
            text.Append($"Pairs in conflict within {string.Join(" and ", cityDirectories)}: "
                        + $"{conflicting.Count(row => row.InCity > 0)}\n");
            text.Append(string.Format(invariant, "Total time: {0:F0} ms\n", total.TotalMilliseconds));
            AppendTimes(text, "all pairs", rows);
            AppendTimes(text, "merged pairs", merged);

            int lfs = rows.Sum(row => row.Lfs);
            int binary = rows.Sum(row => row.Binary);
            int occurrences = rows.Sum(row => row.Pair.ConflictingPaths.Count);
            text.Append($"Conflicting files over all pairs: {occurrences}, "
                        + $"of which {rows.Sum(row => row.InCity)} within the BranchCity directories\n");
            text.Append($"  Git LFS pointers: {lfs} in {rows.Count(row => row.Lfs > 0)} pairs, "
                        + $"{rows.SelectMany(row => row.LfsPaths).Distinct().Count()} distinct files\n");
            text.Append($"  binary: {binary} in {rows.Count(row => row.Binary > 0)} pairs, "
                        + $"{rows.SelectMany(row => row.BinaryPaths).Distinct().Count()} distinct files\n");
            text.Append($"Object files written by libgit2: {objectsWritten}\n");

            text.Append("The 10 pairs with the most conflicting files (total / within the BranchCity directories):\n");
            foreach (Row row in conflicting.OrderByDescending(row => row.Pair.ConflictingPaths.Count)
                                           .ThenByDescending(row => row.InCity)
                                           .ThenBy(row => row.Pair.First, StringComparer.Ordinal)
                                           .ThenBy(row => row.Pair.Second, StringComparer.Ordinal)
                                           .Take(10))
            {
                text.Append($"  {row.Pair.ConflictingPaths.Count} / {row.InCity}  "
                            + $"{row.Pair.First} <- {row.Pair.Second}\n");
            }
            text.Append($"Details: {csvPath}\n");
            return text.ToString();
        }

        /// <summary>
        /// Appends the median and the maximal time of <paramref name="rows"/> to
        /// <paramref name="text"/>, together with the pair taking the longest.
        /// </summary>
        /// <param name="text">Where to append.</param>
        /// <param name="label">What <paramref name="rows"/> are.</param>
        /// <param name="rows">The rows.</param>
        private static void AppendTimes(StringBuilder text, string label, IList<Row> rows)
        {
            if (rows.Count == 0)
            {
                text.Append($"Time per pair, {label}: no such pair\n");
                return;
            }
            List<double> times = rows.Select(row => row.Milliseconds).OrderBy(time => time).ToList();
            double median = times.Count % 2 == 1
                ? times[times.Count / 2]
                : (times[times.Count / 2 - 1] + times[times.Count / 2]) / 2;
            Row slowest = rows.OrderByDescending(row => row.Milliseconds).First();
            text.Append(string.Format(CultureInfo.InvariantCulture,
                                      "Time per pair, {0}: median {1:F2} ms, maximum {2:F2} ms ({3} <- {4}), sum {5:F0} ms\n",
                                      label, median, slowest.Milliseconds, slowest.Pair.First, slowest.Pair.Second,
                                      times.Sum()));
        }

        /// <summary>
        /// Writes a line for every row into <see cref="csvPath"/>.
        /// </summary>
        /// <param name="rows">The rows.</param>
        private static void WriteCsv(IEnumerable<Row> rows)
        {
            StringBuilder csv = new();
            csv.Append("first,second,status,conflicts,conflicts_in_branchcity,lfs,binary,ms,paths\n");
            foreach (Row row in rows)
            {
                csv.Append(Quote(row.Pair.First)).Append(',')
                   .Append(Quote(row.Pair.Second)).Append(',')
                   .Append(Quote(row.Status)).Append(',')
                   .Append(row.Pair.ConflictingPaths.Count).Append(',')
                   .Append(row.InCity).Append(',')
                   .Append(row.Lfs).Append(',')
                   .Append(row.Binary).Append(',')
                   .Append(row.Milliseconds.ToString("F3", CultureInfo.InvariantCulture)).Append(',')
                   .Append(Quote(string.Join(";", row.Pair.ConflictingPaths))).Append('\n');
            }
            File.WriteAllText(csvPath, csv.ToString());
        }

        /// <summary>
        /// <paramref name="value"/> as a quoted CSV field.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The field.</returns>
        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
