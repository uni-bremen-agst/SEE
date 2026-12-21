using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.Utils;

namespace SEE.UI.Window.CodeWindow
{
    /// <summary>
    /// Tests which line a <see cref="CodeWindow"/> shows after it has started.
    /// </summary>
    internal class TestCodeWindowScrolling : TestUI
    {
        /// <summary>
        /// Name of the canvas created by <see cref="PlatformDependentComponent"/>.
        /// </summary>
        private const string canvasName = "UI Canvas";

        /// <summary>
        /// Time in seconds after which the scroll animation is certainly finished.
        /// </summary>
        private const float scrollDuration = 1.5f;

        /// <summary>
        /// Game object holding the code window.
        /// </summary>
        private GameObject windowOwner;

        /// <summary>
        /// The code window under test.
        /// </summary>
        private CodeWindow codeWindow;

        /// <summary>
        /// How often <see cref="CodeWindow.ScrollEvent"/> was invoked.
        /// </summary>
        private int scrollEvents;

        /// <summary>
        /// Whether there was a canvas before the test.
        /// </summary>
        private bool canvasExisted;

        /// <summary>
        /// Creates the code window, which is neither filled nor started yet.
        /// </summary>
        [SetUp]
        public void CreateCodeWindow()
        {
            canvasExisted = GameObject.Find(canvasName) != null;
            windowOwner = new GameObject("Code window owner");
            codeWindow = windowOwner.AddComponent<CodeWindow>();
            /// The window is started by <see cref="StartWindow"/>. It remains disabled, because
            /// its updates would require a local player.
            codeWindow.enabled = false;
            codeWindow.Title = "Scrolling.cs";
            scrollEvents = 0;
            codeWindow.ScrollEvent.AddListener(() => scrollEvents++);
        }

        /// <summary>
        /// Destroys the code window and the canvas if it was created by the test.
        /// </summary>
        /// <returns>An enumerator that waits for the destruction.</returns>
        [UnityTearDown]
        public IEnumerator DestroyCodeWindow()
        {
            Destroyer.Destroy(windowOwner);
            GameObject canvas = GameObject.Find(canvasName);
            if (!canvasExisted && canvas != null)
            {
                Destroyer.Destroy(canvas);
            }
            yield return null;
        }

        /// <summary>
        /// A line set before the window has started is scrolled to when it starts.
        /// </summary>
        /// <returns>An enumerator that waits for the scroll animation.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator TestScrollsToLineSetBeforeStart()
        {
            const int line = 100;
            EnterLines(200);
            codeWindow.ScrolledVisibleLine = line;

            StartWindow();

            Assert.That(codeWindow.ScrolledVisibleLine, Is.EqualTo(line));
            yield return new WaitForSeconds(scrollDuration);
            // The preceding line may be visible at the top, too.
            Assert.That(codeWindow.ScrolledVisibleLine, Is.InRange(line - 1, line));
        }

        /// <summary>
        /// The window shows the beginning of the file and does not scroll if no line was set.
        /// </summary>
        /// <returns>An enumerator that waits for a possible scroll animation.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator TestDoesNotScrollByDefault()
        {
            EnterLines(200);

            StartWindow();
            yield return new WaitForSeconds(scrollDuration);

            Assert.That(codeWindow.ScrolledVisibleLine, Is.EqualTo(1));
            Assert.That(scrollEvents, Is.Zero);
        }

        /// <summary>
        /// The visible line of a file that fits into the window is always the first one,
        /// even if another line was set.
        /// </summary>
        /// <param name="line">The line set before the window has started.</param>
        /// <returns>An enumerator that waits for a possible scroll animation.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator TestShortFileShowsFirstLine([Values(1, 3)] int line)
        {
            EnterLines(3);
            codeWindow.ScrolledVisibleLine = line;

            StartWindow();
            yield return new WaitForSeconds(scrollDuration);

            Assert.That(codeWindow.ScrolledVisibleLine, Is.EqualTo(1));
        }

        /// <summary>
        /// Fills the code window with the given number of lines.
        /// </summary>
        /// <param name="count">The number of lines.</param>
        private void EnterLines(int count)
        {
            codeWindow.EnterFromText(Enumerable.Range(1, count).Select(i => $"line {i}").ToArray());
        }

        /// <summary>
        /// Starts the code window without enabling it.
        /// </summary>
        private void StartWindow()
        {
            MethodInfo start = typeof(PlatformDependentComponent).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(start, Is.Not.Null, "Could not find method 'Start'.");
            start.Invoke(codeWindow, null);
        }
    }
}
