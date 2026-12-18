#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Unit tests for how <see cref="SourceLocator"/> matches a requested file against the files
    /// of cities, in particular of two projects that both contain src/Program.cs.
    /// </summary>
    internal class TestSourceLocator
    {
        /// <summary>The source code directory of project A.</summary>
        private static readonly string projectA = Path.Combine(Path.GetTempPath(), "SEE-SourceLocator", "A");

        /// <summary>The source code directory of project B.</summary>
        private static readonly string projectB = Path.Combine(Path.GetTempPath(), "SEE-SourceLocator", "B");

        /// <summary>The qualified path of src/Program.cs in <paramref name="project"/>.</summary>
        private static string ProgramIn(string project) => SourceLocator.Qualify(project, "src/Program.cs");

        /// <summary>An absolute request selects the project it lies in, and only that one.</summary>
        [Test]
        public void AbsoluteRequestSelectsItsProject()
        {
            string wanted = ProgramIn(projectB);
            Assert.AreEqual(int.MaxValue, SourceLocator.Score(wanted, ProgramIn(projectB), exactIsBest: true));
            Assert.AreEqual(0, SourceLocator.Score(wanted, ProgramIn(projectA), exactIsBest: true));
        }

        /// <summary>A relative request matches both projects equally, so it is ambiguous.</summary>
        [Test]
        public void RelativeRequestMatchesBothProjectsEqually()
        {
            int scoreA = SourceLocator.Score("src/Program.cs", ProgramIn(projectA), exactIsBest: true);
            int scoreB = SourceLocator.Score("src/Program.cs", ProgramIn(projectB), exactIsBest: true);
            Assert.Greater(scoreA, 0);
            Assert.AreEqual(scoreA, scoreB);
            Assert.AreNotEqual(ProgramIn(projectA), ProgramIn(projectB));
        }

        /// <summary>
        /// A relative node path of a city without source code directory is no better than a
        /// qualified path of another project that ends with it.
        /// </summary>
        [Test]
        public void EqualRelativeNodePathIsNotBetterThanSuffix()
        {
            Assert.IsNull(SourceLocator.Qualify(null, "src/Program.cs"));
            Assert.AreEqual(SourceLocator.Score("src/Program.cs", ProgramIn(projectA), exactIsBest: true),
                            SourceLocator.Score("src/Program.cs", "src/Program.cs", exactIsBest: false));
        }

        /// <summary>
        /// An absolute request outside every city's source code directory (project B, not loaded)
        /// does not fall back to project A's file with the same node path.
        /// </summary>
        [Test]
        public void AbsoluteRequestDoesNotFallBackToAnotherProject()
        {
            string wanted = ProgramIn(projectB);
            const string relative = "src/Program.cs";
            (int, int, string)[] all =
            {
                (SourceLocator.Score(wanted, ProgramIn(projectA), exactIsBest: true),
                 SourceLocator.Score(wanted, relative, exactIsBest: false), "A")
            };
            Assert.AreEqual(0, all[0].Item1);
            Assert.Greater(all[0].Item2, 0);

            Assert.IsEmpty(SourceLocator.Candidates(all, wantedIsAbsolute: true, out List<string> elsewhere));
            CollectionAssert.AreEqual(new[] { "A" }, elsewhere);
        }

        /// <summary>A relative request still falls back to the node paths.</summary>
        [Test]
        public void RelativeRequestFallsBackToNodePaths()
        {
            (int, int, string)[] all = { (0, 5, "A") };
            List<(int score, string item)> candidates =
                SourceLocator.Candidates(all, wantedIsAbsolute: false, out List<string> elsewhere);
            CollectionAssert.AreEqual(new[] { (5, "A") }, candidates);
            Assert.IsEmpty(elsewhere);
        }

        /// <summary>A match of a qualified path wins over matches of node paths.</summary>
        [Test]
        public void QualifiedMatchesComeFirst()
        {
            (int, int, string)[] all = { (int.MaxValue, 14, "B"), (0, 14, "A") };
            List<(int score, string item)> candidates =
                SourceLocator.Candidates(all, wantedIsAbsolute: true, out List<string> elsewhere);
            CollectionAssert.AreEqual(new[] { (int.MaxValue, "B") }, candidates);
            Assert.IsEmpty(elsewhere);
        }

        /// <summary>Qualified paths use '/' and resolve "..".</summary>
        [Test]
        public void QualifiedPathsAreNormalized()
        {
            string qualified = SourceLocator.Qualify(projectA, "src/../src/Program.cs");
            Assert.AreEqual(ProgramIn(projectA), qualified);
            Assert.IsFalse(qualified.Contains("\\"));
        }
    }
}
#endif
