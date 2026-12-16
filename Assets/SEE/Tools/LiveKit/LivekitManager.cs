// Code inspired by https://github.com/livekit-examples/unity-example/blob/main/LivekitUnitySampleApp/Assets/LivekitSamples.cs
using Cysharp.Threading.Tasks;
using LiveKit;
using LiveKit.Proto;
using RoomOptions = LiveKit.RoomOptions;
using Newtonsoft.Json;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Unity.Netcode;
using UnityEngine;
using SEE.Controls.KeyActions;
using SEE.Game.Avatars;
using SEE.Net;
using SEE.Net.Util;
using SEE.Net.Util.FileSync;
using SEE.UI;
using SEE.UI.Notification;
using SEE.UserSettings;
using SEE.Utils;

/// <summary>
/// LiveKit media integration for SEE.
/// </summary>
namespace SEE.Tools.LiveKit
{
    /// <summary>
    /// Manages LiveKit video and audio streams and plays them via the LivekitVideo object in the player objects.
    /// Handles publishing/unpublishing local video/audio, subscribing/unsubscribing to remote video/audio,
    /// and switching between available camera devices.
    /// </summary>
    /// <remarks>
    /// This component is attached to the DesktopPlayer.
    ///
    /// The initial LiveKit settings (LiveKit URL, Token URL, Room Name)
    /// can be edited in the <see cref="UserSetting"/> component in the SEEStart scene,
    /// where the UserSettings component is attached to the NetworkManager.
    /// </remarks>
    public class LiveKitManager : MonoBehaviour
    {
        /// <summary>
        /// The LiveKit room object that manages connection and tracks.
        /// </summary>
        private Room room = null;

        /// <summary>
        /// The local video track being published to the LiveKit server.
        /// </summary>
        private LocalVideoTrack publishedVideoTrack = null;

        /// <summary>
        /// The local audio track being published to the LiveKit server.
        /// </summary>
        private LocalAudioTrack publishedAudioTrack = null;

        /// <summary>
        /// The WebCamTexture used to capture the video stream from the selected camera.
        /// </summary>
        private WebCamTexture webCamTexture = null;

        /// <summary>
        /// A list of video sources created from the local webcam that are currently being published to the room.
        /// </summary>
        private readonly List<RtcVideoSource> rtcVideoSources = new();

        /// <summary>
        /// Audio source from the local microphone.
        /// </summary>
        private RtcAudioSource rtcAudioSource;

        /// <summary>
        /// Whether an audio toggle is connecting, publishing, or unpublishing.
        /// </summary>
        private bool audioOperationInProgress;

        /// <summary>
        /// Whether an active microphone publication must adopt the latest device preference.
        /// </summary>
        private bool microphoneRefreshRequested;

        /// <summary>
        /// Identifies the audio session so disconnected operations cannot affect a later session.
        /// </summary>
        private int audioSessionVersion;

        /// <summary>
        /// A list of video streams from remote participants in the LiveKit room.
        /// </summary>
        private readonly List<VideoStream> videoStreams = new();

        /// <summary>
        /// Unity playback streams used only when PlatformAudio is unavailable.
        /// PlatformAudio plays remote tracks automatically.
        /// </summary>
        private readonly Dictionary<string, AudioStream> audioStreams = new();

        /// <summary>
        /// Maps remote audio tracks to their playback sources. Each source is attached directly
        /// to the corresponding player's game object.
        /// </summary>
        private readonly Dictionary<string, AudioSource> audioOutputSources = new();

        /// <summary>
        /// Gets the current connection status to the LiveKit room.
        /// </summary>
        public ConnectionStatus ConnectionState { get; private set; }

        /// <summary>
        /// Game object that records the local microphone.
        /// </summary>
        private GameObject livekitMicrophone;

        /// <summary>
        /// Livekit Topic name on which file sync messages will be sent.
        /// </summary>
        private const string fileUpdateTopicName = "file-update";

        /// <summary>
        /// Livekit Topic name on which file rename messages will be sent.
        /// </summary>
        private const string fileRenameTopicName = "file-rename";

        /// <summary>
        /// Livekit Topic name on which file delete messages will be sent.
        /// </summary>
        private const string fileDeleteTopicName = "file-delete";

        /// <summary>
        /// Lock to ensure only one connection attempt can be made at the same time.
        /// </summary>
        private readonly SemaphoreSlim connectionLock = new(1, 1);

        /// <summary>
        /// Represents the connection status to the LiveKit room.
        /// </summary>
        public enum ConnectionStatus
        {
            Disconnected,
            TokenFailed,
            RoomConnectionFailed,
            Connected
        }

        /// <summary>
        /// If this code is executed in an environment different from <see cref="PlayerInputType.DesktopPlayer"/>,
        /// the object will be disabled.
        /// </summary>
        private void Start()
        {
            if (!UserSetting.IsDesktop)
            {
                gameObject.SetActive(false);
            }

            if (UserSetting.Instance.VoiceChat == VoiceChatSystems.LiveKit)
            {
                StartCoroutine(FetchTokenAndJoinRoomAsync().ToCoroutine());
            }
        }

        /// <summary>
        /// Cleans up resources when the object is destroyed, including stopping the webcam
        /// and disconnecting from the LiveKit room.
        /// </summary>
        private void OnDestroy()
        {
            Disconnect();
        }

        /// <summary>
        /// Toggles video publishing on and off.
        /// It can be toggled with <see cref="SEEInput.ToggleFaceCam"/>.
        /// </summary>
        private void Update()
        {
            if (SEEInput.ToggleFaceCam())
            {
                if (publishedVideoTrack == null)
                {
                    if (room == null || !room.IsConnected)
                    {
                        StartCoroutine(ConnectAndPublish(publishVideo: true, publishAudio: false));
                    }
                    else
                    {
                        StartCoroutine(PublishVideo());
                    }
                }
                else
                {
                    StartCoroutine(UnpublishVideo());
                }
            }

            if (UserSetting.Instance.VoiceChat == VoiceChatSystems.LiveKit && SEEInput.ToggleVoiceChat())
            {
                StartCoroutine(ToggleAudio());
            }
            if (microphoneRefreshRequested && !audioOperationInProgress)
            {
                StartCoroutine(RefreshMicrophoneCapture());
            }
        }

        /// <summary>
        /// Queues a device change without enabling a microphone that is currently off.
        /// </summary>
        internal void RefreshMicrophone()
        {
            microphoneRefreshRequested = publishedAudioTrack != null || audioOperationInProgress;
        }

        /// <summary>
        /// Republishes active audio with the latest device after any preceding audio operation finishes.
        /// </summary>
        /// <returns>A coroutine waiting for unpublishing and republishing.</returns>
        private IEnumerator RefreshMicrophoneCapture()
        {
            microphoneRefreshRequested = false;
            if (publishedAudioTrack == null)
            {
                yield break;
            }

            int session = audioSessionVersion;
            Room originalRoom = room;
            audioOperationInProgress = true;
            try
            {
                yield return UnpublishAudio();
                if (session == audioSessionVersion && room == originalRoom && IsConnected()
                    && publishedAudioTrack == null)
                {
                    yield return PublishAudio();
                }
            }
            finally
            {
                if (session == audioSessionVersion)
                {
                    audioOperationInProgress = false;
                }
            }
        }

        /// <summary>
        /// Toggles microphone publishing while preventing overlapping audio operations.
        /// </summary>
        /// <returns>Coroutine to handle the async publishing or unpublishing process.</returns>
        private IEnumerator ToggleAudio()
        {
            if (audioOperationInProgress)
            {
                yield break;
            }

            int session = audioSessionVersion;
            audioOperationInProgress = true;
            try
            {
                if (publishedAudioTrack != null)
                {
                    yield return UnpublishAudio();
                }
                else if (room == null || !room.IsConnected)
                {
                    yield return ConnectAndPublish(publishVideo: false, publishAudio: true);
                }
                else
                {
                    yield return PublishAudio();
                }
            }
            finally
            {
                if (session == audioSessionVersion)
                {
                    audioOperationInProgress = false;
                }
            }
        }

        /// <summary>
        /// Unpublishes the audio and removes all audio sources.
        /// </summary>
        /// <returns>A coroutine to manage the operation</returns>
        private IEnumerator UnpublishAudio()
        {
            if (publishedAudioTrack == null)
            {
                yield break;
            }

            LocalAudioTrack track = publishedAudioTrack;
            RtcAudioSource source = rtcAudioSource;
            UnpublishTrackInstruction unpublish = room.LocalParticipant.UnpublishTrack(track, true);
            yield return unpublish;

            if (publishedAudioTrack != track || rtcAudioSource != source)
            {
                // Disconnect may already have released this publication while unpublishing was pending.
                yield break;
            }

            if (unpublish.IsError)
            {
                Debug.LogError($"Failed to unpublish microphone track: {unpublish}\n");
                yield break;
            }
            rtcAudioSource.Stop();
            rtcAudioSource.Dispose();
            rtcAudioSource = null;

            publishedAudioTrack = null;
            Destroyer.Destroy(livekitMicrophone);
            livekitMicrophone = null;
            UIOverlay.SetLiveKitAudioActive(false);
        }

        /// <summary>
        /// Pauses or resumes the webcam video when the application is paused or resumed.
        /// </summary>
        /// <param name="pause">Whether the application is paused.</param>
        private void OnApplicationPause(bool pause)
        {
            if (webCamTexture != null)
            {
                if (pause)
                {
                    webCamTexture.Pause();
                }
                else
                {
                    webCamTexture.Play();
                }
            }
        }

        /// <summary>
        /// Gets the current local participant of the connected livekit room.
        /// Will return null if SEE is not connected to livekit yet.
        /// </summary>
        /// <returns>The livekit LocalParticipant. May be null.</returns>
        public LocalParticipant GetLocalParticipant()
        {
            return room?.LocalParticipant;
        }

        #region Camera Methods
        /// <summary>
        /// Subscribes to the <see cref="WebcamManager.OnActiveWebcamChanged"/> event.
        /// This ensures that the component reacts whenever the active webcam changes.
        /// Additionally, if a webcam is already active when this component is enabled,
        /// <see cref="HandleWebcamChanged"/> is called immediately to synchronize state.
        /// </summary>
        private void OnEnable()
        {
            WebcamManager.OnActiveWebcamChanged += HandleWebcamChanged;
            // Request current state once when enabling
            if (WebcamManager.ActiveWebcam != null)
            {
                HandleWebcamChanged(WebcamManager.ActiveWebcam);
            }
        }

        /// <summary>
        /// Unsubscribes from the <see cref="WebcamManager.OnActiveWebcamChanged"/> event
        /// to prevent memory leaks or invalid callbacks when the component is disabled.
        /// </summary>
        private void OnDisable()
        {
            WebcamManager.OnActiveWebcamChanged -= HandleWebcamChanged;
        }

        /// <summary>
        /// Handles updates when the active webcam changes.
        /// Updates the currently published video stream, saves the selected camera,
        /// and switches the <see cref="WebCamTexture"/> used by this component.
        /// </summary>
        /// <param name="newWebcam">
        /// The newly active <see cref="WebCamTexture"/> provided by the <see cref="WebcamManager"/>.
        /// Can be null if no webcam is available.
        /// </param>
        private void HandleWebcamChanged(WebCamTexture newWebcam)
        {
            if (newWebcam == null || webCamTexture == newWebcam)
            {
                return;
            }

            if (publishedVideoTrack != null)
            {
                StartCoroutine(UnpublishVideo());
            }

            // Initialize a new WebCamTexture with the selected camera device.
            webCamTexture = newWebcam;
        }
        #endregion

        #region Connection Methods
        /// <summary>
        /// Fetches an authentication token from the token server and connects to the LiveKit room.
        /// Makes a GET request to the token server with the room name and participant name.
        /// The name of the participant is the local client ID.
        /// </summary>
        /// <returns>Coroutine to handle the asynchronous token request process.</returns>
        public async UniTask FetchTokenAndJoinRoomAsync()
        {
            using (LoadingSpinner.ShowIndeterminate("Establishing LiveKit connection..."))
            {
                await connectionLock.WaitAsync();
                try
                {
                    if (IsConnected())
                    {
                        return;
                    }

                    if (!await BackendSyncUtil.LogInAsync())
                    {
                        return;
                    }
                    ConnectionState = ConnectionStatus.Disconnected;
                    // Send a GET request to the token server to retrieve the token for this client.
                    string uri = $"{UserSetting.BackendServerAPI}" +
                        $"server/livekitToken?id={Network.ServerId}" +
                        $"&participantId={NetworkManager.Singleton.LocalClientId}";
                    Net.Util.Logger.Log($"Try Connecting to Livekit server at: {uri}");
                    using UnityEngine.Networking.UnityWebRequest www = UnityEngine.Networking.UnityWebRequest.Get(uri);
                    // Wait for the request to complete.
                    await www.SendWebRequest();

                    // Check if the request was successful.
                    if (www.result == UnityEngine.Networking.UnityWebRequest.Result.Success)
                    {
                        // Token received, proceed to join the room using the received token.
                        await JoinRoomAsync(www.downloadHandler.text);
                    }
                    else
                    {
                        ShowNotification.Error("LiveKit", $"Failed to get token from {uri}: {www.error}.");
                        ConnectionState = ConnectionStatus.TokenFailed;
                    }
                }
                finally
                {
                    connectionLock.Release();
                }
            }
        }

        /// <summary>
        /// Connects to the LiveKit room using the previously fetched token.
        /// Initializes the room, subscribes to events, and connects with provided room options.
        /// </summary>
        /// <param name="token">The authentication token received from the token server.</param>
        /// <returns>Coroutine that handles the connection to the room.</returns>
        private async UniTask JoinRoomAsync(string token)
        {
            if (IsConnected())
            {
                Disconnect();
            }
            // Initialize a new room instance.
            Room connectingRoom = new();
            room = connectingRoom;

            // Subscribe to events related to track management.
            connectingRoom.TrackSubscribed += TrackSubscribed;
            connectingRoom.TrackUnsubscribed += UnTrackSubscribed;
            connectingRoom.Disconnected += HandleRoomDisconnected;

            Room.DataDelegate dataReceived = (data, participant, kind, topic) =>
            {
                switch (topic)
                {
                    case fileUpdateTopicName:
                        BackendSyncUtil.UpdateFileInProject(JsonConvert.DeserializeObject<FileUpdateEvent>(Encoding.UTF8.GetString(data)));
                        break;
                    case fileRenameTopicName:
                        BackendSyncUtil.RenameFileInProject(JsonConvert.DeserializeObject<FileRenameEvent>(Encoding.UTF8.GetString(data)));
                        break;
                    case fileDeleteTopicName:
                        BackendSyncUtil.DeleteFileInProject(JsonConvert.DeserializeObject<FileEvent>(Encoding.UTF8.GetString(data)));
                        break;
                    default:
                        Debug.Log($"Received message on unknown topic {topic} from {participant.Identity}\n");
                        break;
                }
            };
            connectingRoom.DataReceived += dataReceived;

            RoomOptions options = new();
            Net.Util.Logger.Log($"Try connect to livekit server at: {UserSetting.Instance.Video.LiveKitUrl}\n");
            // Attempt to connect to the room using the LiveKit server URL and the provided token.;
            ConnectInstruction connect = connectingRoom.Connect(UserSetting.Instance.Video.LiveKitUrl, token, options);
            float elapsed = 0f;
            float timeoutSeconds = 10f;
            while (!connect.IsDone)
            {
                if (elapsed >= timeoutSeconds)
                {
                    ShowNotification.Error("LiveKit",
                        $"Connection to room \"{UserSetting.Instance.Video.RoomName}\" timed out after {timeoutSeconds} seconds.");
                    ConnectionState = ConnectionStatus.RoomConnectionFailed;
                    connectingRoom.TrackSubscribed -= TrackSubscribed;
                    connectingRoom.TrackUnsubscribed -= UnTrackSubscribed;
                    connectingRoom.Disconnected -= HandleRoomDisconnected;
                    connectingRoom.DataReceived -= dataReceived;
                    if (room == connectingRoom)
                    {
                        room = null;
                    }
                    DisconnectAfterConnectAsync(connectingRoom, connect).Forget();
                    return;
                }
                elapsed += Time.deltaTime;
                await UniTask.Yield();
            }

            // Check if the connection was successful.
            if (connect.IsError)
            {
                ShowNotification.Error("LiveKit", $"Failed to connect to room: \"{UserSetting.Instance.Video.RoomName}\" {connect}.");
                ConnectionState = ConnectionStatus.RoomConnectionFailed;
                room.Disconnect();
                room = null;
            }
            else
            {
                Debug.Log($"[LiveKit] Connected to \"{room.Name}\" \n");
                ConnectionState = ConnectionStatus.Connected;
            }
        }

        /// <summary>
        /// Closes an abandoned connection attempt once the SDK can disconnect it.
        /// Calling Room.Disconnect while Connect is pending has no effect.
        /// </summary>
        /// <param name="connectingRoom">The abandoned room, not a subsequent connection.</param>
        /// <param name="connect">The pending connection instruction.</param>
        private static async UniTask DisconnectAfterConnectAsync(Room connectingRoom, ConnectInstruction connect)
        {
            await UniTask.WaitUntil(() => connect.IsDone);
            connectingRoom.Disconnect();
        }

        /// <summary>
        /// Indicates whether the current LiveKit room is connected.
        /// </summary>
        /// <returns>
        /// True if the <see cref="room"/> is not null and
        /// <see cref="room.IsConnected"/> evaluates to true;
        /// otherwise false.
        /// </returns>
        private bool IsConnected() => room != null && room.IsConnected;

        /// <summary>
        /// Releases local media when the server disconnects the current room, allowing the
        /// next microphone toggle to establish a new connection.
        /// </summary>
        /// <param name="disconnectedRoom">The room whose connection ended.</param>
        private void HandleRoomDisconnected(Room disconnectedRoom)
        {
            if (room != disconnectedRoom)
            {
                return;
            }

            disconnectedRoom.TrackSubscribed -= TrackSubscribed;
            disconnectedRoom.TrackUnsubscribed -= UnTrackSubscribed;
            disconnectedRoom.Disconnected -= HandleRoomDisconnected;
            room = null;
            ConnectionState = ConnectionStatus.Disconnected;

            if (publishedVideoTrack != null)
            {
                WebcamManager.Release();
                publishedVideoTrack = null;
            }
            CleanUp();
        }

        /// <summary>
        /// Disconnects from the LiveKit room, stops publishing, cleans up resources,
        /// and updates the connection state.
        /// </summary>
        public void Disconnect()
        {
            ConnectionState = ConnectionStatus.Disconnected;

            if (publishedVideoTrack != null)
            {
                StartCoroutine(UnpublishVideo());
            }

            CleanUp();

            if (room != null)
            {
                room.TrackSubscribed -= TrackSubscribed;
                room.TrackUnsubscribed -= UnTrackSubscribed;
                room.Disconnected -= HandleRoomDisconnected;
                room.Disconnect();
                room = null;
            }
        }
        #endregion

        #region Publish Methods
        /// <summary>
        /// Publishes the local video track to the LiveKit room.
        /// Creates a video track from the webcamtexture and publishes it to the room.
        /// Updates the mesh object for the local client with the video.
        /// The Mesh object is provided by LivekitVideo.prefab,
        /// which is instantiated as an immediate child of the Player object.
        /// </summary>
        /// <returns>Coroutine to handle the asynchronous publishing process.</returns>
        private IEnumerator PublishVideo()
        {
            if (room == null || !room.IsConnected)
            {
                ShowNotification.Error("LiveKit", "Not connected.");
                yield break;
            }
            // Acquire camera device.
            WebcamManager.Acquire();

            // Create a video source from the current webcam texture.
            WebCameraSource source = new(webCamTexture);

            // Create a local video track with the video source.
            LocalVideoTrack track = LocalVideoTrack.CreateVideoTrack("my-video-track", source, room);

            // Define options for publishing the video track.
            TrackPublishOptions options = new()
            {
                VideoCodec = VideoCodec.H264, // Codec to be used for video.
                VideoEncoding = new VideoEncoding
                {
                    MaxBitrate = 512000, // Maximum bitrate in bits per second.
                                         // Higher values improve the quality, but require more bandwidth.
                    MaxFramerate = 30 // Maximum frames per second.
                },
                Simulcast = true, // Enable simulcast for better scalability.
                                  // Allows participants different quality levels, but increases the server load.
                Source = TrackSource.SourceCamera // Specify the source as the camera.
            };

            // Publish the video track to the room.
            UnityEngine.Assertions.Assert.IsNotNull(room.LocalParticipant, "Local participant is null");
            PublishTrackInstruction publish = room.LocalParticipant.PublishTrack(track, options);
            yield return publish;

            // Check if the publishing was successful.
            if (!publish.IsError)
            {
                publishedVideoTrack = track;

                // Get the LiveKitVideo instance from the registry.
                if (!LiveKitVideoRegistry.TryGet(NetworkManager.Singleton.LocalClientId, out LiveKitVideo liveKitVideo))
                {
                    Debug.LogError("LiveKitVideo object not found for local client!");
                    yield break;
                }

                if (liveKitVideo.TryGetComponent(out MeshRenderer renderer))
                {
                    // Enable the renderer and set the texture.
                    renderer.material.mainTexture = webCamTexture;
                    renderer.enabled = true;
                }

                // Start capturing and updating the video source.
                source.Start();
                StartCoroutine(source.Update());
                rtcVideoSources.Add(source);

                UIOverlay.ToggleLiveKit();
            }
        }

        /// <summary>
        /// Publishes the local audio.
        /// </summary>
        /// <returns>A coroutines to manage the operation.</returns>
        private IEnumerator PublishAudio()
        {
            if (room == null || !room.IsConnected || publishedAudioTrack != null)
            {
                yield break;
            }

            if (!UnityEngine.Microphone.devices.Any())
            {
                ShowNotification.Error("Livekit error", "No microphones are available");
                yield break;
            }

            Debug.Log("Publishing microphone using Unity Audio\n");
            livekitMicrophone = new GameObject("my-audio-source");
            string microphone = VoiceChat.ResolveMicrophoneDevice(UserSetting.Instance.Audio.Microphone.MicrophoneDevice,
                UnityEngine.Microphone.devices);

            AudioProcessingOptions processing = new AudioProcessingOptions
            {
                EchoCancellation = UserSetting.Instance.Audio.Microphone.EchoCancellation,
                NoiseSuppression = UserSetting.Instance.Audio.Microphone.NoiseSuppression,
                AutoGainControl = UserSetting.Instance.Audio.Microphone.AutoGainControl
            };

            MicrophoneSource rtcSource = new MicrophoneSource(microphone, livekitMicrophone, processing);
            // Own the source before yielding so a disconnect can dispose pending capture too.
            rtcAudioSource = rtcSource;
            publishedAudioTrack = LocalAudioTrack.CreateAudioTrack($"{UserSetting.Instance.Player.PlayerName}-audio-track", rtcSource, room);

            TrackPublishOptions options = new TrackPublishOptions
            {
                AudioEncoding = new AudioEncoding
                {
                    MaxBitrate = (ulong)UserSetting.Instance.Audio.Microphone.MaxBitrate
                },
                Source = TrackSource.SourceMicrophone
            };

            PublishTrackInstruction publish = room.LocalParticipant.PublishTrack(publishedAudioTrack, options);
            yield return publish;
            if (rtcAudioSource != rtcSource)
            {
                // The room disconnected while publication was pending.
                yield break;
            }
            if (publish.IsError)
            {
                ShowNotification.Error("Livekit error", "Publishing audio failed");
                Destroyer.Destroy(livekitMicrophone);
                livekitMicrophone = null;
                publishedAudioTrack = null;
                rtcSource.Dispose();
                rtcAudioSource = null;
                yield break;
            }
            if (!publish.IsError)
            {
                Debug.Log("Track published!");
            }
            rtcSource.Start();
            UIOverlay.SetLiveKitAudioActive(true);
        }

        /// <summary>
        /// Establishes a connection to the LiveKit room if not already connected
        /// and publishes the local video or audio track when specified.
        /// </summary>
        /// <param name="publishAudio">Whenever the audio track should be published.</param>
        /// <param name="publishVideo">Whenever the video track should be published.</param>
        /// <returns>
        /// A coroutine that yields while the connection and publishing process is ongoing.
        /// </returns>
        private IEnumerator ConnectAndPublish(bool publishVideo, bool publishAudio)
        {
            int session = audioSessionVersion;
            if (room == null || !room.IsConnected)
            {
                yield return StartCoroutine(FetchTokenAndJoinRoomAsync().ToCoroutine());
                // wait one frame to allow room state update.
                yield return null;
            }

            if (session == audioSessionVersion && IsConnected())
            {
                if (publishVideo)
                {
                    yield return StartCoroutine(PublishVideo());
                }
                if (publishAudio)
                {
                    yield return StartCoroutine(PublishAudio());
                }
            }
        }

        /// <summary>
        /// Unpublishes the local video track from the LiveKit room.
        /// Stops the video, disables the mesh renderer, and removes the video track.
        /// </summary>
        /// <returns>Coroutine to handle the asynchronous unpublishing process.</returns>
        private IEnumerator UnpublishVideo()
        {
            foreach (RtcVideoSource source in rtcVideoSources)
            {
                source.Stop();
            }
            rtcVideoSources.Clear();
            yield return null;

            // Release camera device.
            if (webCamTexture.isPlaying)
            {
                WebcamManager.Release();
            }

            // Unpublish the video track from the room.
            UnpublishTrackInstruction unpublish = room.LocalParticipant.UnpublishTrack(publishedVideoTrack, true);
            yield return unpublish;

            // Check if the unpublishing was successful.
            if (!unpublish.IsError)
            {
                publishedVideoTrack = null;

                // Get the LiveKitVideo instance from the registry.
                if (LiveKitVideoRegistry.TryGet(NetworkManager.Singleton.LocalClientId, out LiveKitVideo liveKitVideo)
                    && liveKitVideo.TryGetComponent(out MeshRenderer renderer))
                {
                    renderer.enabled = false;
                    renderer.material.mainTexture = null;
                }

                UIOverlay.ToggleLiveKit();
            }
        }
        #endregion

        #region Track Methods
        /// <summary>
        /// Callback method that is invoked when a remote track is subscribed.
        /// Handles the display of the remote video stream on a mesh object.
        /// The Mesh object is provided by <see cref="LiveKitVideo"/>,
        /// which is instantiated as an immediate child of the Player object.
        /// </summary>
        /// <param name="track">The remote track being subscribed to.</param>
        /// <param name="publication">The publication details of the track.</param>
        /// <param name="participant">The remote participant owning the track.</param>
        private void TrackSubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            if (track is RemoteVideoTrack videoTrack)
            {
                Debug.Log("[LiveKit] Video TrackSubscribed for " + participant.Identity);

                // Retrieve the LiveKitVideo instance from the registry
                ulong clientId = ParseIdentity(participant);
                if (!LiveKitVideoRegistry.TryGet(clientId, out LiveKitVideo liveKitVideo))
                {
                    Debug.LogError($"No LiveKitVideo registered for participant {participant.Identity}.\n");
                    return;
                }

                // Create a new VideoStream instance for the subscribed track.
                VideoStream stream = new(videoTrack);

                // Assign texture to the LiveKitVideo's renderer when received.
                stream.TextureReceived += texture =>
                {
                    if (liveKitVideo.TryGetComponent(out MeshRenderer renderer))
                    {
                        // Enable the renderer and set the texture.
                        renderer.material.mainTexture = texture;
                        renderer.enabled = true;
                    }
                };

                stream.Start(); // Start the video stream.
                StartCoroutine(stream.Update()); // Continuously update the video stream.
                videoStreams.Add(stream); // Add the stream to the list of active video streams.
            }
            else if (track is RemoteAudioTrack audioTrack && UserSetting.Instance.VoiceChat == VoiceChatSystems.LiveKit)
            {
                Debug.Log("[LiveKit] Audio TrackSubscribed for " + participant.Identity);

                ulong clientId = ParseIdentity(participant);
                if (LiveKitVideoRegistry.TryGet(clientId, out LiveKitVideo liveKitVideo)
                    && liveKitVideo.GetComponentInParent<AvatarAdapter>() is AvatarAdapter avatar)
                {
                    AudioSource source = avatar.gameObject.AddComponent<AudioSource>();
                    AudioStream stream = new AudioStream(audioTrack, source);
                    audioOutputSources[audioTrack.Sid] = source;
                    audioStreams[audioTrack.Sid] = stream;
                    avatar.SetLiveKitAudioSource(source);
                }
                else
                {
                    Debug.LogWarning($"No avatar registered for LiveKit participant {participant.Identity}; "
                                     + "audio playback and SALSA lip sync cannot be connected.\n");
                }
            }
        }

        /// <summary>
        /// Callback method that is invoked when a remote track is unsubscribed.
        /// Cleans up the mesh object associated with the remote video stream.
        /// </summary>
        /// <param name="track">The remote track being unsubscribed.</param>
        /// <param name="publication">The publication details of the track.</param>
        /// <param name="participant">The remote participant owning the track.</param>
        private void UnTrackSubscribed(IRemoteTrack track, RemoteTrackPublication publication, RemoteParticipant participant)
        {
            if (track is RemoteVideoTrack
                && LiveKitVideoRegistry.TryGet(ParseIdentity(participant), out LiveKitVideo liveKitVideo)
                && liveKitVideo.TryGetComponent(out MeshRenderer renderer))
            {
                renderer.enabled = false;
                renderer.material.mainTexture = null;
            }
            else if (track is RemoteAudioTrack audioTrack)
            {
                if (audioOutputSources.TryGetValue(audioTrack.Sid, out AudioSource source)
                    && source != null
                    && source.TryGetComponent(out AvatarAdapter avatar))
                {
                    avatar.ClearLiveKitAudioSource(source);
                }
                if (audioStreams.Remove(audioTrack.Sid, out AudioStream stream))
                {
                    stream.Dispose();
                }
                if (audioOutputSources.Remove(audioTrack.Sid, out source))
                {
                    Destroyer.Destroy(source);
                }
            }
        }

        /// <summary>
        /// Converts a <see cref="RemoteParticipant"/>.Identity string to a ulong client ID.
        /// Throws an exception if the identity is not a valid ulong.
        /// </summary>
        /// <param name="participant">The LiveKit remote participant.</param>
        /// <returns>The client ID as ulong.</returns>
        /// <exception cref="System.FormatException">
        /// Thrown if the Identity cannot be parsed to ulong.
        /// </exception>
        private ulong ParseIdentity(RemoteParticipant participant)
        {
            if (ulong.TryParse(participant.Identity, out ulong clientId))
            {
                return clientId;
            }
            else
            {
                throw new System.FormatException(
                    $"Invalid RemoteParticipant.Identity: '{participant.Identity}' cannot be converted to ulong.");
            }
        }
        #endregion

        #region Cleanup Methods
        /// <summary>
        /// Cleans up local capture objects and stops all audio/video streams and RTC sources.
        /// </summary>
        private void CleanUp()
        {
            audioSessionVersion++;
            microphoneRefreshRequested = false;
            audioOperationInProgress = false;

            // Stop all local RTC video sources
            foreach (RtcVideoSource rtcVideoSource in rtcVideoSources)
            {
                rtcVideoSource.Stop();
            }
            rtcVideoSources.Clear();

            // Stop all remote video streams
            foreach (VideoStream videoStream in videoStreams)
            {
                videoStream.Stop();
            }
            videoStreams.Clear();
            rtcAudioSource?.Stop();
            rtcAudioSource?.Dispose();
            rtcAudioSource = null;

            publishedAudioTrack = null;
            UIOverlay.SetLiveKitAudioActive(false);

            if (livekitMicrophone != null)
            {
                Destroyer.Destroy(livekitMicrophone);
                livekitMicrophone = null;
            }

            foreach (AudioStream audioStream in audioStreams.Values)
            {
                audioStream.Dispose();
            }
            audioStreams.Clear();

            foreach (AudioSource source in audioOutputSources.Values)
            {
                if (source != null && source.TryGetComponent(out AvatarAdapter avatar))
                {
                    avatar.ClearLiveKitAudioSource(source);
                }
                Destroyer.Destroy(source);
            }
            audioOutputSources.Clear();

            // Disable all LiveKitVideo renderers (local + remote) from the registry
            foreach (LiveKitVideo liveKitVideo in LiveKitVideoRegistry.GetAll())
            {
                if (liveKitVideo != null && liveKitVideo.TryGetComponent(out MeshRenderer renderer))
                {
                    renderer.enabled = false;
                    renderer.material.mainTexture = null;
                }
            }
        }
        #endregion
    }
}
