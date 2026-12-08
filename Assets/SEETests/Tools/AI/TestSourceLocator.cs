#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
