using SEE.UserSettings;
using SEE.Net.Actions.GraphElement;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using static SEE.Audio.IAudioManager;
using static SEE.Audio.SceneContext;

namespace SEE.Audio
{
    /// <summary>
    /// Implements the <see cref="IAudioManager"/> interface.
    /// </summary>
    public class AudioManagerImpl : MonoBehaviour, IAudioManager
    {
        #region Audio Clips

        /// <summary>
        /// The music played in the lobby scene.
        /// </summary>
        public AudioClip LobbyMusic;

        /// <summary>
        /// The music played in all scenes other than the lobby scene.
        /// </summary>
        public AudioClip GameMusic;

        /// <summary>
        /// The sound effect played when clicking objects.
        /// </summary>
        public AudioClip ClickSoundEffect;

        /// <summary>
        /// The sound effect played when dropping objects.
        /// </summary>
        public AudioClip DropSoundEffect;

        /// <summary>
        /// The sound effect played when picking up objects.
        /// </summary>
        public AudioClip PickSoundEffect;

        /// <summary>
        /// The sound effect played when creating new edges.
        /// </summary>
        public AudioClip NewEdgeSoundEffect;

        /// <summary>
        /// The sound effect played when creating new nodes.
        /// </summary>
        public AudioClip NewNodeSoundEffect;

        /// <summary>
        /// The sound effect played when drawing.
        /// </summary>
        public AudioClip ScribbleSoundEffect;

        /// <summary>
        /// The sound effect played when players are walking.
        /// </summary>
        public AudioClip FootstepSoundEffect;

        /// <summary>
        /// The sound effect played when clicking the okay button.
        /// </summary>
        public AudioClip OkayButtonSoundEffect;

        /// <summary>
        /// The sound effect played when clicking the cancel button.
        /// </summary>
        public AudioClip CancelButtonSoundEffect;

        /// <summary>
        /// The sound effect played when hovering over objects.
        /// </summary>
        public AudioClip HoverSoundEffect;

        #endregion Audio Clips

        /// <summary>
        /// Contains a list of Game Objects that had an AudioSource attached to them to play a sound effect.
        /// </summary>
        private readonly ISet<AudioGameObject> soundEffectGameObjects = new HashSet<AudioGameObject>();

        /// <summary>
        /// The player's GameObject, used to play music (which is in an ambient environment, rather than being directional).
        /// </summary>
        public GameObject PlayerObject;

        /// <summary>
        /// Stores the current scene name.
        /// </summary>
        private SceneType currentScene;

        /// <summary>
        /// Queue of music tracks to be played by the audio manager.
        /// </summary>
        private readonly Queue<AudioClip> musicQueue = new Queue<AudioClip>();

        /// <summary>
        /// Our global music player.
        /// </summary>
        private AudioSource musicPlayer;

        /// <summary>
        /// Singleton instance
        /// </summary>
        private static AudioManagerImpl instance = null;

        /// <summary>
        /// Audio source used for playing sound effects.
        /// </summary>
        private AudioSource soundEffectPlayer;

        /// <summary>The cached menu click clip.</summary>
        private AudioClip menuClick;

        /// <summary>
        /// Stores the current state of the music player.
        /// </summary>
        private bool musicPaused = false;

        /// <summary>
        /// Get the singleton instance.
        /// </summary>
        /// <returns>The AudioManager singleton instance.</returns>
        public static AudioManagerImpl Instance()
        {
            return instance != null ? instance : null;
        }

        /// <summary>
        /// Attaches an audio player for music to the player's game object.
        /// </summary>
        private void AttachAudioPlayer()
        {
            PlayerObject.AddComponent<AudioSource>();
            musicPlayer = PlayerObject.GetComponent<AudioSource>();
            musicPlayer.volume = MusicVolume;
            musicPlayer.mute = MusicMuted;
        }

        /// <summary>
        /// Default MonoBehaviour method, executed when the object is created.
        /// Initializes a global audio player and starts the lobby music.
        /// </summary>
        private void Start()
        {
            instance = this; // required since a mono behaviour object cannot be instantiated.
            AttachAudioPlayer();
            InitializeSoundEffectPlayer();
            currentScene = SceneContext.GetSceneType(SceneManager.GetActiveScene());
            QueueMusic();
        }

        /// <summary>
        /// Attaches an audio player for sound effects to the player's game object.
        /// </summary>
        private void InitializeSoundEffectPlayer()
        {
            soundEffectPlayer = PlayerObject.AddComponent<AudioSource>();
            soundEffectPlayer.volume = SoundEffectsVolume;
            soundEffectPlayer.mute = SoundEffectsMuted;
        }

        /// <summary>
        /// Default MonoBehaviour method, called every frame,
        /// Checks if the current scene has changed since the last frame, and
        /// plays music according to the loaded scene.
        /// Also ensures that sound effects that should be played are played.
        /// </summary>
        private void Update()
        {
            if (CheckSceneChanged())
            {
                GameStateChanged();
            }
            HandleSceneMusic();
            DeleteRemovedAudioObjects(GetRemovedAudioObjects());
        }

        /// <summary>
        /// Removes removed <see cref="AudioGameObject">s from the AudioManager's AudioObject collection.
        /// </summary>
        /// <param name="removedElements">A list of <see cref="AudioGameObject">s that were removed in the current frame.</param>
        private void DeleteRemovedAudioObjects(ISet<AudioGameObject> removedElements)
        {
            soundEffectGameObjects.ExceptWith(removedElements);
        }

        /// <summary>
        /// Returns a HashSet of AudioObjects that have been removed in the current frame.
        /// Additionally calls the update method of any object that was not removed.
        /// </summary>
        /// <returns>A HashSet of removed AudiObjects.</returns>
        private ISet<AudioGameObject> GetRemovedAudioObjects()
        {
            ISet<AudioGameObject> removedElements = new HashSet<AudioGameObject>();
            foreach (AudioGameObject audioGameObject in soundEffectGameObjects)
            {
                if (audioGameObject.AttachedObject == null || audioGameObject.IsQueueEmpty())
                {
                    removedElements.Add(audioGameObject);
                }
                else
                {
                    try
                    {
                        audioGameObject.Update();
                    }
                    catch
                    {
                        // Block executed when referenced element no longer exists in scene.
                        removedElements.Add(audioGameObject);
                    }
                }
            }
            return removedElements;
        }

        /// <summary>
        /// Checks if there is still music playing, if not queues another music track.
        /// </summary>
        private void HandleSceneMusic()
        {
            if (musicPlayer == null || soundEffectPlayer == null)
            {
                AttachAudioPlayer();
            }
            if (!musicPlayer.isPlaying && !musicPaused)
            {
                if (musicPlayer.clip == null)
                {
                    if (musicQueue.Count == 0)
                    {
                        QueueMusic();
                    }
                    musicPlayer.clip = musicQueue.Dequeue();
                }
                musicPlayer.loop = true;
                musicPlayer.Play();
            }
        }

        /// <summary>
        /// Check if the loaded scene was changed, by comparing the current scene's name
        /// with the scene name from the last frame.
        /// </summary>
        /// <returns>True if the scene was changed, false otherwise.</returns>
        private bool CheckSceneChanged()
        {
            SceneType newScene = SceneContext.GetSceneType(SceneManager.GetActiveScene());
            if (newScene != currentScene)
            {
                currentScene = newScene;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Applies the volume changes.
        /// </summary>
        private void TriggerVolumeChanges()
        {
            musicPlayer.volume = MusicVolume;
            musicPlayer.mute = MusicMuted;
            soundEffectPlayer.volume = SoundEffectsVolume;
            soundEffectPlayer.mute = SoundEffectsMuted;
            foreach (AudioGameObject audioGameObject in soundEffectGameObjects)
            {
                audioGameObject.Volume = SoundEffectsVolume;
                audioGameObject.Mute = SoundEffectsMuted;
            }
        }

        #region IAudioManager Members

        /// <inheritdoc />
        public float MusicVolume
        {
            get => UserSetting.Instance.Audio.MusicVolume;
            set
            {
                UserSetting.Instance.Audio.MusicVolume = Mathf.Clamp(value, 0f, 1f);
                TriggerVolumeChanges();
            }
        }

        /// <inheritdoc />
        public float SoundEffectsVolume
        {
            get => UserSetting.Instance.Audio.SoundEffectsVolume;
            set
            {
                UserSetting.Instance.Audio.SoundEffectsVolume = Mathf.Clamp(value, 0f, 1f);
                TriggerVolumeChanges();
            }
        }

        /// <inheritdoc />
        public bool MusicMuted
        {
            get => UserSetting.Instance.Audio.MusicMuted;
            set
            {
                UserSetting.Instance.Audio.MusicMuted = value;
                TriggerVolumeChanges();
                if (value)
                {
                    PauseMusic();
                }
                else
                {
                    ResumeMusic();
                }
            }
        }

        /// <inheritdoc />
        public bool SoundEffectsMuted
        {
            get => UserSetting.Instance.Audio.SoundEffectsMuted;
            set
            {
                UserSetting.Instance.Audio.SoundEffectsMuted = value;
                TriggerVolumeChanges();
            }
        }

        /// <inheritdoc />
        public bool RemoteSoundEffectsMuted
        {
            get => UserSetting.Instance.Audio.RemoteSoundEffectsMuted;
            set
            {
                UserSetting.Instance.Audio.RemoteSoundEffectsMuted = value;
                TriggerVolumeChanges();
            }
        }

        /// <summary>
        /// Changes playing music when switching scenes.
        /// </summary>
        public void GameStateChanged()
        {
            soundEffectGameObjects.Clear();
            QueueMusic();
            if (!musicPaused)
            {
                musicPlayer.Stop();
            }
            musicPlayer.clip = musicQueue.Dequeue();
        }

        /// <inheritdoc />
        public void PauseMusic()
        {
            if (musicPlayer.isPlaying)
            {
                musicPlayer.Pause();
                musicPaused = true;
            }
        }

        /// <inheritdoc />
        public void ResumeMusic()
        {
            if (!musicPlayer.isPlaying)
            {
                musicPlayer.Play();
                musicPaused = false;
            }
        }

        #endregion IAudioManager Members

        #region Public Methods

        /// <summary>
        /// Public API method for playing sound effects.
        /// </summary>
        /// <param name="soundEffect">The sound effect to play.</param>
        /// <param name="sentToClients">Whether the sound effect should be propagated to other players.</param>
        public static void EnqueueSoundEffect(SoundEffect soundEffect, bool sentToClients = false)
        {
            if (instance != null)
            {
                AudioManagerImpl.Instance().PlaySoundEffect(soundEffect);
            }
        }

        /// <summary>
        /// Public API method for playing sound effects.
        /// </summary>
        /// <param name="soundEffect">The sound effect to play.</param>
        /// <param name="sourceObject">The object the sound should eminate from.</param>
        /// <param name="sendToPeers">Whether the sound effect should be propagated to other players.</param>
        /// <param name="receivedFromPeer">Whether the sound effect was received from another player.</param>
        public static void EnqueueSoundEffect(SoundEffect soundEffect, GameObject sourceObject, bool sendToPeers = false, bool receivedFromPeer = false)
        {
            if (instance != null)
            {
                if (sourceObject == null)
                {
                    EnqueueSoundEffect(soundEffect);
                    return;
                }
                AudioManagerImpl.Instance().QueueSoundEffect(soundEffect, sourceObject, sendToPeers, receivedFromPeer);
            }
        }

        #endregion Public Methods

        /// <summary>
        /// Plays a sound effect without specifying the object which the sound is originating from.
        /// <para>
        /// The GameObject used is the player object itself (ambient sound rather than directional sound is used).
        /// </para><para>
        /// Any currently playing sound effect is interrupted.
        /// </para>
        /// </summary>
        /// <param name="soundEffect">The sound effect that should be played.</param>
        private void PlaySoundEffect(SoundEffect soundEffect)
        {
            soundEffectPlayer.Stop();
            soundEffectPlayer.clip = GetAudioClipFromSoundEffectName(soundEffect);
            soundEffectPlayer.Play();
        }

        /// <summary>
        /// Adds a sound effect to the sound effect queue while checking,
        /// if the sound effect was passed from a multiplayer connected player,
        /// or from the local game instance (to prevent endless sound effect loops).
        /// </summary>
        /// <param name="soundEffect">The sound effect that should be added to the sound effect queue.</param>
        /// <param name="sourceObject">The GameObject where the sound originated from.</param>
        /// <param name="sendToPeers">Whether the sound effect should be propagated to other players.</param>
        /// <param name="receivedFromPeer">Whether the sound effect was received from another player.</param>
        private void QueueSoundEffect(SoundEffect soundEffect, GameObject sourceObject, bool sendToPeers = false, bool receivedFromPeer = false)
        {
            if (receivedFromPeer && RemoteSoundEffectsMuted)
            {
                return;
            }

            AudioGameObject controlObject = soundEffectGameObjects.FirstOrDefault(x => x.AttachedObject == sourceObject);
            if (controlObject == null)
            {
                controlObject = new AudioGameObject(sourceObject, SoundEffectsVolume, UserSetting.Instance.Audio.SoundEffectsMuted);
                soundEffectGameObjects.Add(controlObject);
            }
            controlObject.EnqueueSoundEffect(GetAudioClipFromSoundEffectName(soundEffect));

            if (sendToPeers && !receivedFromPeer && currentScene != SceneType.Lobby)
            {
                new SoundEffectNetAction(sourceObject.name, soundEffect).Execute();
            }
        }

        /// <summary>
        /// Queues music based on the loaded scene.
        /// </summary>
        private void QueueMusic()
        {
            QueueMusic(currentScene);
        }

        /// <summary>
        /// Adds a new music track to the music queue.
        /// </summary>
        /// <param name="sceneType">The current type of scene.</param>
        private void QueueMusic(SceneType sceneType)
        {
            musicQueue.Enqueue(GetAudioClipFromMusicName(sceneType == SceneType.Lobby ? Music.LobbySound : Music.WorldSound));
        }

        /// <summary>
        /// Get the AudioClip of the music that should be played.
        /// </summary>
        /// <param name="music">The music track that should be played.</param>
        /// <returns>An AudioSource matching the given enum music name.</returns>
        private AudioClip GetAudioClipFromMusicName(Music music) => music switch
        {
            Music.LobbySound => LobbyMusic,
            Music.WorldSound => GameMusic,
            _ => throw new System.Exception($"Unhandled {music}."),
        };

        /// <summary>
        /// Get the AudioClip of the sound effect that should be played.
        /// </summary>
        /// <param name="soundEffect">The sound effect that should be played.</param>
        /// <returns>An AudioSource matching the given enum sound effect name.</returns>
        private AudioClip GetAudioClipFromSoundEffectName(SoundEffect soundEffect) => soundEffect switch
        {
            SoundEffect.ClickSound => ClickSoundEffect,
            SoundEffect.MenuClickSound => menuClick != null ? menuClick : menuClick = Resources.Load<AudioClip>("Audio/MenuClick"),
            SoundEffect.DropSound => DropSoundEffect,
            SoundEffect.OkaySound => OkayButtonSoundEffect,
            SoundEffect.PickupSound => PickSoundEffect,
            SoundEffect.NewEdgeSound => NewEdgeSoundEffect,
            SoundEffect.NewNodeSound => NewNodeSoundEffect,
            SoundEffect.WalkingSound => FootstepSoundEffect,
            SoundEffect.CancelSound => CancelButtonSoundEffect,
            SoundEffect.ScribbleSound => ScribbleSoundEffect,
            SoundEffect.HoverSound => HoverSoundEffect,
            _ => ClickSoundEffect,
        };
    }
}
