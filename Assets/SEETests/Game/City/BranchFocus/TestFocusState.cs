using NUnit.Framework;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Tests <see cref="FocusState"/>.
    /// </summary>
    internal class TestFocusState
    {
        /// <summary>
        /// The view is entered and left step by step, and only from the phases that allow it.
        /// </summary>
        [Test]
        public void EntersAndLeaves()
        {
            FocusState state = new(1);
            Assert.That(state.Leave(), Is.False);
            Assert.That(state.Enter(), Is.True);
            Assert.That(state.Enter(), Is.False);
            Assert.That(state.Progress, Is.EqualTo(0));
            state.Advance(0.5f);
            Assert.That(state.Phase, Is.EqualTo(FocusPhase.Entering));
            Assert.That(state.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            state.Advance(0.6f);
            Assert.That(state.Phase, Is.EqualTo(FocusPhase.Focus));
            Assert.That(state.Progress, Is.EqualTo(1));

            Assert.That(state.Leave(), Is.True);
            Assert.That(state.Leave(), Is.False);
            Assert.That(state.Progress, Is.EqualTo(0));
            state.Advance(2, mayArrive: false);
            Assert.That(state.Phase, Is.EqualTo(FocusPhase.Leaving));
            Assert.That(state.Progress, Is.EqualTo(1));
            state.Advance(0);
            Assert.That(state.Phase, Is.EqualTo(FocusPhase.Room));
        }

        /// <summary>
        /// The view can be left while entering it, and at once from every phase.
        /// </summary>
        /// <param name="steps">How many phases to go through before.</param>
        [Test]
        public void AbortsFromEveryPhase([Values(0, 1, 2, 3)] int steps)
        {
            FocusState state = new(1);
            if (steps > 0)
            {
                state.Enter();
            }
            if (steps > 1)
            {
                state.Advance(2);
            }
            if (steps > 2)
            {
                state.Leave();
            }
            state.Abort();
            Assert.That(state.Phase, Is.EqualTo(FocusPhase.Room));

            state.Enter();
            Assert.That(state.Leave(), Is.True);
        }

        /// <summary>
        /// One press of Escape does one thing: first it ends the text input, then it
        /// closes the menu, then it leaves the view.
        /// </summary>
        [Test]
        public void EscapeDoesOneThingPerPress()
        {
            FocusState state = new(0);
            state.Enter();
            state.Advance(1);
            state.Escape(false, true, () => false);

            // The key ends a text input, during which the shortcuts are off.
            Assert.That(state.Escape(true, false, () => false), Is.EqualTo(EscapeEffect.None));
            Assert.That(state.Escape(true, true, () => false), Is.EqualTo(EscapeEffect.None));

            Assert.That(state.Escape(true, true, () => true), Is.EqualTo(EscapeEffect.CloseMenu));
            Assert.That(state.Escape(false, true, () => false), Is.EqualTo(EscapeEffect.None));
            Assert.That(state.Escape(true, true, () => false), Is.EqualTo(EscapeEffect.Leave));

            state.Leave();
            Assert.That(state.Escape(true, true, () => false), Is.EqualTo(EscapeEffect.None));
        }
    }
}
