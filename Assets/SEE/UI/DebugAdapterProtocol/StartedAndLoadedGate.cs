using System;
using Cysharp.Threading.Tasks;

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
        /// Runs <paramref name="load"/> and then <paramref name="settle"/>, and calls <see cref="Loaded"/>
        /// once both have ended, also if loading failed (an exception of <paramref name="load"/> is
        /// passed on afterwards). Otherwise a window whose file could not be read for an unexpected
        /// reason (e.g. no access) would keep the gate pending for good, and the code position would
        /// never be marked in it.
        /// </summary>
        /// <param name="load">Loads the content of the window.</param>
        /// <param name="settle">Runs after loading, e.g. waits a frame until a window that destroyed
        /// itself is gone; may be null.</param>
        /// <returns>A task that ends when <see cref="Loaded"/> has been called.</returns>
        internal async UniTask LoadedAfterAsync(Func<UniTask> load, Func<UniTask> settle = null)
        {
            try
            {
                await load();
            }
            finally
            {
                if (settle != null)
                {
                    await settle();
                }
                Loaded();
            }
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
