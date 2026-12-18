#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

        /// <summary>
        /// A stop that the debug adapter reports before it answers the launch request (e.g. at a
        /// breakpoint in the first line) marks the debuggee as running first, so that its state is
        /// fetched and debug_status does not wait for it forever; so does a stop before the answer
        /// to a continue or step request. Later stops while it is stopped need nothing.
        /// </summary>
        [Test]
        public void StopBeforeTheLaunchAnswerFetchesItsState()
        {
            // The first stop since the launch request, before its answer: not running yet.
            Assert.IsTrue(DebugAdapterProtocolSession.MustMarkRunningBeforeStop(false, false, 0, 0));
            // The same after a restart while stopped (two stops before the restart request).
            Assert.IsTrue(DebugAdapterProtocolSession.MustMarkRunningBeforeStop(false, false, 2, 2));
            // The launch was answered first: the debuggee runs already.
            Assert.IsFalse(DebugAdapterProtocolSession.MustMarkRunningBeforeStop(false, true, 0, 0));
            // A stop before the answer to a continue or step request.
            Assert.IsTrue(DebugAdapterProtocolSession.MustMarkRunningBeforeStop(true, false, 3, 0));
            // Not the first stop since the launch, and no request pending.
            Assert.IsFalse(DebugAdapterProtocolSession.MustMarkRunningBeforeStop(false, false, 1, 0));
        }

        /// <summary>A line behind the end of the file is rejected without changing the breakpoints.</summary>
        [Test]
        public void LineOutsideTheFileIsRejected()
        {
            JObject answer = debugger.SetBreakpoint(file, 4, add: true);
            Assert.IsFalse((bool)answer["ok"], (string)answer["message"]);
            StringAssert.Contains("outside", (string)answer["message"]);
            Assert.IsFalse(DebugBreakpointManager.Breakpoints.TryGetValue(breakpointPath, out Dictionary<int, SourceBreakpoint> lines)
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

        /// <summary>
        /// Paths of the same file that differ in case (on Windows) or separators share one entry,
        /// so the breakpoints sent to the debug adapter for that file include all of them, and
        /// the events name the path of that entry.
        /// </summary>
        [Test]
        public void SpellingsOfOneFileShareTheirBreakpoints()
        {
            bool windows = Path.DirectorySeparatorChar == '\\';
            string other = windows ? breakpointPath.ToUpperInvariant().Replace('\\', '/') : breakpointPath;
            string notified = null;
            void Remember(string path, int line) => notified = path;
            DebugBreakpointManager.OnBreakpointAdded += Remember;
            try
            {
                Assert.IsTrue(DebugBreakpointManager.AddBreakpoint(breakpointPath, 1));
                Assert.IsTrue(DebugBreakpointManager.AddBreakpoint(other, 3));
                Assert.AreEqual(breakpointPath, notified);
                Assert.IsFalse(DebugBreakpointManager.AddBreakpoint(other, 1), "line 1 is set already");
                CollectionAssert.AreEquivalent(new[] { 1, 3 }, DebugBreakpointManager.Breakpoints[breakpointPath].Keys);
                Assert.AreEqual(1, DebugBreakpointManager.Breakpoints.Keys.Count(k => DebugBreakpointManager.SamePath(k, breakpointPath)));
                Assert.IsTrue(DebugBreakpointManager.RemoveBreakpoint(other, 1));
                CollectionAssert.AreEquivalent(new[] { 3 }, DebugBreakpointManager.Breakpoints[breakpointPath].Keys);
            }
            finally
            {
                DebugBreakpointManager.OnBreakpointAdded -= Remember;
            }
        }

        /// <summary>Different files keep different entries; on Linux and macOS case matters.</summary>
        [Test]
        public void DifferentFilesAreNotMerged()
        {
            Assert.IsFalse(DebugBreakpointManager.SamePath(@"C:\a\x.cs", @"C:\a\y.cs"));
            Assert.IsTrue(DebugBreakpointManager.SamePath(@"C:\a\x.cs", "C:/a/x.cs"));
            Assert.AreEqual(Path.DirectorySeparatorChar == '\\',
                            DebugBreakpointManager.SamePath(@"C:\a\x.cs", @"c:\A\X.CS"));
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
