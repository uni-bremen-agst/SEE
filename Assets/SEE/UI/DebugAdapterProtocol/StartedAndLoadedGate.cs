using System;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Runs an action once, as soon as both a newly opened window has started and its content has
    /// been loaded, in whichever order these happen. Used by <see cref="DebugAdapterProtocolSession"/>
    /// to mark the code position in a new code window only after its file text is there: before,
    /// the window holds a one-line placeholder, and a line marked in it is lost when the text arrives.
    /// </summary>
    internal sealed class StartedAndLoadedGate
    {
        /// <summary>The action to run.</summary>
        private readonly Action action;

        /// <summary>Whether the window still exists; the action is not run if it is gone.</summary>
        private readonly Func<bool> isAlive;

        /// <summary>Whether <see cref="Started"/> was called.</summary>
        private bool started;

        /// <summary>Whether <see cref="Loaded"/> was called.</summary>
        private bool loaded;

        /// <summary>Constructor.</summary>
        /// <param name="action">The action to run once both have happened.</param>
        /// <param name="isAlive">Whether the window still exists when both have happened.</param>
        internal StartedAndLoadedGate(Action action, Func<bool> isAlive)
        {
            this.action = action ?? throw new ArgumentNullException(nameof(action));
            this.isAlive = isAlive ?? throw new ArgumentNullException(nameof(isAlive));
        }

        /// <summary>
        /// Whether the gate is still waiting for <see cref="Started"/> or <see cref="Loaded"/>.
        /// </summary>
        internal bool IsPending { get; private set; } = true;

        /// <summary>To be called once the window has started.</summary>
        internal void Started()
        {
            started = true;
            RunIfReady();
        }

        /// <summary>To be called once the content of the window has been loaded.</summary>
        internal void Loaded()
        {
            loaded = true;
            RunIfReady();
        }

        /// <summary>
        /// Runs the action if both have happened and it has not run yet, unless the window is gone.
        /// </summary>
        private void RunIfReady()
        {
            if (!IsPending || !started || !loaded)
            {
                return;
            }
            IsPending = false;
            if (isAlive())
            {
                action();
            }
        }
    }
}
