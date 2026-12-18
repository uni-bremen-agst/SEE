using LibGit2Sharp;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using static SEE.VCS.WorkingTreeRepository;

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
    /// their own way. The repository is a <see cref="WorkingTreeRepository"/>,
    /// with a real working tree and index, so that it can be checked that the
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
        /// The repository of the current test.
        /// </summary>
        private WorkingTreeRepository repository;

        /// <summary>
        /// The git repository of <see cref="repository"/>.
        /// </summary>
        private Repository repo => repository.Repo;

        /// <summary>
        /// Creates an empty repository in a fresh directory of the temporary directory.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            repository = new WorkingTreeRepository(nameof(TestTrialMerge));
        }

        /// <summary>
        /// Deletes the repository, whether the test passed or not.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            repository?.Dispose();
            repository = null;
        }

        /// <summary>
        /// (a) Where both branches change the same line of the same file, the
        /// merge conflicts in that file.
        /// </summary>
        [Test]
        public void SameLineConflicts()
        {
            const string path = "src/Shared.cs";
            BuildHistory(makeBase: () => repository.Write(path, Lines(5)),
                         changeOurs: () => repository.Write(path, WithLine(Lines(5), 3, "ours")),
                         changeTheirs: () => repository.Write(path, WithLine(Lines(5), 3, "theirs")));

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
                             repository.Write("A.cs", Lines(5));
                             repository.Write("B.cs", Lines(5));
                         },
                         changeOurs: () => repository.Write("A.cs", WithLine(Lines(5), 3, "ours")),
                         changeTheirs: () => repository.Write("B.cs", WithLine(Lines(5), 3, "theirs")));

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
            BuildHistory(makeBase: () => repository.Write(path, Lines(20)),
                         changeOurs: () => repository.Write(path, WithLine(Lines(20), 2, "ours")),
                         changeTheirs: () => repository.Write(path, WithLine(Lines(20), 18, "theirs")));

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
                             repository.Write("Shared.cs", Lines(20));
                             repository.Write("Conflict.cs", Lines(5));
                         },
                         changeOurs: () =>
                         {
                             repository.Write("Shared.cs", WithLine(Lines(20), 2, "ours"));
                             repository.Write("Conflict.cs", WithLine(Lines(5), 1, "ours"));
                         },
                         changeTheirs: () =>
                         {
                             repository.Write("Shared.cs", WithLine(Lines(20), 18, "theirs"));
                             repository.Write("Conflict.cs", WithLine(Lines(5), 1, "theirs"));
                         });
            repository.WriteFile("Untracked.txt", "not tracked\n");
            repository.WriteFile("Shared.cs", WithLine(Lines(20), 10, "modified, not staged"));
            repository.Write("Staged.cs", "staged, not committed\n");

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
            BuildHistory(makeBase: () => repository.Write("A.cs", Lines(5)),
                         changeOurs: () => repository.Write("A.cs", WithLine(Lines(5), 1, "ours")),
                         changeTheirs: () => repository.Write("A.cs", WithLine(Lines(5), 5, "theirs")));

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
            BuildHistory(makeBase: () => repository.Write(path, Lines(5)),
                         changeOurs: () => Commands.Remove(repo, path),
                         changeTheirs: () => repository.Write(path, WithLine(Lines(5), 3, "theirs")));

            TrialMerge deletedByOurs = RunTimed(ours, theirs);
            Assert.That(deletedByOurs.HasConflicts, Is.True);
            Assert.That(deletedByOurs.ConflictingPaths, Is.EqualTo(new[] { path }));

            TrialMerge deletedByTheirs = RunTimed(theirs, ours);
            Assert.That(deletedByTheirs.HasConflicts, Is.True);
            Assert.That(deletedByTheirs.ConflictingPaths, Is.EqualTo(new[] { path }));
        }

        /// <summary>
        /// Builds the history described in the remarks on this class, with the
        /// branches <see cref="ours"/> and <see cref="theirs"/>.
        /// </summary>
        /// <param name="makeBase">Stages the content of B.</param>
        /// <param name="changeOurs">Stages the changes O makes to B.</param>
        /// <param name="changeTheirs">Stages the changes T makes to B.</param>
        private void BuildHistory(Action makeBase, Action changeOurs, Action changeTheirs)
        {
            repository.BuildHistory(makeBase, ours, changeOurs, theirs, changeTheirs);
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
            string gitDirectory = Path.Combine(repository.Location, ".git") + Path.DirectorySeparatorChar;
            List<string> files = Directory.EnumerateFiles(repository.Location, "*", SearchOption.AllDirectories)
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
