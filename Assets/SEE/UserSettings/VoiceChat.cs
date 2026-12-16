using Dissonance;
using Dissonance.Audio.Capture;
using Dissonance.Config;
using Dissonance.Networking;
using SEE.Tools.LiveKit;
using System;
using System.Linq;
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
        /// The Dissonance network component suspended before Netcode shutdown, if any.
        /// </summary>
        private static Behaviour suspendedNetwork;

        /// <summary>
        /// Whether Dissonance applies its noise suppression. Enabling after disabling selects High.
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
        /// Whether Dissonance applies its echo cancellation. Enabling after disabling selects High.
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
        /// Resolves an available microphone, using the system default for an empty or unavailable selection.
        /// </summary>
        /// <param name="device">The configured device name, which may be null or empty.</param>
        /// <param name="devices">The non-null list of available microphone names.</param>
        /// <returns>The selected device name, or null to let Unity choose the system default.</returns>
        internal static string ResolveMicrophoneDevice(string device, string[] devices)
        {
            return !string.IsNullOrEmpty(device) && devices.Contains(device) ? device : null;
        }

        /// <summary>
        /// Applies a changed microphone preference to the voice backend already running in the scene.
        /// </summary>
        /// <param name="device">The configured device name, or null or empty for the system default.</param>
        /// <param name="system">The selected voice chat backend.</param>
        internal static void ApplyMicrophoneDevice(string device, VoiceChatSystems system)
        {
            if (system == VoiceChatSystems.Dissonance)
            {
                DissonanceComms comms = UnityEngine.Object.FindAnyObjectByType<DissonanceComms>(FindObjectsInactive.Include);
                if (comms != null)
                {
                    comms.MicrophoneName = ResolveMicrophoneDevice(device, UnityEngine.Microphone.devices);
                }
            }
            else if (system == VoiceChatSystems.LiveKit)
            {
                foreach (LiveKitManager manager in UnityEngine.Object.FindObjectsByType<LiveKitManager>(FindObjectsSortMode.None))
                {
                    manager.RefreshMicrophone();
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
        /// Stops the active Dissonance network session before Netcode releases its messaging infrastructure.
        /// Remembers the disabled component so it can be restored when a new network session starts.
        /// </summary>
        internal static void SuspendNetwork()
        {
            DissonanceComms comms = UnityEngine.Object.FindAnyObjectByType<DissonanceComms>();
            if (comms != null && comms.GetComponent<ICommsNetwork>() is Behaviour network && network.isActiveAndEnabled)
            {
                suspendedNetwork = network;
                network.enabled = false;
            }
        }

        /// <summary>
        /// Re-enables the previously suspended Dissonance network component if it survived shutdown.
        /// Leaves components that were already disabled before shutdown unchanged.
        /// </summary>
        internal static void ResumeNetwork()
        {
            if (suspendedNetwork != null)
            {
                suspendedNetwork.enabled = true;
            }
            suspendedNetwork = null;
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
                    dissonanceComms.MicrophoneName = ResolveMicrophoneDevice(microphone.MicrophoneDevice, UnityEngine.Microphone.devices);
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
