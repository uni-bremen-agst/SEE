#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using SEE.UI.DebugAdapterProtocol;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Unit tests for the breakpoint tool of <see cref="AgentDebugger"/>. They use a temporary
    /// file given by its absolute path, so no city is needed.
    /// </summary>
    internal class TestAgentDebugger
    {
        /// <summary>A temporary source file with three lines.</summary>
        private string file;

        /// <summary>The path the breakpoints of <see cref="file"/> are stored under.</summary>
        private string breakpointPath;

        /// <summary>The tools under test.</summary>
        private AgentDebugger debugger;

        /// <summary>Creates the temporary file.</summary>
        [SetUp]
        public void SetUp()
        {
            file = Path.Combine(Path.GetTempPath(), "SEE-AgentDebugger-" + Guid.NewGuid().ToString("N") + ".cs");
            File.WriteAllText(file, "class A\n{\n}\n");
            breakpointPath = Path.GetFullPath(file).Replace('/', '\\');
            debugger = new AgentDebugger(new SourceLocator());
        }

        /// <summary>Removes the breakpoints of the file and deletes it.</summary>
        [TearDown]
        public void TearDown()
        {
            for (int line = 1; line <= 10; line++)
            {
                DebugBreakpointManager.RemoveBreakpoint(breakpointPath, line);
            }
            File.Delete(file);
        }

        /// <summary>A line behind the end of the file is rejected without changing the breakpoints.</summary>
        [Test]
        public void LineOutsideTheFileIsRejected()
        {
            JObject answer = debugger.SetBreakpoint(file, 4, add: true);
            Assert.IsFalse((bool)answer["ok"], (string)answer["message"]);
            StringAssert.Contains("outside", (string)answer["message"]);
            Assert.IsFalse(DebugBreakpointManager.Breakpoints.TryGetValue(breakpointPath, out var lines)
                           && lines.ContainsKey(4));
        }

        /// <summary>The last line of the file can take a breakpoint, which can be removed again.</summary>
        [Test]
        public void LastLineIsAccepted()
        {
            Assert.IsTrue((bool)debugger.SetBreakpoint(file, 3, add: true)["ok"]);
            Assert.IsTrue(DebugBreakpointManager.Breakpoints[breakpointPath].ContainsKey(3));
            Assert.IsTrue((bool)debugger.SetBreakpoint(file, 3, add: false)["ok"]);
            Assert.IsFalse(DebugBreakpointManager.Breakpoints[breakpointPath].ContainsKey(3));
        }

        /// <summary>A missing file is reported instead of storing a breakpoint for it.</summary>
        [Test]
        public void MissingFileIsRejected()
        {
            string missing = file + ".missing";
            JObject answer = debugger.SetBreakpoint(missing, 1, add: true);
            Assert.IsFalse((bool)answer["ok"], (string)answer["message"]);
            Assert.IsFalse(DebugBreakpointManager.Breakpoints.ContainsKey(Path.GetFullPath(missing).Replace('/', '\\')));
        }
    }
}
#endif
