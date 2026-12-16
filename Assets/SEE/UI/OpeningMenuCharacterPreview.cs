using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.EventSystems;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// A render-only character turntable with unscaled idle animation, model transitions and mouse controls.
    /// </summary>
    /// <remarks>
    /// Attached to the character page's RawImage. The viewer constructs transforms, mesh renderers
    /// and an Animator using the original player prefab and its shared assets.
    /// </remarks>
    internal sealed partial class OpeningMenuCharacterPreview : MonoBehaviour, IDragHandler, IScrollHandler
    {
        /// <summary>
        /// Duration of the complete fade-out and fade-in when changing characters, in seconds.
        /// </summary>
        private const float switchDuration = 0.28f;

        /// <summary>
        /// The UI surface receiving the camera's render texture and pointer events.
        /// </summary>
        private RawImage image;

        /// <summary>
        /// The isolated scene owned by this viewer.
        /// </summary>
        private Scene previewScene;

        /// <summary>
        /// The stage containing the camera, lights and render-only character.
        /// </summary>
        private GameObject stage;

        /// <summary>
        /// The pivot rotated by dragging the model.
        /// </summary>
        private Transform turntable;

        /// <summary>
        /// The camera rendering the stage into the UI.
        /// </summary>
        private Camera previewCamera;

        /// <summary>
        /// The render texture allocated by this viewer.
        /// </summary>
        private RenderTexture texture;

        /// <summary>
        /// The currently displayed render hierarchy.
        /// </summary>
        private GameObject model;

        /// <summary>
        /// The prepared avatar currently displayed by the viewer.
        /// </summary>
        private PreparedAvatar currentAvatar;

        /// <summary>
        /// The latest prepared avatar requested, coalescing rapid selection changes.
        /// </summary>
        private PreparedAvatar pendingAvatar;

        /// <summary>The callback awaiting completion of the current selection's transition.</summary>
        private Action pendingPresentation;

        /// <summary>
        /// Elapsed transition time, or a negative value when no transition is running.
        /// </summary>
        private float switchTime = -1;

        /// <summary>
        /// Whether the current transition has already replaced the old model.
        /// </summary>
        private bool swapped;

        /// <summary>
        /// The model's centered position, before the transition's slide offset.
        /// </summary>
        private Vector3 modelPosition;

        /// <summary>
        /// The camera distance that fits the complete character at normal zoom.
        /// </summary>
        private float framingDistance = 5;

        /// <summary>
        /// The desired rotation about the character's vertical axis, in degrees.
        /// </summary>
        private float targetYaw = -15;

        /// <summary>
        /// The current interpolated rotation, in degrees.
        /// </summary>
        private float yaw = -15;

        /// <summary>
        /// The desired zoom multiplier, clamped to keep the camera outside the model.
        /// </summary>
        private float targetZoom = 1;

        /// <summary>
        /// The current interpolated zoom multiplier.
        /// </summary>
        private float zoom = 1;

        /// <summary>
        /// The desired point on the character plane around which zooming and panning operate.
        /// </summary>
        private Vector3 targetFocus;

        /// <summary>
        /// The current interpolated point viewed by the camera.
        /// </summary>
        private Vector3 focus;

        /// <summary>
        /// The graph evaluating only the avatar's idle clip, without controller behaviours.
        /// </summary>
        private PlayableGraph idleGraph;

        /// <summary>
        /// The playable used to loop the idle clip manually.
        /// </summary>
        private AnimationClipPlayable idlePlayable;

        /// <summary>
        /// Duration of the current idle animation, in seconds.
        /// </summary>
        private float idleDuration;

        /// <summary>
        /// Elapsed unscaled animation time, in seconds.
        /// </summary>
        private float idleTime;

        /// <summary>
        /// The owned material softening the render surface's outer edge.
        /// </summary>
        private Material edgeMaterial;

        /// <summary>The quality setting to restore when the initialized viewer is destroyed.</summary>
        private bool? previousMipStreaming;

        /// <summary>Whether to keep the last preview frame while another avatar is loading.</summary>
        private bool waitingForAvatar;

        /// <summary>
        /// Reports when the named cached avatar has completed its visible transition.
        /// </summary>
        /// <param name="name">The registered avatar name.</param>
        /// <returns>True when the selected visual is fully displayed.</returns>
        internal bool IsDisplayingAvatar(string name) => preparedAvatars.TryGetValue(name, out PreparedAvatar avatar)
            && avatar == currentAvatar && switchTime < 0;

        /// <summary>Pauses drawing and animating the previous model while displaying the loading indicator.</summary>
        /// <param name="waiting">Whether the selected preview still needs to be prepared.</param>
        internal void SetWaitingForAvatar(bool waiting)
        {
            waitingForAvatar = waiting;
            if (previewCamera != null)
            {
                previewCamera.enabled = !waiting;
            }
        }

        /// <summary>
        /// Connects the viewer to its display surface without loading a model yet.
        /// </summary>
        /// <param name="output">The non-null RawImage on this game object.</param>
        internal void Initialize(RawImage output)
        {
            previousMipStreaming = QualitySettings.streamingMipmapsActive;
            QualitySettings.streamingMipmapsActive = true;
            image = output;
            image.enabled = false;
            image.raycastTarget = true;
            Shader shader = Resources.Load<Shader>("UI/OpeningMenu/SoftTexture");
            if (shader != null)
            {
                edgeMaterial = new Material(shader);
                edgeMaterial.SetFloat("_EdgeWidth", 44);
                edgeMaterial.SetFloat("_BlurRadius", 9);
                image.material = edgeMaterial;
            }
        }

        /// <summary>
        /// Displays an already prepared avatar, with a transition when another is visible.
        /// </summary>
        /// <param name="name">The registered name of a ready cached avatar.</param>
        /// <param name="presented">The non-null callback invoked when the avatar has finished transitioning.</param>
        /// <exception cref="System.Collections.Generic.KeyNotFoundException">The avatar has not been prepared.</exception>
        internal void ShowPreparedAvatar(string name, Action presented)
        {
            PreparedAvatar avatar = preparedAvatars[name];
            avatar.LastUsed = ++cacheClock;
            if (model == null)
            {
                ReplaceModel(avatar);
                presented();
                return;
            }
            if (avatar == currentAvatar && switchTime < 0)
            {
                presented();
                return;
            }

            pendingPresentation = presented;
            if (avatar != currentAvatar && pendingAvatar != avatar)
            {
                pendingAvatar = avatar;
                switchTime = 0;
                swapped = false;
            }
        }

        /// <summary>Discards a pending visual before it can replace the displayed avatar.</summary>
        internal void CancelPendingTransition()
        {
            pendingAvatar = null;
            pendingPresentation = null;
            switchTime = -1;
            swapped = false;
            if (model != null)
            {
                model.transform.localPosition = modelPosition;
            }
            if (image != null)
            {
                image.color = Color.white;
            }
        }

        /// <summary>
        /// Hides the displayed character and retains the prepared previews.
        /// </summary>
        internal void ClearAvatar()
        {
            if (model != null)
            {
                model.SetActive(false);
            }
            model = null;
            currentAvatar = null;
            idleGraph = default;
            CancelPendingTransition();
            image.enabled = false;
            if (previewCamera != null)
            {
                previewCamera.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Creates the isolated render scene, texture, camera and studio lighting.
        /// </summary>
        private void BuildStage()
        {
            previewScene = SceneManager.CreateScene($"Character Preview {GetInstanceID()}");
            stage = new GameObject("Character Preview Stage");
            SceneManager.MoveGameObjectToScene(stage, previewScene);
            // Other scene cameras must not see the studio, even if they render all loaded scenes.
            stage.transform.position = new Vector3(10000, 10000, 10000);
            turntable = new GameObject("Turntable").transform;
            turntable.SetParent(stage.transform, false);
            int height = Mathf.Max(1, Mathf.RoundToInt(1024 * image.rectTransform.rect.height / image.rectTransform.rect.width));
            texture = new RenderTexture(1024, height, 24, RenderTextureFormat.ARGB32)
            {
                name = "Character Preview",
                filterMode = FilterMode.Bilinear
            };
            texture.Create();
            image.texture = texture;
            previewCamera = new GameObject("Preview Camera").AddComponent<Camera>();
            previewCamera.transform.SetParent(stage.transform, false);
            previewCamera.scene = previewScene;
            previewCamera.targetTexture = texture;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = Color.clear;
            previewCamera.fieldOfView = 30;
            previewCamera.nearClipPlane = 0.05f;
            previewCamera.farClipPlane = 30;
            previewCamera.allowHDR = false;
            previewCamera.allowMSAA = false;
            previewCamera.enabled = !waitingForAvatar;
            previewCamera.cullingMask = 1 << LayerMask.NameToLayer("UI");
            previewCamera.gameObject.SetActive(false);
            AddLight("Key Light", new Vector3(2, 3, 4), new Color(1, 0.92f, 0.83f), 1.2f, LightType.Directional);
            AddLight("Fill Light", new Vector3(-3, 1, 3), new Color(0.65f, 0.82f, 1), 12);
            AddLight("Rim Light", new Vector3(0, 2, -3), new Color(0.3f, 0.7f, 1), 16);
        }

        /// <summary>
        /// Adds a studio light restricted to UI-layer renderers.
        /// </summary>
        /// <param name="name">The studio light's hierarchy name.</param>
        /// <param name="position">Its local position relative to the centered model.</param>
        /// <param name="color">The light's tint.</param>
        /// <param name="intensity">The light's intensity.</param>
        /// <param name="type">The light type, defaulting to a local point light.</param>
        private void AddLight(string name, Vector3 position, Color color, float intensity, LightType type = LightType.Point)
        {
            Light light = new GameObject(name).AddComponent<Light>();
            light.transform.SetParent(stage.transform, false);
            light.transform.localPosition = position;
            // URP Lit uses the studio's main directional light for skin and hair shading.
            light.type = type;
            light.transform.LookAt(stage.transform.position);
            light.range = 12;
            light.color = color;
            light.intensity = intensity;
            light.cullingMask = previewCamera.cullingMask;
            light.shadows = LightShadows.None;
        }

        /// <summary>
        /// Switches to a cached visual without copying, baking or loading on the selection frame.
        /// </summary>
        /// <param name="avatar">The prepared avatar to display.</param>
        private void ReplaceModel(PreparedAvatar avatar)
        {
            if (model != null)
            {
                model.SetActive(false);
            }
            currentAvatar = avatar;
            model = avatar.Root;
            modelPosition = avatar.Position;
            model.transform.localPosition = modelPosition;
            idleGraph = avatar.Graph;
            idlePlayable = avatar.Playable;
            idleDuration = avatar.IdleDuration;
            idleTime = 0;
            model.SetActive(true);
            if (idleGraph.IsValid())
            {
                idlePlayable.SetTime(0);
                idleGraph.Evaluate(0);
            }
            float scale = 2 / Mathf.Max(avatar.Size.y, 0.01f);
            float halfSize = Mathf.Max(1, avatar.Size.x * 0.5f * scale / previewCamera.aspect);
            framingDistance = halfSize / Mathf.Tan(previewCamera.fieldOfView * Mathf.Deg2Rad / 2) * 1.04f;
            focus = targetFocus = Vector3.up * 0.27f;
            zoom = targetZoom = 0.65f;
            image.enabled = true;
            previewCamera.gameObject.SetActive(isActiveAndEnabled);
            UpdateCamera();
        }

        /// <summary>
        /// Evaluates idle motion, smooth rotation and zoom, and the current model transition.
        /// </summary>
        private void Update()
        {
            if (model == null || waitingForAvatar)
            {
                return;
            }
            float smoothing = 1 - Mathf.Exp(-12 * Time.unscaledDeltaTime);
            yaw = Mathf.LerpAngle(yaw, targetYaw, smoothing);
            zoom = Mathf.Lerp(zoom, targetZoom, smoothing);
            focus = Vector3.Lerp(focus, targetFocus, smoothing);
            turntable.localRotation = Quaternion.Euler(0, yaw, 0);
            if (idleGraph.IsValid())
            {
                idleTime = (idleTime + Time.unscaledDeltaTime) % idleDuration;
                idlePlayable.SetTime(idleTime);
                idleGraph.Evaluate(0);
            }
            UpdateTransition();
            UpdateCamera();
        }

        /// <summary>
        /// Fades and slides out the old model, replaces it at the midpoint and brings in the new model.
        /// </summary>
        private void UpdateTransition()
        {
            if (switchTime < 0)
            {
                return;
            }
            switchTime += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(switchTime / switchDuration);
            if (progress >= 0.5f && !swapped)
            {
                if (pendingAvatar != null)
                {
                    ReplaceModel(pendingAvatar);
                    pendingAvatar = null;
                }
                swapped = true;
            }
            float visibility = Mathf.SmoothStep(0, 1, Mathf.Abs(progress * 2 - 1));
            image.color = new Color(1, 1, 1, visibility);
            if (model != null)
            {
                model.transform.localPosition = modelPosition + Vector3.right * ((1 - visibility) * 0.18f);
            }
            if (progress >= 1)
            {
                switchTime = -1;
                swapped = false;
                image.color = Color.white;
                Action avatarPresented = pendingPresentation;
                pendingPresentation = null;
                avatarPresented?.Invoke();
            }
        }

        /// <summary>
        /// Updates the camera after framing or zoom changes.
        /// </summary>
        private void UpdateCamera()
        {
            previewCamera.transform.localPosition = focus + Vector3.forward * (framingDistance * zoom);
            previewCamera.transform.localRotation = Quaternion.Euler(0, 180, 0);
        }

        /// <summary>
        /// Rotates with the left pointer button and pans with the middle or right pointer button.
        /// </summary>
        /// <param name="eventData">The non-null pointer event from the preview surface.</param>
        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                targetYaw = Mathf.Repeat(targetYaw + eventData.delta.x * 0.45f, 360);
                float height = image.rectTransform.rect.height * image.canvas.scaleFactor;
                float units = 2 * framingDistance * zoom * Mathf.Tan(previewCamera.fieldOfView * Mathf.Deg2Rad / 2) / Mathf.Max(1, height);
                targetFocus = ClampFocus(targetFocus - Vector3.up * eventData.delta.y * units);
            }
            else if (previewCamera != null)
            {
                float height = image.rectTransform.rect.height * image.canvas.scaleFactor;
                float unitsPerPixel = 2 * framingDistance * zoom * Mathf.Tan(previewCamera.fieldOfView * Mathf.Deg2Rad / 2) / Mathf.Max(1, height);
                Vector3 movement = previewCamera.transform.right * eventData.delta.x + previewCamera.transform.up * eventData.delta.y;
                targetFocus = ClampFocus(targetFocus - stage.transform.InverseTransformVector(movement) * unitsPerPixel);
            }
        }

        /// <summary>
        /// Zooms towards the pointer on the character plane, keeping that region in view.
        /// </summary>
        /// <param name="eventData">The non-null wheel event from the preview surface.</param>
        public void OnScroll(PointerEventData eventData)
        {
            if (previewCamera == null)
            {
                return;
            }
            float nextZoom = Mathf.Clamp(targetZoom * Mathf.Exp(-eventData.scrollDelta.y * 0.18f), 0.14f, 1f);
            Rect rect = image.rectTransform.rect;
            Vector2 point = Vector2.zero;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(image.rectTransform, eventData.position,
                                                                        eventData.enterEventCamera, out point) || !rect.Contains(point))
            {
                point = rect.center;
            }
            Vector2 viewport = new((point.x - rect.xMin) / rect.width, (point.y - rect.yMin) / rect.height);
            Ray ray = previewCamera.ViewportPointToRay(viewport);
            Plane plane = new(stage.transform.forward, stage.transform.position);
            if (plane.Raycast(ray, out float distance))
            {
                Vector3 anchor = stage.transform.InverseTransformPoint(ray.GetPoint(distance));
                targetFocus = ClampFocus(anchor + (focus - anchor) * (nextZoom / zoom));
            }
            targetFocus = Vector3.Lerp(targetFocus, Vector3.zero, Mathf.InverseLerp(0.8f, 1, nextZoom));
            targetZoom = nextZoom;
        }

        /// <summary>
        /// Keeps the viewed point close enough to the character to avoid losing the model completely.
        /// </summary>
        /// <param name="point">The desired point in studio space.</param>
        /// <returns>A point on the character plane within a modest panning margin.</returns>
        private static Vector3 ClampFocus(Vector3 point)
        {
            return new Vector3(Mathf.Clamp(point.x, -1.5f, 1.5f), Mathf.Clamp(point.y, -1.2f, 1.2f), 0);
        }

        /// <summary>
        /// Resumes the studio when returning to the character page.
        /// </summary>
        private void OnEnable()
        {
            if (stage != null)
            {
                stage.SetActive(true);
                turntable.gameObject.SetActive(true);
                previewCamera.gameObject.SetActive(model != null);
            }
        }

        /// <summary>
        /// Stops rendering and resets transitions while the character page is hidden.
        /// </summary>
        private void OnDisable()
        {
            if (stage != null)
            {
                previewCamera.gameObject.SetActive(false);
                turntable.gameObject.SetActive(false);
            }
            CancelPendingTransition();
        }

        /// <summary>
        /// Releases the owned animation graph, studio scene and GPU texture.
        /// </summary>
        private void OnDestroy()
        {
            if (edgeMaterial != null)
            {
                Destroyer.Destroy(edgeMaterial);
            }
            if (previousMipStreaming.HasValue)
            {
                QualitySettings.streamingMipmapsActive = previousMipStreaming.Value;
            }
            ReleasePreparedAvatars();
            if (stage != null)
            {
                Destroyer.Destroy((UnityEngine.Object)stage);
            }
            if (previewScene.IsValid() && previewScene.isLoaded)
            {
                SceneManager.UnloadSceneAsync(previewScene);
            }
            if (texture != null)
            {
                texture.Release();
                Destroyer.Destroy(texture);
            }
        }
    }
}
