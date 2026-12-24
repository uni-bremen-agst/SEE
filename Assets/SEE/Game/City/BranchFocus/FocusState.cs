using System;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// The phases of the focus view of a <see cref="BranchCity"/>.
    /// </summary>
    internal enum FocusPhase
    {
        /// <summary>
        /// The player is in the room as usual.
        /// </summary>
        Room,
        /// <summary>
        /// The camera is moving from the player to the city.
        /// </summary>
        Entering,
        /// <summary>
        /// The camera circles around the city as the player wants.
        /// </summary>
        Focus,
        /// <summary>
        /// The camera is moving back to the player.
        /// </summary>
        Leaving
    }

    /// <summary>
    /// What a press of the Escape key does in the focus view.
    /// </summary>
    internal enum EscapeEffect
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None,
        /// <summary>
        /// Closes the context menu.
        /// </summary>
        CloseMenu,
        /// <summary>
        /// Leads back to the room.
        /// </summary>
        Leave
    }

    /// <summary>
    /// Which phase the focus view is in and how far a movement of the camera has got.
    /// </summary>
    /// <remarks>Pure logic without any effect on the scene, so that it can be tested on its own.</remarks>
    internal sealed class FocusState
    {
        /// <summary>
        /// The duration of the movement of the camera in either direction, in seconds.
        /// </summary>
        private readonly float duration;

        /// <summary>
        /// The time since the current movement has started, in seconds.
        /// </summary>
        private float elapsed;

        /// <summary>
        /// Whether keyboard shortcuts were enabled in the last frame; see <see cref="Escape"/>.
        /// </summary>
        private bool shortcutsWereEnabled;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="duration">The duration of the movement of the camera in either
        /// direction, in seconds.</param>
        internal FocusState(float duration)
        {
            this.duration = duration;
        }

        /// <summary>
        /// The current phase.
        /// </summary>
        internal FocusPhase Phase { get; private set; } = FocusPhase.Room;

        /// <summary>
        /// The share of the current movement that is done, from 0 to 1, starting and
        /// ending slowly. 1 if the camera is not moving.
        /// </summary>
        internal float Progress
        {
            get
            {
                if (Phase is FocusPhase.Room or FocusPhase.Focus || duration <= 0)
                {
                    return 1;
                }
                float share = Math.Min(elapsed / duration, 1);
                return share * share * (3 - 2 * share);
            }
        }

        /// <summary>
        /// Starts to enter the focus view, which is possible from the room only.
        /// </summary>
        /// <returns>True if it was started.</returns>
        internal bool Enter()
        {
            return Start(FocusPhase.Entering, Phase == FocusPhase.Room);
        }

        /// <summary>
        /// Starts to leave the focus view, which is possible while entering it, too.
        /// </summary>
        /// <returns>True if it was started; false if the player is in the room already
        /// or on the way there.</returns>
        internal bool Leave()
        {
            return Start(FocusPhase.Leaving, Phase is FocusPhase.Entering or FocusPhase.Focus);
        }

        /// <summary>
        /// Is back in the room at once, from any phase.
        /// </summary>
        internal void Abort()
        {
            Phase = FocusPhase.Room;
        }

        /// <summary>
        /// Lets time pass.
        /// </summary>
        /// <param name="time">The time passed, in seconds.</param>
        /// <param name="mayArrive">Whether a movement may end; otherwise, it waits at its end.</param>
        internal void Advance(float time, bool mayArrive = true)
        {
            elapsed += time;
            if (elapsed < duration || !mayArrive)
            {
                return;
            }
            if (Phase == FocusPhase.Entering)
            {
                Phase = FocusPhase.Focus;
            }
            else if (Phase == FocusPhase.Leaving)
            {
                Phase = FocusPhase.Room;
            }
        }

        /// <summary>
        /// What Escape does in this frame. To be called in every frame.
        /// </summary>
        /// <param name="isPressed">Whether the key was pressed in this frame.</param>
        /// <param name="shortcutsEnabled">Whether keyboard shortcuts are enabled. If they
        /// were not in the last frame, the key has just ended a text input or a dialog,
        /// which is all it is to do.</param>
        /// <param name="isMenuOpen">Tells whether a context menu is open. Asked only if it matters.</param>
        /// <returns>The effect, at most one per press.</returns>
        internal EscapeEffect Escape(bool isPressed, bool shortcutsEnabled, Func<bool> isMenuOpen)
        {
            bool counts = isPressed && shortcutsEnabled && shortcutsWereEnabled;
            shortcutsWereEnabled = shortcutsEnabled;
            if (!counts)
            {
                return EscapeEffect.None;
            }
            if (isMenuOpen())
            {
                return EscapeEffect.CloseMenu;
            }
            return Phase is FocusPhase.Entering or FocusPhase.Focus ? EscapeEffect.Leave : EscapeEffect.None;
        }

        /// <summary>
        /// Starts a movement of the camera.
        /// </summary>
        /// <param name="phase">The phase of the movement.</param>
        /// <param name="isPossible">Whether it may start.</param>
        /// <returns><paramref name="isPossible"/>.</returns>
        private bool Start(FocusPhase phase, bool isPossible)
        {
            if (isPossible)
            {
                Phase = phase;
                elapsed = 0;
            }
            return isPossible;
        }
    }
}
