using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;
using NUnit.Framework;
using SEE.VCS;

namespace SEE.Issues
{
    /// <summary>
    /// Tests for <see cref="CommitLinkStrategy"/>.
    /// </summary>
    internal class TestCommitLinkStrategy
    {
        /// <summary>
        /// The author of all commits.
        /// </summary>
        private const string developer = "Jane Doe";

        /// <summary>
        /// The repository searched by the strategy.
        /// </summary>
        private ThrowawayRepository repository;

        /// <summary>
        /// Creates an empty repository.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            repository = new ThrowawayRepository("see-issue-links", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        }

        /// <summary>
        /// Deletes the repository.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            repository.Dispose();
        }

        /// <summary>
        /// Returns the files linked to the issue with the given <paramref name="key"/>.
        /// </summary>
        /// <param name="key">The key of the issue.</param>
        /// <returns>The references to the files.</returns>
        private IList<NodeReference> Find(string key)
        {
            return new CommitLinkStrategy(repository.Configuration()).FindReferences(new Issue { Id = "1", Key = key });
        }

        [Test]
        public void TestChangedFiles()
        {
            Commit first = repository.Make("Initial commit", "src/A.cs", "a", developer, 0);
            Commit second = repository.Make("Improve A (#4)\n\nDetails", "src/A.cs", "b", developer, 1, first);
            repository.Branch(second);

            IList<NodeReference> references = Find("#4");

            Assert.That(references, Has.Count.EqualTo(1));
            Assert.That(references[0].Kind, Is.EqualTo(NodeReferenceKind.RepositoryPath));
            Assert.That(references[0].Value, Is.EqualTo("src/A.cs"));
            Assert.That(references[0].Evidence, Is.EqualTo($"{second.Sha.Substring(0, 10)} \"Improve A (#4)\""));
        }

        [Test]
        public void TestInitialCommit()
        {
            repository.Branch(repository.Make("SEE-7: Start", "A.cs", "a", developer, 0));

            Assert.That(Find("SEE-7").Select(reference => reference.Value), Is.EqualTo(new[] { "A.cs" }));
        }

        [TestCase("#4", "Fix #42", Description = "Longer number")]
        [TestCase("#4", "See owner/repository#4", Description = "Issue of another project")]
        [TestCase("SEE-7", "Fix SEE-70", Description = "Longer number")]
        [TestCase("SEE-7", "Fix OLDSEE-7", Description = "Longer project key")]
        [TestCase("", "Fix", Description = "Issue without key")]
        public void TestOtherIssues(string key, string message)
        {
            repository.Branch(repository.Make(message, "A.cs", "a", developer, 0));

            Assert.That(Find(key), Is.Empty);
        }

        [Test]
        public void TestMergeCommitIsComparedToFirstParent()
        {
            Commit start = repository.Make("Initial commit", "A.cs", "a", developer, 0);
            Commit main = repository.Make("On main", "A.cs", "b", developer, 1, start);
            Commit branch = repository.Make("On branch", "B.cs", "b", developer, 2, start);
            repository.Branch(repository.Make("Merge (#5)", "A.cs", "c", developer, 3, main, branch));

            Assert.That(Find("#5").Select(reference => reference.Value), Is.EqualTo(new[] { "A.cs" }));
        }
    }
}
