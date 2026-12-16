using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Bounded preparation and reuse of render-only avatars outside selection frames.
    /// </summary>
    internal sealed partial class OpeningMenuCharacterPreview
    {
        /// <summary>
        /// A fully prepared visual and its manually evaluated idle graph.
        /// </summary>
        private sealed class PreparedAvatar
        {
            /// <summary>The character geometry size before scaling.</summary>
            internal Vector3 Size;
            /// <summary>The owned render-only skeleton.</summary>
            internal GameObject Root;
            /// <summary>The centered normalized root position.</summary>
            internal Vector3 Position;
            /// <summary>The owned idle graph, invalid when no idle is available.</summary>
            internal PlayableGraph Graph;
            /// <summary>The looping idle playable.</summary>
            internal AnimationClipPlayable Playable;
            /// <summary>The positive idle duration.</summary>
            internal float IdleDuration = 1;
            /// <summary>The last request's increasing sequence number.</summary>
            internal long LastUsed;
        }

        /// <summary>The number of avatar resource requests using the background loading budget.</summary>
        private static int loadingRequests;

        /// <summary>The background loading priority to restore after the last request completes.</summary>
        private static ThreadPriority previousLoadingPriority;

        /// <summary>
        /// Ready visuals, bounded to three including the visible one.
        /// </summary>
        private readonly Dictionary<string, PreparedAvatar> preparedAvatars = new();

        /// <summary>
        /// Sequence used to retain the most recently requested previews.
        /// </summary>
        private long cacheClock;

        /// <summary>Invalidates in-flight work when the menu releases its cache.</summary>
        private int preparationVersion;

        /// <summary>
        /// The currently building visual, released if preparation is interrupted.
        /// </summary>
        private PreparedAvatar buildingAvatar;

        /// <summary>
        /// The last frame's start of bounded hierarchy work.
        /// </summary>
        private double sliceStarted;

        /// <summary>
        /// The number of small operations performed in the current slice.
        /// </summary>
        private int sliceOperations;

        /// <summary>The frame to which the current work budget belongs.</summary>
        private int sliceFrame = -1;

        /// <summary>
        /// The offscreen camera used to warm one renderer at a time.
        /// </summary>
        private Camera warmupCamera;

        /// <summary>
        /// The small offscreen target used by the warmup camera.
        /// </summary>
        private RenderTexture warmupTexture;

        /// <summary>The last frame submitted by the normal render loop for the warmup camera.</summary>
        private int warmupRenderedFrame = -1;

        /// <summary>
        /// The last request that failed resource validation, distinct from a preempted request.
        /// </summary>
        internal string LastPreparationFailure { get; private set; }

        /// <summary>
        /// Reports whether a cached avatar can be selected without construction or loading.
        /// </summary>
        /// <param name="name">The registered avatar name.</param>
        /// <returns>True when all visual preparation is complete.</returns>
        internal bool HasPreparedAvatar(string name) => preparedAvatars.ContainsKey(name);

        /// <summary>
        /// Spreads skeleton, renderer and GPU setup for a resident model over multiple frames.
        /// </summary>
        /// <param name="name">The registered avatar name.</param>
        /// <param name="prefab">The already loaded original model prefab.</param>
        /// <param name="idle">The original idle clip, or null if unavailable.</param>
        /// <param name="needed">Whether this preview is still selected or queued for preloading.</param>
        /// <returns>An enumerator yielding between bounded preparation steps.</returns>
        internal IEnumerator PrepareAvatar(string name, GameObject prefab, AnimationClip idle, Func<bool> needed)
        {
            int version = preparationVersion;
            /// <summary>Whether this preparation still belongs to the selected or prefetched model.</summary>
            /// <returns>True while the preparation remains requested.</returns>
            bool StillNeeded() => version == preparationVersion && needed();
            if (preparedAvatars.TryGetValue(name, out PreparedAvatar existing))
            {
                existing.LastUsed = ++cacheClock;
                yield break;
            }
            LastPreparationFailure = null;
            if (stage == null)
            {
                BuildStage();
            }
            int layer = LayerMask.NameToLayer("UI");
            PreparedAvatar entry = new() { Root = new GameObject(name) { layer = layer }, LastUsed = ++cacheClock };
            buildingAvatar = entry;
            entry.Root.SetActive(false);
            entry.Root.transform.SetParent(stage.transform, false);
            Dictionary<Transform, Transform> transforms = new();
            foreach (Transform source in prefab.GetComponentsInChildren<Transform>(true))
            {
                if (!StillNeeded())
                {
                    AbandonPreparation();
                    yield break;
                }
                bool isRoot = source == prefab.transform;
                // Exclude the entire UI subtree and skip its children when their parent was excluded.
                if (source is RectTransform || (!isRoot && !transforms.ContainsKey(source.parent)))
                {
                    continue;
                }
                Transform target = new GameObject(source.name) { layer = layer }.transform;
                target.SetParent(isRoot ? entry.Root.transform : transforms[source.parent], false);
                target.SetLocalPositionAndRotation(isRoot ? Vector3.zero : source.localPosition, source.localRotation);
                target.localScale = source.localScale;
                target.gameObject.SetActive(source.gameObject.activeSelf);
                transforms.Add(source, target);
                if (SliceFinished())
                {
                    yield return null;
                }
            }
            List<Renderer> renderers = new();
            Bounds bounds = default;
            foreach (Renderer source in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (!StillNeeded())
                {
                    AbandonPreparation();
                    yield break;
                }
                if (!source.enabled || !IsActiveInPrefab(source.transform)
                    || !transforms.TryGetValue(source.transform, out Transform target))
                {
                    continue;
                }
                Renderer renderer;
                if (source is SkinnedMeshRenderer skin && skin.sharedMesh != null)
                {
                    Mesh mesh = skin.sharedMesh;
                    SkinnedMeshRenderer copy = target.gameObject.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = mesh;
                    copy.bones = skin.bones.Select(bone => CopiedBone(transforms, bone)).ToArray();
                    copy.rootBone = CopiedBone(transforms, skin.rootBone);
                    copy.localBounds = skin.localBounds;
                    copy.quality = skin.quality;
                    for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                    {
                        float weight = skin.GetBlendShapeWeight(shape);
                        if (weight != 0)
                        {
                            copy.SetBlendShapeWeight(shape, weight);
                        }
                    }
                    renderer = copy;
                }
                else if (source is MeshRenderer && source.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null)
                {
                    target.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    renderer = target.gameObject.AddComponent<MeshRenderer>();
                }
                else
                {
                    continue;
                }
                renderer.sharedMaterials = source.sharedMaterials;
                EncapsulateRenderer(ref bounds, renderer, entry.Root.transform, renderers.Count == 0);
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.enabled = false;
                renderers.Add(renderer);
                // Give the UI a frame between renderers, which can each initialize native resources.
                yield return null;
            }
            if (renderers.Count == 0)
            {
                LastPreparationFailure = name;
                AbandonPreparation();
                yield break;
            }
            Animator sourceAnimator = prefab.GetComponentsInChildren<Animator>(true)
                .FirstOrDefault(candidate => candidate.avatar != null && candidate.avatar.isValid);
            if (sourceAnimator != null && transforms.TryGetValue(sourceAnimator.transform, out Transform animatorTarget))
            {
                if (idle != null)
                {
                    ConfigureIdle(entry, animatorTarget, sourceAnimator.avatar, idle);
                }
            }
            entry.Size = bounds.size;
            float scale = 2 / Mathf.Max(entry.Size.y, 0.01f);
            entry.Root.transform.localScale = Vector3.one * scale;
            entry.Position = -bounds.center * scale;
            entry.Root.transform.localPosition = entry.Position + Vector3.right * 50;
            entry.Root.SetActive(true);
            if (entry.Graph.IsValid())
            {
                entry.Graph.Evaluate(0);
            }
            if (!StillNeeded())
            {
                AbandonPreparation();
                yield break;
            }
            if (renderers.Count > 0 && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                EnsureWarmupCamera();
                warmupCamera.transform.localPosition = new Vector3(50, 0, 5);
                warmupCamera.enabled = true;
                // Warmup is optional. The render loop can be paused or skip camera submission.
                float warmupDeadline = Time.realtimeSinceStartup + 1;
                foreach (Renderer renderer in renderers)
                {
                    renderer.enabled = true;
                    int requestedFrame = Time.frameCount;
                    bool compiling;
                    do
                    {
                        yield return null;
                        if (!StillNeeded())
                        {
                            AbandonPreparation();
                            yield break;
                        }
#if UNITY_EDITOR
                        compiling = UnityEditor.ShaderUtil.anythingCompiling;
#else
                        compiling = false;
#endif
                    }
                    while ((warmupRenderedFrame < requestedFrame || compiling)
                           && Time.realtimeSinceStartup < warmupDeadline);
                    renderer.enabled = false;
                    if (Time.realtimeSinceStartup >= warmupDeadline)
                    {
                        break;
                    }
                }
                warmupCamera.enabled = false;
            }
            entry.Root.SetActive(false);
            entry.Root.transform.SetParent(turntable, false);
            entry.Root.transform.localPosition = entry.Position;
            foreach (Renderer renderer in renderers)
            {
                renderer.enabled = true;
            }
            preparedAvatars[name] = entry;
            buildingAvatar = null;
            TrimPreparedAvatars();
        }

        /// <summary>
        /// Starts a low-priority request for an original model or animation asset.
        /// </summary>
        /// <typeparam name="T">The type of asset being loaded.</typeparam>
        /// <param name="path">The asset path relative to Resources.</param>
        /// <returns>The Unity request, which completes even if its preview is no longer needed.</returns>
        internal static ResourceRequest LoadOriginalAsset<T>(string path) where T : UnityEngine.Object
        {
            if (loadingRequests++ == 0)
            {
                previousLoadingPriority = Application.backgroundLoadingPriority;
                Application.backgroundLoadingPriority = ThreadPriority.Low;
            }
            ResourceRequest request = Resources.LoadAsync<T>(path);
            request.completed += _ =>
            {
                if (--loadingRequests == 0)
                {
                    Application.backgroundLoadingPriority = previousLoadingPriority;
                }
            };
            return request;
        }

        /// <summary>Finds the render-only transform corresponding to a prefab bone.</summary>
        /// <param name="transforms">The transforms copied so far.</param>
        /// <param name="bone">The original optional transform.</param>
        /// <returns>The bone used by the preview, or null if unassigned.</returns>
        private static Transform CopiedBone(Dictionary<Transform, Transform> transforms, Transform bone)
            => bone != null ? transforms.GetValueOrDefault(bone) : null;

        /// <summary>Checks authored activity through a prefab transform's ancestors.</summary>
        /// <param name="source">The uninstantiated prefab transform.</param>
        /// <returns>Whether the renderer would be active in an instance.</returns>
        private static bool IsActiveInPrefab(Transform source)
        {
            for (Transform ancestor = source; ancestor != null; ancestor = ancestor.parent)
            {
                if (!ancestor.gameObject.activeSelf)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>Extends the character bounds without reading or baking any mesh vertices.</summary>
        /// <param name="bounds">The bounds in the preview root's coordinates.</param>
        /// <param name="renderer">The new renderer bound to its original mesh.</param>
        /// <param name="root">The unscaled preview root.</param>
        /// <param name="first">Whether these are the first bounds.</param>
        private static void EncapsulateRenderer(ref Bounds bounds, Renderer renderer, Transform root, bool first)
        {
            Bounds local = renderer.localBounds;
            Transform origin = renderer is SkinnedMeshRenderer skin && skin.rootBone != null
                ? skin.rootBone : renderer.transform;
            Matrix4x4 toRoot = root.worldToLocalMatrix * origin.localToWorldMatrix;
            Vector3 min = local.min;
            Vector3 max = local.max;
            if (first)
            {
                bounds = new Bounds(toRoot.MultiplyPoint3x4(min), Vector3.zero);
            }
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = new((corner & 1) == 0 ? min.x : max.x,
                                    (corner & 2) == 0 ? min.y : max.y,
                                    (corner & 4) == 0 ? min.z : max.z);
                bounds.Encapsulate(toRoot.MultiplyPoint3x4(point));
            }
        }

        /// <summary>Prepares the unmodified idle clip and humanoid mapping from the player's prefab.</summary>
        /// <param name="entry">The cached character whose graph will own playback.</param>
        /// <param name="target">The transform corresponding to the original animator.</param>
        /// <param name="avatar">The original humanoid mapping.</param>
        /// <param name="idle">The original idle clip.</param>
        private static void ConfigureIdle(PreparedAvatar entry, Transform target, Avatar avatar, AnimationClip idle)
        {
            Animator animator = target.gameObject.AddComponent<Animator>();
            animator.avatar = avatar;
            animator.applyRootMotion = false;
            animator.fireEvents = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            entry.Graph = PlayableGraph.Create("Prepared Avatar Idle");
            entry.Graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            entry.Playable = AnimationClipPlayable.Create(entry.Graph, idle);
            entry.Playable.SetApplyFootIK(false);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(entry.Graph, "Idle", animator);
            output.SetSourcePlayable(entry.Playable);
            entry.IdleDuration = Mathf.Max(idle.length, 0.01f);
            entry.Graph.Play();
        }

        /// <summary>
        /// Ends a slice after sixteen small operations or two milliseconds.
        /// </summary>
        /// <returns>Whether preparation should yield to the UI and video.</returns>
        private bool SliceFinished()
        {
            if (sliceFrame != Time.frameCount)
            {
                sliceFrame = Time.frameCount;
                sliceStarted = Time.realtimeSinceStartupAsDouble;
                sliceOperations = 0;
            }
            if (++sliceOperations < 16 && Time.realtimeSinceStartupAsDouble - sliceStarted < 0.002)
            {
                return false;
            }
            sliceStarted = Time.realtimeSinceStartupAsDouble;
            sliceOperations = 0;
            return true;
        }

        /// <summary>
        /// Creates a render-loop camera for small, hidden warmup draws.
        /// </summary>
        private void EnsureWarmupCamera()
        {
            if (warmupCamera != null)
            {
                return;
            }
            warmupTexture = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32);
            warmupTexture.Create();
            warmupCamera = new GameObject("Avatar Warmup Camera").AddComponent<Camera>();
            warmupCamera.transform.SetParent(stage.transform, false);
            warmupCamera.scene = previewScene;
            warmupCamera.enabled = false;
            warmupCamera.allowHDR = false;
            warmupCamera.allowMSAA = false;
            warmupCamera.clearFlags = CameraClearFlags.SolidColor;
            warmupCamera.backgroundColor = Color.clear;
            warmupCamera.transform.localRotation = Quaternion.Euler(0, 180, 0);
            warmupCamera.nearClipPlane = 0.05f;
            warmupCamera.farClipPlane = 15;
            warmupCamera.cullingMask = previewCamera.cullingMask;
            warmupCamera.targetTexture = warmupTexture;
            RenderPipelineManager.endCameraRendering += WarmupRendered;
        }

        /// <summary>Records submission without synchronously waiting for the render thread.</summary>
        /// <param name="context">The pipeline context performing the draw.</param>
        /// <param name="camera">The camera that has completed render submission.</param>
        private void WarmupRendered(ScriptableRenderContext context, Camera camera)
        {
            if (camera == warmupCamera)
            {
                warmupRenderedFrame = Time.frameCount;
            }
        }

        /// <summary>
        /// Evicts the oldest hidden visual while retaining the current avatar.
        /// </summary>
        private void TrimPreparedAvatars()
        {
            while (preparedAvatars.Count > 3)
            {
                KeyValuePair<string, PreparedAvatar> oldest = preparedAvatars
                    .Where(pair => pair.Value != currentAvatar && pair.Value != pendingAvatar)
                    .OrderBy(pair => pair.Value.LastUsed).First();
                ReleaseAvatar(oldest.Value);
                preparedAvatars.Remove(oldest.Key);
            }
        }

        /// <summary>
        /// Releases incomplete work after a request becomes obsolete or the menu is destroyed.
        /// </summary>
        private void AbandonPreparation()
        {
            if (warmupCamera != null)
            {
                warmupCamera.enabled = false;
            }
            if (buildingAvatar != null)
            {
                ReleaseAvatar(buildingAvatar);
                buildingAvatar = null;
            }
        }

        /// <summary>Releases the preview objects when the menu hands control to the game.</summary>
        internal void ReleaseCachedAvatars()
        {
            preparationVersion++;
            ClearAvatar();
            ReleasePreparedAvatars();
        }

        /// <summary>
        /// Releases all cached visuals and warmup resources owned by the viewer.
        /// </summary>
        private void ReleasePreparedAvatars()
        {
            AbandonPreparation();
            foreach (PreparedAvatar avatar in preparedAvatars.Values)
            {
                ReleaseAvatar(avatar);
            }
            preparedAvatars.Clear();
            RenderPipelineManager.endCameraRendering -= WarmupRendered;
            warmupRenderedFrame = -1;
            if (warmupCamera != null)
            {
                Destroyer.Destroy(warmupCamera.gameObject);
                warmupCamera = null;
            }
            if (warmupTexture != null)
            {
                warmupTexture.Release();
                Destroyer.Destroy(warmupTexture);
                warmupTexture = null;
            }
        }

        /// <summary>Releases an owned visual and its idle graph.</summary>
        /// <param name="avatar">The entry whose owned native objects are released.</param>
        private static void ReleaseAvatar(PreparedAvatar avatar)
        {
            if (avatar.Graph.IsValid())
            {
                avatar.Graph.Destroy();
            }
            if (avatar.Root != null)
            {
                avatar.Root.SetActive(false);
                Destroyer.Destroy((UnityEngine.Object)avatar.Root);
            }
        }
    }
}
