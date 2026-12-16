using Michsky.MUIP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SEE.Audio;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>Plays the existing local SEE interface sounds through the effect-volume service.</summary>
    internal sealed class OpeningMenuInteractionSound : MonoBehaviour, IPointerEnterHandler,
        IPointerDownHandler, ISelectHandler, ISubmitHandler
    {
        /// <summary>Prevents duplicate selection/hover events and excessive ticks while dragging.</summary>
        private float lastSound = float.NegativeInfinity;

        /// <summary>The last cue used to throttle repeated events for the same sound.</summary>
        private IAudioManager.SoundEffect lastCue;

        /// <summary>Whether this control currently accepts user interaction.</summary>
        private bool Interactable => (!TryGetComponent(out Selectable selectable) || selectable.IsInteractable())
            && (!TryGetComponent(out CustomDropdown dropdown) || dropdown.isInteractable)
            && (!TryGetComponent(out ButtonManager button) || button.isInteractable);

        /// <summary>Plays a short tick while a slider is dragged or changed with the keyboard.</summary>
        internal void Tick() => Play(IAudioManager.SoundEffect.MenuClickSound);

        /// <summary>Plays a sound only for an available control, with a short local throttle.</summary>
        /// <param name="sound">The existing SEE sound to play locally.</param>
        private void Play(IAudioManager.SoundEffect sound)
        {
            if (!Interactable || (sound == lastCue && Time.unscaledTime - lastSound < 0.06f))
            {
                return;
            }
            lastSound = Time.unscaledTime;
            lastCue = sound;
            AudioManagerImpl.EnqueueSoundEffect(sound);
        }

        /// <summary>Plays feedback when the pointer enters this control.</summary>
        /// <param name="_">The unused pointer event.</param>
        public void OnPointerEnter(PointerEventData _) => Play(IAudioManager.SoundEffect.HoverSound);

        /// <summary>Plays feedback when the primary pointer button presses this control.</summary>
        /// <param name="eventData">The pointer event containing the pressed button.</param>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                Tick();
            }
        }

        /// <summary>Plays feedback when keyboard navigation focuses this control.</summary>
        /// <param name="_">The unused selection event.</param>
        public void OnSelect(BaseEventData _) => Play(IAudioManager.SoundEffect.HoverSound);

        /// <summary>Plays feedback when keyboard navigation submits this control.</summary>
        /// <param name="_">The unused submit event.</param>
        public void OnSubmit(BaseEventData _) => Tick();
    }
}
