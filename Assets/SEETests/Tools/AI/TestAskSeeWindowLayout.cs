using NUnit.Framework;
using UnityEngine;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Unit tests for <see cref="AskSeeWindowLayout"/>, the size calculations of the resizable
    /// Ask SEE window.
    /// </summary>
    internal class TestAskSeeWindowLayout
    {
        /// <summary>A screen of 1920 x 1080 pixels.</summary>
        private static readonly Vector2 screen = new(1920, 1080);

        /// <summary>
        /// The grip is the square of <see cref="AskSeeWindowLayout.GripSize"/> in the
        /// bottom-right corner of the window.
        /// </summary>
        [Test]
        public void TestGripIsInBottomRightCorner()
        {
            Rect grip = AskSeeWindowLayout.GripRect(new Vector2(600, 400));

            Assert.That(grip.xMax, Is.EqualTo(600));
            Assert.That(grip.yMax, Is.EqualTo(400));
            Assert.That(grip.width, Is.EqualTo(AskSeeWindowLayout.GripSize));
            Assert.That(grip.height, Is.EqualTo(AskSeeWindowLayout.GripSize));
        }

        /// <summary>
        /// Dragging the grip by some pixels changes the size by exactly as many pixels, in both
        /// directions.
        /// </summary>
        [Test]
        public void TestResizeFollowsTheMouse()
        {
            Vector2 position = new(20, 20);
            Vector2 windowSize = new(620, 420);
            Vector2 grabbedAt = new(612, 412);
            Vector2 grabOffset = windowSize - grabbedAt;

            Vector2 larger = AskSeeWindowLayout.Resize(position, grabbedAt + new Vector2(100, 50), grabOffset, screen);
            Vector2 smaller = AskSeeWindowLayout.Resize(position, grabbedAt - new Vector2(60, 40), grabOffset, screen);

            Assert.That(larger, Is.EqualTo(new Vector2(720, 470)));
            Assert.That(smaller, Is.EqualTo(new Vector2(560, 380)));
        }

        /// <summary>
        /// Dragging the grip far to the top-left stops at the minimum size.
        /// </summary>
        [Test]
        public void TestResizeStopsAtMinimumSize()
        {
            Vector2 size = AskSeeWindowLayout.Resize(new Vector2(20, 20), new Vector2(5, 5), Vector2.zero, screen);

            Assert.That(size, Is.EqualTo(AskSeeWindowLayout.MinimumSize));
        }

        /// <summary>
        /// Dragging the grip beyond the right and bottom edges of the screen stops at the edges.
        /// </summary>
        [Test]
        public void TestResizeStopsAtScreenEdge()
        {
            Vector2 position = new(100, 200);

            Vector2 size = AskSeeWindowLayout.Resize(position, new Vector2(5000, 5000), Vector2.zero, screen);

            Assert.That(size, Is.EqualTo(new Vector2(1820, 880)));
        }

        /// <summary>
        /// A window that is already on the screen and not smaller than the minimum is unchanged.
        /// </summary>
        [Test]
        public void TestKeepOnScreenKeepsVisibleWindow()
        {
            Rect window = new(20, 20, 620, 420);

            Assert.That(AskSeeWindowLayout.KeepOnScreen(window, screen), Is.EqualTo(window));
        }

        /// <summary>
        /// A window dragged partly beyond the bottom-right edges is moved back onto the screen
        /// without changing its size; one beyond the top-left edges likewise.
        /// </summary>
        [Test]
        public void TestKeepOnScreenMovesWindowBack()
        {
            Rect beyondBottomRight = AskSeeWindowLayout.KeepOnScreen(new Rect(1700, 900, 620, 420), screen);
            Rect beyondTopLeft = AskSeeWindowLayout.KeepOnScreen(new Rect(-50, -30, 620, 420), screen);

            Assert.That(beyondBottomRight, Is.EqualTo(new Rect(1300, 660, 620, 420)));
            Assert.That(beyondTopLeft, Is.EqualTo(new Rect(0, 0, 620, 420)));
        }

        /// <summary>
        /// When the screen gets smaller than the window, the window is shrunk to the screen
        /// and placed in its top-left corner.
        /// </summary>
        [Test]
        public void TestKeepOnScreenShrinksWindowOnSmallScreen()
        {
            Vector2 smallScreen = new(800, 600);

            Rect window = AskSeeWindowLayout.KeepOnScreen(new Rect(300, 100, 1200, 900), smallScreen);

            Assert.That(window, Is.EqualTo(new Rect(0, 0, 800, 600)));
        }

        /// <summary>
        /// A window smaller than the minimum size is enlarged to it.
        /// </summary>
        [Test]
        public void TestKeepOnScreenEnforcesMinimumSize()
        {
            Rect window = AskSeeWindowLayout.KeepOnScreen(new Rect(20, 20, 100, 50), screen);

            Assert.That(window.size, Is.EqualTo(AskSeeWindowLayout.MinimumSize));
        }

        /// <summary>
        /// On a screen smaller than the minimum size, the window fills the screen instead of
        /// sticking out of it.
        /// </summary>
        [Test]
        public void TestKeepOnScreenPrefersScreenOverMinimumSize()
        {
            Vector2 tinyScreen = new(400, 250);

            Rect window = AskSeeWindowLayout.KeepOnScreen(new Rect(10, 10, 620, 420), tinyScreen);

            Assert.That(window, Is.EqualTo(new Rect(0, 0, 400, 250)));
        }
    }
}
