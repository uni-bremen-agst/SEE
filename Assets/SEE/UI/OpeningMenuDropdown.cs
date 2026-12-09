using Michsky.MUIP;
using UnityEngine;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Keeps a local MUIP dropdown's disabled appearance in sync with its interaction state.
    /// </summary>
    internal sealed class OpeningMenuDropdown : MonoBehaviour
    {
        /// <summary>
        /// The selector whose state is reflected.
        /// </summary>
        private CustomDropdown dropdown;

        /// <summary>
        /// The opacity and raycast group of this selector.
        /// </summary>
        private CanvasGroup visual;

        /// <summary>
        /// Connects the selector to its visual group.
        /// </summary>
        /// <param name="selector">The menu's MUIP selector.</param>
        /// <param name="group">The local CanvasGroup.</param>
        internal void Initialize(CustomDropdown selector, CanvasGroup group)
        {
            dropdown = selector;
            visual = group;
            Refresh();
        }

        /// <summary>
        /// Closes a disabled selector and updates its appearance and interaction state.
        /// </summary>
        internal void Refresh()
        {
            if (!dropdown.isInteractable && dropdown.isOn && dropdown.isActiveAndEnabled)
            {
                dropdown.Animate();
            }
            visual.alpha = dropdown.isInteractable ? 1 : 0.35f;
            visual.interactable = dropdown.isInteractable;
            visual.blocksRaycasts = dropdown.isInteractable;
        }
    }
}
