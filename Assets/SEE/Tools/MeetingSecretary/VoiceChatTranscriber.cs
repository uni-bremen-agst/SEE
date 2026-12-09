using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using SEE.Controls.KeyActions;
using SEE.Net;
using SEE.Net.Actions;
using SEE.UI;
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
    /// local player, e.g., with a keyboard shortcut. Only the player's own microphone
    /// is transcribed, and only while the player is not muted. The audio is
    /// processed on this computer and kept in memory only.
    /// </summary>
    /// <remarks>This component is attached to the local player, whatever the input type,
    /// by <see cref="SEE.Game.Avatars.AvatarAdapter"/>. So far, the transcription can be
    /// turned on and off only with the keyboard, also in VR.</remarks>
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
        /// Determines when the speech of the utterances began.
        /// </summary>
        private readonly SpeechStartClock speechStartClock = new();

        /// <summary>
        /// Provides the audio of the local microphone; null while the transcription is off.
        /// </summary>
        private ITranscriptAudioSource audioSource;

        /// <summary>
        /// Cuts the audio into utterances; null while the transcription is off.
        /// </summary>
        private UtteranceSegmenter segmenter;

        /// <summary>
        /// Whether the transcription is off, starting, stopping, or on. Starting may take
        /// a while if the speech model must be downloaded.
        /// </summary>
        public TranscriptionState State { get; private set; } = TranscriptionState.Off;

        /// <summary>
        /// Called with the new state whenever <see cref="State"/> has changed. Also called
        /// with the unchanged state if a request to turn the transcription on was rejected,
        /// so that a checkbox that made the request shows the actual state again.
        /// </summary>
        public event Action<TranscriptionState> OnStateChanged;

        /// <summary>
        /// Cancels the turning on, either because the user requests it or because
        /// this component is destroyed; null unless <see cref="State"/> is <see cref="TranscriptionState.Starting"/>.
        /// </summary>
        private CancellationTokenSource turnOnCancellation;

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
            if (State == TranscriptionState.On)
            {
                TurnOff(leaving: true);
            }
            else
            {
                // The model may still be loading.
                transcriber.Stop();
                // The start may be in progress. It cannot set the state to Off
                // anymore once this component is destroyed. Without this, the
                // indicator would keep showing a start if it outlives this component.
                ChangeState(TranscriptionState.Off);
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
                SetActive(State == TranscriptionState.Off);
            }

            if (State == TranscriptionState.On)
            {
                ProcessAudio();
            }
        }

        /// <summary>
        /// Turns the transcription on or off. This is the only way to do so,
        /// no matter whether the user uses the keyboard shortcut or the settings.
        /// </summary>
        /// <param name="active">True to turn the transcription on, false to turn it off.</param>
        public void SetActive(bool active)
        {
            switch (State)
            {
                case TranscriptionState.Off:
                    if (active)
                    {
                        TurnOnAsync().Forget();
                    }
                    break;
                case TranscriptionState.Starting:
                    // A download of the speech model is aborted at once; a model that is
                    // already being loaded is discarded when it has been loaded.
                    if (!active)
                    {
                        CancelTurningOn();
                    }
                    break;
                case TranscriptionState.Stopping:
                    // The transcription is already being turned off; it cannot be turned
                    // on again before the loading of the model is over.
                    ShowNotification.Info(notificationTitle,
                                          "The start of the transcription is being canceled. Please wait a moment.");
                    if (active)
                    {
                        // A checkbox that requested this must show the actual state again.
                        OnStateChanged?.Invoke(State);
                    }
                    break;
                case TranscriptionState.On:
                    if (!active)
                    {
                        TurnOff(leaving: false);
                    }
                    break;
            }
        }

        /// <summary>
        /// Sets <see cref="State"/> to <paramref name="newState"/> and tells
        /// the user interface about it.
        /// </summary>
        /// <param name="newState">The new state.</param>
        private void ChangeState(TranscriptionState newState)
        {
            if (State == newState)
            {
                return;
            }
            State = newState;
            UIOverlay.SetTranscriptionState(newState);
            OnStateChanged?.Invoke(newState);
        }

        /// <summary>
        /// Turns the transcription on: loads the speech model, connects to the voice
        /// chat and tells all players. If anything is missing, the user is notified
        /// and the transcription stays off.
        /// </summary>
        private async UniTaskVoid TurnOnAsync()
        {
            // The first audio is handled like the audio after an unmuting.
            wasMuted = true;
            ChangeState(TranscriptionState.Starting);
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

                Transcription settings = UserSetting.Instance.Audio.Transcription;
                if (WhisperModelStore.NeedsDownload(settings.ModelFileName))
                {
                    // Downloading may take minutes; the user should know why and how to stop it.
                    ShowNotification.Info(notificationTitle,
                                          $"The speech model {settings.ModelFileName} is downloaded first. "
                                          + $"This is needed only once. {HowToToggle()} again to cancel.");
                }

                // The start is canceled if the user requests it (see CancelTurningOn) or if
                // this component is destroyed, because nobody waits for the model anymore then.
                turnOnCancellation = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
                bool started = await transcriber.StartAsync(settings, turnOnCancellation.Token);
                if (this == null || !started || turnOnCancellation.IsCancellationRequested)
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
                ChangeState(TranscriptionState.On);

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
                turnOnCancellation?.Dispose();
                turnOnCancellation = null;
                if (this != null && State != TranscriptionState.On)
                {
                    ChangeState(TranscriptionState.Off);
                }
            }
        }

        /// <summary>
        /// Cancels the turning on of the transcription, which is in progress. A download
        /// of the speech model is aborted at once. A model that is already being loaded
        /// cannot be interrupted; it is discarded when it has been loaded. Until then,
        /// the state is <see cref="TranscriptionState.Stopping"/>.
        /// </summary>
        private void CancelTurningOn()
        {
            if (turnOnCancellation == null)
            {
                // The start has not yet reached the point where it can be canceled;
                // it happens within the same frame, so this is merely defensive.
                return;
            }
            turnOnCancellation.Cancel();
            ShowNotification.Info(notificationTitle, "Canceled. The transcription stays off.");
            // If the cancellation has already ended the start, the state is Off. Otherwise,
            // the start goes on until it notices the cancellation, which takes until the
            // end of the loading if a model is being loaded.
            if (State == TranscriptionState.Starting)
            {
                ChangeState(TranscriptionState.Stopping);
            }
        }

        /// <summary>
        /// Tells the user how to turn the transcription on or off, e.g., "Press End".
        /// </summary>
        /// <returns>The instruction, starting with a capital letter.</returns>
        private static string HowToToggle()
        {
            return KeyBindings.TryGetBindingDisplayName(KeyAction.ToggleTranscription, out string key)
                ? $"Press {key}"
                : "Toggle the transcription";
        }

        /// <summary>
        /// Turns the transcription off and tells all players.
        /// </summary>
        /// <param name="leaving">True if the local player is leaving the scene. Then nothing
        /// is shown locally anymore, and the other players are told only if the network
        /// is still available.</param>
        private void TurnOff(bool leaving)
        {
            ChangeState(TranscriptionState.Off);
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
                    // TODO(#1093): Provide an ITranscriptAudioSource for LiveKit.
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

            int count = ReadSamples();
            while (count > 0)
            {
                IReadOnlyList<Utterance> utterances = segmenter.Feed(readBuffer, count);
                speechStartClock.Fed(segmenter, count, utterances);
                // Note: this may reset or replace the segmenter if the audio was interrupted.
                count = ReadSamples();
            }

            // The audio source has just been read until it was empty, so its last
            // sample was recorded right now.
            foreach ((Utterance utterance, DateTime spokenAt) in speechStartClock.EndReading(DateTime.UtcNow))
            {
                transcriber.Enqueue(utterance.Samples, utterance.SampleRate, spokenAt);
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
            if (State == TranscriptionState.On)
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
