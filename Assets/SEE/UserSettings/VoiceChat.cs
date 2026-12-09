using Dissonance;
using Dissonance.Audio.Capture;
using Dissonance.Config;
using System;
using UnityEngine;

/// <summary>
/// Persistent user settings for SEE.
/// </summary>
namespace SEE.UserSettings
{
    /// <summary>
    /// The kinds of voice-chats system we support. None means no voice
    /// chat whatsoever.
    /// </summary>
    public enum VoiceChatSystems
    {
        None = 0,       // no voice chat
        Dissonance = 1, // Dissonance voice chat
        LiveKit = 2,    // LiveKit voice chat
    }

    /// <summary>
    /// Configures the voice chat system selected in user settings.
    /// </summary>
    [Serializable]
    internal static class VoiceChat
    {
        /// <summary>
        /// Whether Dissonance applies its noise suppression. Enabling preserves an existing strength.
        /// </summary>
        internal static bool DissonanceNoiseSuppression
        {
            get => VoiceSettings.Instance.DenoiseAmount != NoiseSuppressionLevels.Disabled;
            set
            {
                if (value != DissonanceNoiseSuppression)
                {
                    VoiceSettings.Instance.DenoiseAmount = value ? NoiseSuppressionLevels.High : NoiseSuppressionLevels.Disabled;
                }
            }
        }

        /// <summary>
        /// Whether Dissonance applies its echo cancellation. Enabling preserves an existing strength.
        /// </summary>
        internal static bool DissonanceEchoCancellation
        {
            get => VoiceSettings.Instance.AecSuppressionAmount != AecSuppressionLevels.Disabled;
            set
            {
                if (value != DissonanceEchoCancellation)
                {
                    VoiceSettings.Instance.AecSuppressionAmount = value ? AecSuppressionLevels.High : AecSuppressionLevels.Disabled;
                }
            }
        }

        /// <summary>The selected backend's noise suppression preference.</summary>
        internal static bool NoiseSuppression
        {
            get => UserSetting.Instance.VoiceChat == VoiceChatSystems.Dissonance
                ? DissonanceNoiseSuppression : UserSetting.Instance.Audio.Microphone.NoiseSuppression;
            set
            {
                if (UserSetting.Instance.VoiceChat == VoiceChatSystems.Dissonance)
                {
                    DissonanceNoiseSuppression = value;
                }
                else
                {
                    UserSetting.Instance.Audio.Microphone.NoiseSuppression = value;
                }
            }
        }

        /// <summary>The selected backend's echo cancellation preference.</summary>
        internal static bool EchoCancellation
        {
            get => UserSetting.Instance.VoiceChat == VoiceChatSystems.Dissonance
                ? DissonanceEchoCancellation : UserSetting.Instance.Audio.Microphone.EchoCancellation;
            set
            {
                if (UserSetting.Instance.VoiceChat == VoiceChatSystems.Dissonance)
                {
                    DissonanceEchoCancellation = value;
                }
                else
                {
                    UserSetting.Instance.Audio.Microphone.EchoCancellation = value;
                }
            }
        }

        /// <summary>
        /// Starts the selected <see cref="VoiceChatSystems"/> backend.
        /// </summary>
        /// <param name="voiceChatSystem">The kind of voice chat.</param>
        public static void StartVoiceChat(VoiceChatSystems voiceChatSystem)
        {
            switch (voiceChatSystem)
            {
                case VoiceChatSystems.Dissonance:
                    EnableDissonance(true);
                    break;
                case VoiceChatSystems.None:
                    EnableDissonance(false);
                    break;
                case VoiceChatSystems.LiveKit:
                    EnableDissonance(false);
                    break;
                default:
                    EnableDissonance(false);
                    throw new NotImplementedException($"Unhanded voice chat option {voiceChatSystem}.");
            }
        }

        /// <summary>
        /// Shuts down the voice chat system.
        /// </summary>
        /// <param name="voiceChatSystem">The kind of voice chat.</param>
        public static void EndVoiceChat(VoiceChatSystems voiceChatSystem)
        {
            switch (voiceChatSystem)
            {
                case VoiceChatSystems.None:
                    // nothing to be done
                    break;
                case VoiceChatSystems.Dissonance:
                    // nothing to be done
                    break;
                case VoiceChatSystems.LiveKit:
                    // Nothing to do here
                    break;
                default:
                    throw new NotImplementedException($"Unhanded voice chat option {voiceChatSystem}.");
            }
        }

        /// <summary>
        /// Enables/disables Dissonance as the voice chat system.
        /// </summary>
        /// <param name="enable">Whether to enable Dissonance.</param>
        private static void EnableDissonance(bool enable)
        {
            // The DissonanceComms is initially active and the local player is not muted and not deafened.
            DissonanceComms dissonanceComms = UnityEngine.Object.FindAnyObjectByType<DissonanceComms>(FindObjectsInactive.Include);
            if (dissonanceComms != null)
            {
                if (enable)
                {
                    Microphone microphone = UserSetting.Instance.Audio.Microphone;
                    dissonanceComms.MicrophoneName = string.IsNullOrEmpty(microphone.MicrophoneDevice)
                        ? null
                        : microphone.MicrophoneDevice;
                }

                dissonanceComms.IsMuted = !enable;
                dissonanceComms.IsDeafened = !enable;
                dissonanceComms.enabled = enable;
            }
            else
            {
                Debug.LogError($"There is no {typeof(DissonanceComms)} in the current scene.\n");
            }
        }
    }
}
