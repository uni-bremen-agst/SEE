using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using NUnit.Framework;

namespace SEE.UI.Window.CallStackWindow
{
    /// <summary>
    /// Tests for the row texts and the selectability of frames in <see cref="CallStackWindow"/>.
    /// </summary>
    internal class TestCallStackWindow
    {
        /// <summary>
        /// Creates a stack frame for the tests.
        /// </summary>
        /// <param name="name">The function name.</param>
        /// <param name="path">The source path, or null for a frame without a source.</param>
        /// <param name="line">The line.</param>
        /// <returns>The stack frame.</returns>
        private static StackFrame Frame(string name, string path, int line)
        {
            return new StackFrame
            {
                Id = 1,
                Name = name,
                Line = line,
                Column = 1,
                Source = path == null ? null : new Source { Path = path, Name = System.IO.Path.GetFileName(path) }
            };
        }

        /// <summary>
        /// A frame with a source file shows its function, file name and line.
        /// </summary>
        [Test]
        public void LabelShowsFunctionFileAndLine()
        {
            string path = System.IO.Path.Combine("project", "src", "Program.cs");
            Assert.AreEqual("Main  Program.cs:12", CallStackWindow.Label(Frame("Main", path, 12)));
        }

        /// <summary>
        /// A frame without a source file says so instead of a file and line.
        /// </summary>
        [Test]
        public void LabelOfFrameWithoutSource()
        {
            Assert.AreEqual("System.Linq.Enumerable.Select  (no source)",
                            CallStackWindow.Label(Frame("System.Linq.Enumerable.Select", null, 0)));
        }

        /// <summary>
        /// A frame without a name gets a placeholder, so the row is never empty.
        /// </summary>
        [Test]
        public void LabelOfFrameWithoutName()
        {
            Assert.AreEqual("<unknown>  (no source)", CallStackWindow.Label(Frame(null, null, 0)));
        }

        /// <summary>
        /// A missing frame gives an empty label instead of throwing.
        /// </summary>
        [Test]
        public void LabelOfNullFrame()
        {
            Assert.AreEqual(string.Empty, CallStackWindow.Label(null));
        }

        /// <summary>
        /// A frame with a source file but no valid line shows the file without a line.
        /// </summary>
        [Test]
        public void LabelOfFrameWithoutLine()
        {
            string path = System.IO.Path.Combine("project", "src", "Program.cs");
            Assert.AreEqual("Main  Program.cs", CallStackWindow.Label(Frame("Main", path, 0)));
        }

        /// <summary>
        /// Only frames with a source path and a positive line can be selected.
        /// </summary>
        [Test]
        public void HasSource()
        {
            Assert.IsTrue(CallStackWindow.HasSource(Frame("Main", "Program.cs", 3)));
            Assert.IsFalse(CallStackWindow.HasSource(Frame("Main", null, 3)));
            Assert.IsFalse(CallStackWindow.HasSource(Frame("Main", "", 3)));
            Assert.IsFalse(CallStackWindow.HasSource(Frame("Main", "Program.cs", 0)));
            Assert.IsFalse(CallStackWindow.HasSource(null));
        }

        /// <summary>
        /// The current frame is the innermost frame with a source, skipping library frames.
        /// </summary>
        [Test]
        public void CurrentFrameSkipsFramesWithoutSource()
        {
            StackFrame library = Frame("System.Linq.Enumerable.Select", null, 0);
            StackFrame noLine = Frame("Generated", "Generated.cs", 0);
            StackFrame user = Frame("Main", "Program.cs", 7);
            StackFrame caller = Frame("Start", "Program.cs", 3);
            Assert.AreSame(user, CallStackWindow.CurrentFrame(new[] { library, noLine, user, caller }));
        }

        /// <summary>
        /// Without any frame that has a source, there is no current frame.
        /// </summary>
        [Test]
        public void CurrentFrameWithoutSource()
        {
            Assert.IsNull(CallStackWindow.CurrentFrame(new[] { Frame("Native", null, 0) }));
            Assert.IsNull(CallStackWindow.CurrentFrame(new StackFrame[0]));
            Assert.IsNull(CallStackWindow.CurrentFrame(null));
        }
    }
}
