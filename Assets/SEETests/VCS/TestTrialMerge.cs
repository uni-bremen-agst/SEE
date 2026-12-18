using LibGit2Sharp;
using NUnit.Framework;
using SEE.Graphs.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SEE.VCS
{
    /// <summary>
    /// Tests for <see cref="TrialMerge"/>.
    /// </summary>
    /// <remarks>
    /// Every test works on a repository of its own, in the temporary directory,
    /// holding a history like this:
    ///
    /// <code>
    ///        O     branch ours
    ///       /
    ///   B --       the branch HEAD refers to
    ///       \
    ///        T     branch theirs
    /// </code>
    ///
    /// B is the base both branches start from; O and T each change it in
    /// their own way. Unlike <see cref="ThrowawayRepository"/>, the repository
    /// has a real working tree and index, so that it can be checked that the
    /// trial merge leaves them alone.
    /// </remarks>
    internal class TestTrialMerge
    {
        /// <summary>
        /// The name of the branch merged into.
        /// </summary>
        private const string ours = "ours";

        /// <summary>
        /// The name of the branch to be merged.
        /// </summary>
        private const string theirs = "theirs";

        /// <summary>
        /// The author and committer of every commit.
        /// </summary>
        private static readonly Signature developer =
            new("Jan Muller", "muller@example.com",
                new DateTimeOffset(2024, 4, 1, 12, 0, 0, TimeSpan.Zero));

        /// <summary>
        /// The directory of the repository of the current test.
        /// </summary>
        private string location;

        /// <summary>
        /// The repository of the current test.
        /// </summary>
        private Repository repo;

        /// <summary>
        /// Creates an empty repository in a fresh directory of the temporary directory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            location = Path.Combine(Path.GetTempPath(), "TestTrialMerge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(location);
            try
            {
                repo = new Repository(Repository.Init(location));
            }
            catch
            {
                // NUnit does not run TearDown when SetUp fails.
                TearDown();
                throw;
            }
        }

        /// <summary>
        /// Deletes the repository, whether the test passed or not.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            repo?.Dispose();
            repo = null;
            if (Directory.Exists(location))
            {
                Filenames.DeleteReadOnlyDirectory(location);
            }
        }

        /// <summary>
        /// (a) Where both branches change the same line of the same file, the
        /// merge conflicts in that file.
        /// </summary>
        [Test]
        public void SameLineConflicts()
        {
            const string path = "src/Shared.cs";
            BuildHistory(makeBase: () => Write(path, Lines(5)),
                         changeOurs: () => Write(path, WithLine(Lines(5), 3, "ours")),
                         changeTheirs: () => Write(path, WithLine(Lines(5), 3, "theirs")));

            TrialMerge result = RunTimed(ours, theirs);

            Assert.That(result.HasConflicts, Is.True);
            Assert.That(result.ConflictingPaths, Is.EqualTo(new[] { path }));
        }

        /// <summary>
        /// (b) Where the branches change different files, the merge does not conflict.
        /// </summary>
        [Test]
        public void DifferentFilesDoNotConflict()
        {
            BuildHistory(makeBase: () =>
                         {
                             Write("A.cs", Lines(5));
                             Write("B.cs", Lines(5));
                         },
                         changeOurs: () => Write("A.cs", WithLine(Lines(5), 3, "ours")),
                         changeTheirs: () => Write("B.cs", WithLine(Lines(5), 3, "theirs")));

            TrialMerge result = RunTimed(ours, theirs);

            Assert.That(result.HasConflicts, Is.False);
            Assert.That(result.ConflictingPaths, Is.Empty);
        }

        /// <summary>
        /// (c) Where the branches change the same file at places far enough
        /// apart, git merges the changes and the merge does not conflict.
        /// </summary>
        [Test]
        public void DistantLinesDoNotConflict()
        {
            const string path = "Shared.cs";
            BuildHistory(makeBase: () => Write(path, Lines(20)),
                         changeOurs: () => Write(path, WithLine(Lines(20), 2, "ours")),
                         changeTheirs: () => Write(path, WithLine(Lines(20), 18, "theirs")));

            TrialMerge result = RunTimed(ours, theirs);

            Assert.That(result.HasConflicts, Is.False);
            Assert.That(result.ConflictingPaths, Is.Empty);
        }

        /// <summary>
        /// (d) The trial merge leaves HEAD, the index, the working tree and every
        /// reference exactly as they were. The number of files in .git/objects is
        /// only reported, as libgit2 may write unreferenced objects there.
        /// </summary>
        /// <remarks>
        /// The merge both merges a file without conflict and conflicts in another,
        /// and the working tree and the index hold changes not yet committed, so
        /// that any of them being touched would show.
        /// </remarks>
        [Test]
        public void LeavesRepositoryUnchanged()
        {
            BuildHistory(makeBase: () =>
                         {
                             Write("Shared.cs", Lines(20));
                             Write("Conflict.cs", Lines(5));
                         },
                         changeOurs: () =>
                         {
                             Write("Shared.cs", WithLine(Lines(20), 2, "ours"));
                             Write("Conflict.cs", WithLine(Lines(5), 1, "ours"));
                         },
                         changeTheirs: () =>
                         {
                             Write("Shared.cs", WithLine(Lines(20), 18, "theirs"));
                             Write("Conflict.cs", WithLine(Lines(5), 1, "theirs"));
                         });
            WriteFile("Untracked.txt", "not tracked\n");
            WriteFile("Shared.cs", WithLine(Lines(20), 10, "modified, not staged"));
            Write("Staged.cs", "staged, not committed\n");

            string headBefore = DescribeHead();
            string indexBefore = DescribeIndex();
            string workingTreeBefore = DescribeWorkingTree();
            string referencesBefore = DescribeReferences();
            int objectsBefore = CountObjectFiles();

            TrialMerge result = RunTimed(ours, theirs);

            int objectsAfter = CountObjectFiles();
            Debug.Log($"Files in .git/objects: {objectsBefore} before the trial merge, {objectsAfter} after.\n");

            Assert.That(result.ConflictingPaths, Is.EqualTo(new[] { "Conflict.cs" }));
            Assert.That(DescribeHead(), Is.EqualTo(headBefore), "HEAD has changed.");
            Assert.That(DescribeIndex(), Is.EqualTo(indexBefore), "The index has changed.");
            Assert.That(DescribeWorkingTree(), Is.EqualTo(workingTreeBefore), "The working tree has changed.");
            Assert.That(DescribeReferences(), Is.EqualTo(referencesBefore), "The references have changed.");
        }

        /// <summary>
        /// (e) A branch that does not exist is reported by an <see cref="ArgumentException"/>
        /// naming it, whichever side it is given as.
        /// </summary>
        [Test]
        public void UnknownBranchIsReported()
        {
            BuildHistory(makeBase: () => Write("A.cs", Lines(5)),
                         changeOurs: () => Write("A.cs", WithLine(Lines(5), 1, "ours")),
                         changeTheirs: () => Write("A.cs", WithLine(Lines(5), 5, "theirs")));

            ArgumentException asTheirs
                = Assert.Throws<ArgumentException>(() => TrialMerge.Run(repo, ours, "nonexistent"));
            Assert.That(asTheirs.Message, Does.Contain("'nonexistent'"));

            ArgumentException asOurs
                = Assert.Throws<ArgumentException>(() => TrialMerge.Run(repo, "nonexistent", theirs));
            Assert.That(asOurs.Message, Does.Contain("'nonexistent'"));
        }

        /// <summary>
        /// (f) Where one branch deletes a file the other modifies, the merge
        /// conflicts in that file, whichever side deleted it. The conflict then
        /// lacks the entry of that side.
        /// </summary>
        [Test]
        public void DeletedVersusModifiedConflicts()
        {
            const string path = "src/Shared.cs";
            BuildHistory(makeBase: () => Write(path, Lines(5)),
                         changeOurs: () => Commands.Remove(repo, path),
                         changeTheirs: () => Write(path, WithLine(Lines(5), 3, "theirs")));

            TrialMerge deletedByOurs = RunTimed(ours, theirs);
            Assert.That(deletedByOurs.HasConflicts, Is.True);
            Assert.That(deletedByOurs.ConflictingPaths, Is.EqualTo(new[] { path }));

            TrialMerge deletedByTheirs = RunTimed(theirs, ours);
            Assert.That(deletedByTheirs.HasConflicts, Is.True);
            Assert.That(deletedByTheirs.ConflictingPaths, Is.EqualTo(new[] { path }));
        }

        /// <summary>
        /// Builds the history described in the remarks on this class: commits
        /// what <paramref name="makeBase"/> stages as B, then O and T on the new
        /// branches <see cref="ours"/> and <see cref="theirs"/>, and checks out
        /// the branch of B again.
        /// </summary>
        /// <param name="makeBase">Stages the content of B.</param>
        /// <param name="changeOurs">Stages the changes O makes to B.</param>
        /// <param name="changeTheirs">Stages the changes T makes to B.</param>
        private void BuildHistory(Action makeBase, Action changeOurs, Action changeTheirs)
        {
            makeBase();
            Commit baseCommit = repo.Commit("Base", developer, developer);
            // The name of the first branch depends on the configuration of git.
            string mainBranch = repo.Head.FriendlyName;

            CommitOnNewBranch(ours, baseCommit, changeOurs);
            CommitOnNewBranch(theirs, baseCommit, changeTheirs);
            Commands.Checkout(repo, mainBranch);
        }

        /// <summary>
        /// Creates the branch <paramref name="name"/> at <paramref name="start"/>,
        /// checks it out and commits what <paramref name="change"/> stages.
        /// </summary>
        /// <param name="name">The name of the branch.</param>
        /// <param name="start">The commit the branch starts from.</param>
        /// <param name="change">Stages the changes to be committed.</param>
        private void CommitOnNewBranch(string name, Commit start, Action change)
        {
            Commands.Checkout(repo, repo.CreateBranch(name, start));
            change();
            repo.Commit("Change on " + name, developer, developer);
        }

        /// <summary>
        /// Runs the trial merge of <paramref name="ourBranch"/> and
        /// <paramref name="theirBranch"/> and logs how long it took.
        /// </summary>
        /// <param name="ourBranch">The branch merged into.</param>
        /// <param name="theirBranch">The branch to be merged.</param>
        /// <returns>The outcome of the trial merge.</returns>
        private TrialMerge RunTimed(string ourBranch, string theirBranch)
        {
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            TrialMerge result = TrialMerge.Run(repo, ourBranch, theirBranch);
            stopwatch.Stop();
            Debug.Log($"Trial merge of {ourBranch} and {theirBranch} took "
                      + $"{stopwatch.Elapsed.TotalMilliseconds:F2} ms.\n");
            return result;
        }

        /// <summary>
        /// Writes <paramref name="content"/> to the file <paramref name="path"/>
        /// of the working tree and stages it.
        /// </summary>
        /// <param name="path">The path of the file, relative to the root of the
        /// repository and separated by <c>/</c>.</param>
        /// <param name="content">The content of the file.</param>
        private void Write(string path, string content)
        {
            WriteFile(path, content);
            Commands.Stage(repo, path);
        }

        /// <summary>
        /// Writes <paramref name="content"/> to the file <paramref name="path"/>
        /// of the working tree without staging it.
        /// </summary>
        /// <param name="path">The path of the file, relative to the root of the
        /// repository and separated by <c>/</c>.</param>
        /// <param name="content">The content of the file.</param>
        private void WriteFile(string path, string content)
        {
            string fullPath = Path.Combine(location, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            File.WriteAllText(fullPath, content);
        }

        /// <summary>
        /// A text of <paramref name="count"/> numbered lines.
        /// </summary>
        /// <param name="count">The number of lines.</param>
        /// <returns>The text.</returns>
        private static string Lines(int count)
        {
            StringBuilder text = new();
            for (int i = 1; i <= count; i++)
            {
                text.Append("line ").Append(i).Append('\n');
            }
            return text.ToString();
        }

        /// <summary>
        /// <paramref name="text"/> with its line <paramref name="lineNumber"/>
        /// replaced by <paramref name="replacement"/>.
        /// </summary>
        /// <param name="text">The text, each line ended by <c>\n</c>.</param>
        /// <param name="lineNumber">The number of the line to replace, counted from 1.</param>
        /// <param name="replacement">The new line, without its end.</param>
        /// <returns>The changed text.</returns>
        private static string WithLine(string text, int lineNumber, string replacement)
        {
            string[] lines = text.Split('\n');
            lines[lineNumber - 1] = replacement;
            return string.Join("\n", lines);
        }

        /// <summary>
        /// What HEAD refers to, and the commit it resolves to.
        /// </summary>
        /// <returns>A description of HEAD.</returns>
        private string DescribeHead()
        {
            return File.ReadAllText(Path.Combine(repo.Info.Path, "HEAD")) + repo.Head.Tip.Sha;
        }

        /// <summary>
        /// The file holding the index, byte for byte, and the entries it holds.
        /// </summary>
        /// <returns>A description of the index.</returns>
        private string DescribeIndex()
        {
            StringBuilder description = new();
            description.Append(Hash(File.ReadAllBytes(Path.Combine(repo.Info.Path, "index")))).Append('\n');
            foreach (IndexEntry entry in repo.Index.OrderBy(e => e.Path, StringComparer.Ordinal))
            {
                description.Append($"{entry.Path} {entry.Mode} {entry.StageLevel} {entry.Id}\n");
            }
            return description.ToString();
        }

        /// <summary>
        /// Every file of the working tree outside .git with a hash of its content,
        /// and the status git gives every file.
        /// </summary>
        /// <returns>A description of the working tree.</returns>
        private string DescribeWorkingTree()
        {
            StringBuilder description = new();
            string gitDirectory = Path.Combine(location, ".git") + Path.DirectorySeparatorChar;
            List<string> files = Directory.EnumerateFiles(location, "*", SearchOption.AllDirectories)
                                          .Where(file => !file.StartsWith(gitDirectory, StringComparison.Ordinal))
                                          .OrderBy(file => file, StringComparer.Ordinal)
                                          .ToList();
            foreach (string file in files)
            {
                description.Append($"{file} {Hash(File.ReadAllBytes(file))}\n");
            }
            foreach (StatusEntry entry in repo.RetrieveStatus(new StatusOptions())
                                              .OrderBy(e => e.FilePath, StringComparer.Ordinal))
            {
                description.Append($"{entry.FilePath} {entry.State}\n");
            }
            return description.ToString();
        }

        /// <summary>
        /// Every reference with what it points at.
        /// </summary>
        /// <returns>A description of the references.</returns>
        private string DescribeReferences()
        {
            StringBuilder description = new();
            foreach (Reference reference in repo.Refs.OrderBy(r => r.CanonicalName, StringComparer.Ordinal))
            {
                description.Append($"{reference.CanonicalName} -> {reference.TargetIdentifier}\n");
            }
            return description.ToString();
        }

        /// <summary>
        /// The number of files in .git/objects, loose objects and packs alike.
        /// </summary>
        /// <returns>The number of files.</returns>
        private int CountObjectFiles()
        {
            return Directory.EnumerateFiles(Path.Combine(repo.Info.Path, "objects"), "*",
                                            SearchOption.AllDirectories).Count();
        }

        /// <summary>
        /// The SHA-256 hash of <paramref name="bytes"/>, in hexadecimal.
        /// </summary>
        /// <param name="bytes">The bytes to be hashed.</param>
        /// <returns>The hash.</returns>
        private static string Hash(byte[] bytes)
        {
            using SHA256 sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }
    }
}
