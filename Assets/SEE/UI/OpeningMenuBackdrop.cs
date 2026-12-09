using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Plays the local city orbit behind the menu, retaining its poster until video is ready.
    /// </summary>
    internal sealed class OpeningMenuBackdrop : MonoBehaviour
    {
        /// <summary>
        /// The number of contiguous Gaussian pairs, retaining a broad blur without sparse taps.
        /// </summary>
        private const int blurIterations = 4;

        /// <summary>
        /// The menu's full-screen background surface.
        /// </summary>
        private RawImage image;

        /// <summary>
        /// The owned video decoder, absent when the optional movie is unavailable.
        /// </summary>
        private VideoPlayer player;

        /// <summary>
        /// The texture receiving decoded frames.
        /// </summary>
        private RenderTexture videoTexture;

        /// <summary>
        /// The downsampled and filtered poster texture.
        /// </summary>
        private RenderTexture posterTexture;

        /// <summary>
        /// The intermediate target used by both separable blur passes.
        /// </summary>
        private RenderTexture blurScratch;

        /// <summary>
        /// The half-resolution prefilter, preventing aliasing before quarter-resolution filtering.
        /// </summary>
        private RenderTexture prefilterTexture;

        /// <summary>
        /// The quarter-resolution image accumulating the contiguous Gaussian passes.
        /// </summary>
        private RenderTexture filteredTexture;

        /// <summary>
        /// The most recently filtered video frame, or minus one before playback.
        /// </summary>
        private long filteredFrame = -1;

        /// <summary>
        /// The owned UI blur material.
        /// </summary>
        private Material blur;

        /// <summary>Whether the menu has enabled playback.</summary>
        private bool playbackAllowed;

        /// <summary>
        /// Displays a softened poster immediately and sets up the local looping movie.
        /// </summary>
        /// <param name="output">The full-screen menu background.</param>
        internal void Initialize(RawImage output)
        {
            image = output;
            image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            Shader shader = Resources.Load<Shader>("UI/OpeningMenu/BackdropBlur");
            if (shader != null && shader.isSupported)
            {
                blur = new Material(shader);
            }
            prefilterTexture = WorkingTexture(960, 540);
            filteredTexture = WorkingTexture(480, 270);
            blurScratch = WorkingTexture(480, 270);
            Texture2D source = Resources.Load<Texture2D>("UI/OpeningMenu/CodeCityOrbitPoster");
            image.enabled = source != null;
            if (source != null)
            {
                posterTexture = new RenderTexture(960, 540, 0)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                Filter(source, posterTexture);
                image.texture = posterTexture;
            }
            AspectRatioFitter aspect = gameObject.AddComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            aspect.aspectRatio = source == null ? 16f / 9 : (float)source.width / source.height;
            bool linux = Application.platform is RuntimePlatform.LinuxEditor or RuntimePlatform.LinuxPlayer;
            string movie = Path.Combine(Application.streamingAssetsPath, "OpeningMenu",
                linux ? "CodeCityOrbit.webm" : "CodeCityOrbit.mp4");
            if (!File.Exists(movie) && !movie.Contains("://"))
            {
                return;
            }
            videoTexture = new RenderTexture(linux ? 960 : 1920, linux ? 540 : 1080, 0)
            {
                filterMode = FilterMode.Bilinear
            };
            videoTexture.Create();
            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = true;
            player.playbackSpeed = 0.5f;
            player.skipOnDrop = true;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = videoTexture;
            player.url = movie;
            player.frameReady += ShowVideo;
            player.prepareCompleted += StartVideo;
            player.errorReceived += RestorePoster;
        }

        /// <summary>Starts the video when the menu is ready to display it.</summary>
        internal void AllowPlayback()
        {
            playbackAllowed = true;
            if (isActiveAndEnabled && player != null)
            {
                PrepareVideo();
            }
        }

        /// <summary>
        /// Starts playback after preparation while retaining the poster until a frame arrives.
        /// </summary>
        /// <param name="source">The prepared decoder.</param>
        private void StartVideo(VideoPlayer source)
        {
            if (isActiveAndEnabled)
            {
                source.Play();
            }
        }

        /// <summary>
        /// Swaps the poster for a fully decoded frame without a black loading flash.
        /// </summary>
        /// <param name="source">The decoder supplying the frame.</param>
        /// <param name="frame">The decoded frame number.</param>
        private void ShowVideo(VideoPlayer source, long frame)
        {
            if (!isActiveAndEnabled || frame == filteredFrame)
            {
                return;
            }
            Filter(videoTexture);
            filteredFrame = frame;
            image.texture = filteredTexture;
            image.enabled = true;
            source.sendFrameReadyEvents = false;
        }

        /// <summary>
        /// Keeps the menu usable if the platform cannot decode the movie.
        /// </summary>
        /// <param name="source">The decoder reporting the failure.</param>
        /// <param name="message">The platform's decoder message.</param>
        private void RestorePoster(VideoPlayer source, string message)
        {
            Debug.LogWarning($"Could not play the opening-menu background: {message}\n");
            image.texture = posterTexture;
            image.enabled = posterTexture != null;
            filteredFrame = -1;
            source.sendFrameReadyEvents = false;
            source.Stop();
        }

        /// <summary>
        /// Resumes the background when the menu returns.
        /// </summary>
        private void OnEnable()
        {
            if (playbackAllowed && player != null)
            {
                if (player.isPrepared)
                {
                    player.Play();
                }
                else
                {
                    // Unity releases the decoder when its GameObject becomes inactive.
                    PrepareVideo();
                }
            }
        }

        /// <summary>Keeps the poster in view until the new decoder session provides its first frame.</summary>
        private void PrepareVideo()
        {
            image.texture = posterTexture;
            image.enabled = posterTexture != null;
            filteredFrame = -1;
            player.sendFrameReadyEvents = true;
            player.Prepare();
        }

        /// <summary>
        /// Filters each newly decoded frame once, independently of the UI frame rate.
        /// </summary>
        private void LateUpdate()
        {
            if (player != null && player.isPrepared && player.frame >= 0 && player.frame != filteredFrame)
            {
                ShowVideo(player, player.frame);
            }
        }

        /// <summary>
        /// Downsamples and applies a smooth Gaussian filter without displaced image copies.
        /// </summary>
        /// <param name="source">The poster or decoded video texture.</param>
        /// <param name="destination">The separate poster target, or null to display the filtered buffer directly.</param>
        private void Filter(Texture source, RenderTexture destination = null)
        {
            RenderTexture previousTarget = RenderTexture.active;
            try
            {
                // Downsample in stages to avoid aliasing thin city details into stripes.
                if (source.width > prefilterTexture.width || source.height > prefilterTexture.height)
                {
                    Graphics.Blit(source, prefilterTexture);
                    source = prefilterTexture;
                }
                Graphics.Blit(source, filteredTexture);
                if (blur != null)
                {
                    for (int pass = 0; pass < blurIterations; pass++)
                    {
                        blur.SetVector("_Direction", Vector2.right);
                        Graphics.Blit(filteredTexture, blurScratch, blur);
                        blur.SetVector("_Direction", Vector2.up);
                        Graphics.Blit(blurScratch, filteredTexture, blur);
                    }
                }
                if (destination != null)
                {
                    Graphics.Blit(filteredTexture, destination);
                }
            }
            finally
            {
                RenderTexture.active = previousTarget;
            }
        }

        /// <summary>
        /// Allocates a clamped, high-precision work target to avoid quantization between blur passes.
        /// </summary>
        /// <param name="width">The positive target width.</param>
        /// <param name="height">The positive target height.</param>
        /// <returns>The owned working texture.</returns>
        private static RenderTexture WorkingTexture(int width, int height)
        {
            RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            return new RenderTexture(width, height, 0, format)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        /// <summary>
        /// Stops decoding while the menu is hidden.
        /// </summary>
        private void OnDisable()
        {
            if (player != null)
            {
                if (player.isPrepared)
                {
                    player.Pause();
                }
                else
                {
                    player.Stop();
                }
            }
        }

        /// <summary>
        /// Releases the decoder and all owned GPU resources.
        /// </summary>
        private void OnDestroy()
        {
            if (player != null)
            {
                player.frameReady -= ShowVideo;
                player.prepareCompleted -= StartVideo;
                player.errorReceived -= RestorePoster;
                player.Stop();
                player.targetTexture = null;
            }
            if (videoTexture != null)
            {
                videoTexture.Release();
                Destroyer.Destroy(videoTexture);
            }
            if (blurScratch != null)
            {
                blurScratch.Release();
                Destroyer.Destroy(blurScratch);
            }
            if (prefilterTexture != null)
            {
                prefilterTexture.Release();
                Destroyer.Destroy(prefilterTexture);
            }
            if (filteredTexture != null)
            {
                filteredTexture.Release();
                Destroyer.Destroy(filteredTexture);
            }
            if (posterTexture != null)
            {
                posterTexture.Release();
                Destroyer.Destroy(posterTexture);
            }
            if (blur != null)
            {
                Destroyer.Destroy(blur);
            }
        }
    }
}
