using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SEE.Controls.KeyActions;
using SEE.Net;
using SEE.Net.Actions;
using SEE.UI.Notification;
using SEE.UserSettings;
using Unity.Netcode;
using UnityEngine;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Transcribes what the local player says in the voice chat and shows it
    /// to all players as text.
    ///
    /// The transcription is off at every start and is turned on and off by the
    /// local player with a keyboard shortcut. Only the player's own microphone
    /// is transcribed, and only while the player is not muted. The audio is
    /// processed on this computer and kept in memory only.
    /// </summary>
    /// <remarks>This component is attached to the local desktop player by
    /// <see cref="SEE.Game.Avatars.AvatarAdapter"/>.</remarks>
    public class VoiceChatTranscriber : MonoBehaviour
    {
        /// <summary>
        /// The title of the notifications shown to the user.
        /// </summary>
        private const string notificationTitle = "Transcription";

        /// <summary>
        /// Shown to the user if the transcription cannot be turned on because
        /// the voice chat is not running.
        /// </summary>
        private const string voiceChatNotRunning = "The voice chat is not running. The transcription stays off.";

        /// <summary>
        /// The minimal time (in seconds) between two warnings about lost audio.
        /// </summary>
        private const float warningIntervalSeconds = 10f;

        /// <summary>
        /// The maximal number of samples read from <see cref="audioSource"/> in one go.
        /// The value is not critical: <see cref="ProcessAudio"/> reads repeatedly until
        /// no samples are left, and the <see cref="segmenter"/> keeps incomplete frames
        /// between calls. 16384 = 2^14 is just a common "round" buffer size. At 48 kHz,
        /// it covers about a third of a second, which is more than arrives during one
        /// regular frame.
        /// </summary>
        private const int readBufferSize = 16384;

        /// <summary>
        /// The samples read from <see cref="audioSource"/> in one go.
        /// </summary>
        private readonly float[] readBuffer = new float[readBufferSize];

        /// <summary>
        /// Turns utterances into text.
        /// </summary>
        private readonly SpeechTranscriber transcriber = new();

        /// <summary>
        /// Provides the audio of the local microphone; null while the transcription is off.
        /// </summary>
        private ITranscriptAudioSource audioSource;

        /// <summary>
        /// Cuts the audio into utterances; null while the transcription is off.
        /// </summary>
        private UtteranceSegmenter segmenter;

        /// <summary>
        /// True while the transcription is on.
        /// </summary>
        private bool isOn;

        /// <summary>
        /// True while the transcription is being turned on, which may take a while
        /// if the speech model must be downloaded.
        /// </summary>
        private bool isTurningOn;

        /// <summary>
        /// True if the local player was muted when the audio was processed the last
        /// time. True at the start, so that the first audio is handled like the
        /// audio after an unmuting.
        /// </summary>
        private bool wasMuted = true;

        /// <summary>
        /// The generation returned by the last call of <see cref="ReadSamples"/>.
        /// </summary>
        private int lastGeneration;

        /// <summary>
        /// The value of <see cref="ITranscriptAudioSource.DroppedSamples"/> at the last warning.
        /// </summary>
        private long reportedDroppedSamples;

        /// <summary>
        /// The earliest time (<see cref="Time.unscaledTime"/>) of the next warning about lost audio.
        /// </summary>
        private float nextWarningTime;

        /// <summary>
        /// Registers for the texts recognized by the <see cref="transcriber"/>.
        /// </summary>
        private void Awake()
        {
            transcriber.OnTranscribed += OnTranscribed;
        }

        /// <summary>
        /// Turns the transcription off when the local player leaves.
        /// </summary>
        private void OnDestroy()
        {
            transcriber.OnTranscribed -= OnTranscribed;
            if (isOn)
            {
                TurnOff(leaving: true);
            }
            else
            {
                // The model may still be loading.
                transcriber.Stop();
            }
        }

        /// <summary>
        /// Toggles the transcription if the user requests it and processes the
        /// audio of the microphone while the transcription is on.
        /// </summary>
        private void Update()
        {
            if (SEEInput.ToggleTranscription())
            {
                if (isOn)
                {
                    TurnOff(leaving: false);
                }
                else if (!isTurningOn)
                {
                    TurnOnAsync().Forget();
                }
            }

            if (isOn)
            {
                ProcessAudio();
            }
        }

        /// <summary>
        /// Turns the transcription on: loads the speech model, connects to the voice
        /// chat and tells all players. If anything is missing, the user is notified
        /// and the transcription stays off.
        /// </summary>
        private async UniTaskVoid TurnOnAsync()
        {
            isTurningOn = true;
            // The first audio is handled like the audio after an unmuting.
            wasMuted = true;
            try
            {
                ITranscriptAudioSource source = CreateAudioSource();
                if (source == null)
                {
                    return;
                }
                if (!source.IsAvailable)
                {
                    ShowNotification.Warn(notificationTitle, voiceChatNotRunning);
                    return;
                }

                // If this component is destroyed while the model is downloaded or
                // loaded, nobody waits for the model anymore.
                CancellationToken cancellationToken = this.GetCancellationTokenOnDestroy();
                bool started = await transcriber.StartAsync(UserSetting.Instance.Audio.Transcription, cancellationToken);
                if (this == null || !started)
                {
                    transcriber.Stop();
                    return;
                }

                // The microphone is listened to only now. Thus, if the start fails or
                // is canceled before, there is no audio source that must be stopped.
                if (!source.Start())
                {
                    // The voice chat was turned off while the model was loading.
                    transcriber.Stop();
                    ShowNotification.Warn(notificationTitle, voiceChatNotRunning);
                    return;
                }

                audioSource = source;
                segmenter = new UtteranceSegmenter(source.SampleRate);
                // What was said before the players were told must not be transcribed.
                DiscardSamples();
                reportedDroppedSamples = source.DroppedSamples;
                isOn = true;

                Publish(TranscriptEntryKind.Started, "", DateTime.UtcNow);
                ShowNotification.Info(notificationTitle,
                                      "The transcription is on. What you say in the voice chat is shown to all players as text.");
                if (source.IsMuted)
                {
                    // Otherwise the user would wait for a transcript that never comes.
                    WarnAboutMuting();
                }
            }
            finally
            {
                isTurningOn = false;
            }
        }

        /// <summary>
        /// Turns the transcription off and tells all players.
        /// </summary>
        /// <param name="leaving">True if the local player is leaving the scene. Then nothing
        /// is shown locally anymore, and the other players are told only if the network
        /// is still available.</param>
        private void TurnOff(bool leaving)
        {
            isOn = false;
            audioSource.Stop();
            audioSource = null;
            segmenter = null;
            transcriber.Stop();

            if (leaving)
            {
                try
                {
                    Send(new TranscriptEntry(PlayerName(), "", DateTime.UtcNow, TranscriptEntryKind.Stopped));
                }
                catch (Exception)
                {
                    // The scene, the user settings and the network are being shut down.
                    // If the notice cannot be sent anymore, there is nothing we can do about it.
                }
            }
            else
            {
                Publish(TranscriptEntryKind.Stopped, "", DateTime.UtcNow);
                ShowNotification.Info(notificationTitle, "The transcription is off.");
            }
        }

        /// <summary>
        /// Returns the audio source for the voice chat system selected by the user.
        /// If there is none, the user is notified.
        /// </summary>
        /// <returns>The audio source, or null if the transcription is not possible
        /// with the selected voice chat system.</returns>
        private static ITranscriptAudioSource CreateAudioSource()
        {
            switch (UserSetting.Instance.VoiceChat)
            {
                case VoiceChatSystems.Dissonance:
                    return new DissonanceAudioSource();
                case VoiceChatSystems.LiveKit:
                    ShowNotification.Warn(notificationTitle, "The transcription is not available with LiveKit yet.");
                    return null;
                default:
                    ShowNotification.Warn(notificationTitle,
                                          "The transcription needs a voice chat. Select a voice chat system in the user settings.");
                    return null;
            }
        }

        /// <summary>
        /// Passes the audio received from the microphone since the last frame to the
        /// <see cref="segmenter"/> and queues the finished utterances for transcription.
        /// </summary>
        private void ProcessAudio()
        {
            if (audioSource.IsMuted)
            {
                if (!wasMuted)
                {
                    // The player has just muted. Muting at the start of the transcription
                    // was reported by TurnOnAsync already (wasMuted is true then).
                    WarnAboutMuting();
                }
                // The other players cannot hear the local player, so nothing must be
                // transcribed either, including an utterance that was just begun.
                wasMuted = true;
                DiscardSamples();
                segmenter.Reset();
                return;
            }

            if (wasMuted)
            {
                // The microphone keeps recording while the player is muted. If a frame
                // took long, audio spoken while muted is still waiting to be read. It
                // must be removed before anything spoken after the unmuting is accepted.
                DiscardSamples();
                segmenter.Reset();
                wasMuted = false;
            }

            // The utterances finished while reading, each with the time (in seconds) at
            // which its speech began, counted from the first sample read in this frame.
            List<(Utterance utterance, double start)> finished = null;
            // The duration of all samples read in this frame.
            double secondsRead = 0;
            int count = ReadSamples();
            while (count > 0)
            {
                IReadOnlyList<Utterance> utterances = segmenter.Feed(readBuffer, count);
                secondsRead += count / (double)segmenter.SampleRate;
                for (int i = 0; i < utterances.Count; i++)
                {
                    // The last sample fed is the one at the end of secondsRead.
                    long samplesSinceStart = segmenter.SamplesFed - utterances[i].SpeechStart;
                    finished ??= new List<(Utterance, double)>();
                    finished.Add((utterances[i], secondsRead - samplesSinceStart / (double)segmenter.SampleRate));
                }
                // Note: this may reset or replace the segmenter if the audio was interrupted.
                count = ReadSamples();
            }

            if (finished != null)
            {
                // The audio source has just been read until it was empty. Hence, its last
                // sample was recorded right now (apart from the latency of the voice chat),
                // even if the samples piled up because the application was busy.
                DateTime endOfReading = DateTime.UtcNow;
                foreach ((Utterance utterance, double start) in finished)
                {
                    DateTime spokenAt = endOfReading - TimeSpan.FromSeconds(secondsRead - start);
                    transcriber.Enqueue(utterance.Samples, utterance.SampleRate, spokenAt);
                }
            }

            WarnAboutLostAudio();
        }

        /// <summary>
        /// Tells the user that nothing is transcribed while he or she is muted in the
        /// voice chat, and how to unmute.
        /// </summary>
        private static void WarnAboutMuting()
        {
            string howToUnmute = KeyBindings.TryGetBindingDisplayName(KeyAction.ToggleVoiceChat, out string key)
                ? $"Press {key} to unmute."
                : "Unmute yourself in the voice chat.";
            ShowNotification.Warn(notificationTitle,
                                  $"You are muted in the voice chat. Nothing is transcribed until you unmute. {howToUnmute}");
        }

        /// <summary>
        /// Reads the next samples of the <see cref="audioSource"/> into <see cref="readBuffer"/>.
        /// If the audio was interrupted since the last call (the microphone was changed
        /// or its recording was restarted), the <see cref="segmenter"/> is reset first,
        /// so that the new samples are not appended to an utterance begun before.
        /// </summary>
        /// <returns>The number of samples stored in <see cref="readBuffer"/>.</returns>
        private int ReadSamples()
        {
            int count = audioSource.Read(readBuffer, out int sampleRate, out int generation);
            if (generation != lastGeneration)
            {
                lastGeneration = generation;
                if (sampleRate != segmenter.SampleRate)
                {
                    segmenter = new UtteranceSegmenter(sampleRate);
                }
                else
                {
                    segmenter.Reset();
                }
            }
            return count;
        }

        /// <summary>
        /// Reads and ignores all samples the <see cref="audioSource"/> has received so far.
        /// </summary>
        private void DiscardSamples()
        {
            while (ReadSamples() > 0)
            {
                // Nothing to be done; the samples are just removed.
            }
        }

        /// <summary>
        /// Logs a warning if audio was lost because it was not read in time,
        /// but not more often than every <see cref="warningIntervalSeconds"/>.
        /// </summary>
        private void WarnAboutLostAudio()
        {
            long dropped = audioSource.DroppedSamples;
            if (dropped > reportedDroppedSamples && Time.unscaledTime >= nextWarningTime)
            {
                float seconds = (dropped - reportedDroppedSamples) / (float)audioSource.SampleRate;
                Debug.LogWarning($"The transcription lost {seconds:F1} s of microphone audio because the application was busy.\n");
                reportedDroppedSamples = dropped;
                nextWarningTime = Time.unscaledTime + warningIntervalSeconds;
            }
        }

        /// <summary>
        /// Called by the <see cref="transcriber"/> for each recognized utterance.
        /// </summary>
        /// <param name="text">The recognized text.</param>
        /// <param name="spokenAt">When the speech of the utterance began (UTC).</param>
        private void OnTranscribed(string text, DateTime spokenAt)
        {
            if (isOn)
            {
                Publish(TranscriptEntryKind.Speech, text, spokenAt);
            }
        }

        /// <summary>
        /// Adds a new entry of the local player to the local transcript and
        /// sends it to all other players.
        /// </summary>
        /// <param name="kind">The kind of the entry.</param>
        /// <param name="text">What the local player said; empty for the notices.</param>
        /// <param name="time">When the entry was created (UTC).</param>
        private static void Publish(TranscriptEntryKind kind, string text, DateTime time)
        {
            TranscriptEntry entry = new(PlayerName(), text, time, kind);
            // The sender does not receive its own network action.
            TranscriptLog.Add(entry);
            Send(entry);
        }

        /// <summary>
        /// Sends <paramref name="entry"/> to all other players if the network is running.
        /// Otherwise nothing happens.
        /// </summary>
        /// <param name="entry">The entry to be sent.</param>
        private static void Send(TranscriptEntry entry)
        {
            if (NetworkIsRunning())
            {
                new TranscriptNetAction(entry).Execute();
            }
        }

        /// <summary>
        /// True if a network action can be sent. That is not the case anymore while
        /// the network is shutting down, e.g., when the player leaves; sending then
        /// would raise an exception.
        /// </summary>
        /// <returns>True if the network is running and the component that sends
        /// the network actions is spawned.</returns>
        private static bool NetworkIsRunning()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager == null || !networkManager.IsListening || networkManager.ShutdownInProgress)
            {
                return false;
            }
            ActionNetwork actionNetwork = Net.Network.ActionNetworkInst.Value;
            return actionNetwork != null && actionNetwork.IsSpawned;
        }

        /// <summary>
        /// Returns the name of the local player as set in the user settings.
        /// </summary>
        /// <returns>The name of the local player.</returns>
        private static string PlayerName()
        {
            return UserSetting.Instance.Player.PlayerName;
        }
    }
}
