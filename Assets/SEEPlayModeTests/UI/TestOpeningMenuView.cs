using Michsky.MUIP;
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityEngine.Video;
using SEE.Audio;
using SEE.Controls.KeyActions;
using SEE.UserSettings;
using SEE.Utils.Paths;

/// <summary>
/// User interface components and their tests.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Exercises the actual MUIP controls without starting a network connection or saving user settings.
    /// </summary>
    internal class TestOpeningMenuView
    {
        /// <summary>
        /// The isolated settings object owned by the fixture.
        /// </summary>
        private GameObject settingsObject;

        /// <summary>
        /// The transport configuration used when saving isolated settings, without opening a connection.
        /// </summary>
        private GameObject networkObject;

        /// <summary>
        /// The menu object owned by the fixture.
        /// </summary>
        private GameObject menuObject;

        /// <summary>The active scene camera present in SEEStart, independent of the model viewer.</summary>
        private GameObject menuCamera;

        /// <summary>
        /// The settings edited only in memory by the fixture.
        /// </summary>
        private UserSetting settings;

        /// <summary>
        /// The view under test.
        /// </summary>
        private OpeningMenuView menu;

        /// <summary>
        /// The number of startup callbacks received by the fixture.
        /// </summary>
        private int startupRequests;

        /// <summary>
        /// Whether the most recent startup callback requested host mode.
        /// </summary>
        private bool hostRequested;

        /// <summary>The number of cancellation requests received by the fixture.</summary>
        private int cancellationRequests;

        /// <summary>The original binding storage path restored after each test.</summary>
        private string originalBindingStoragePath;

        /// <summary>The isolated directory containing only this test's persisted binding overrides.</summary>
        private string bindingStorageDirectory;

        /// <summary>The action asset overrides restored after each test.</summary>
        private string originalActionOverrides;

        /// <summary>The descriptor paths restored without saving them to the user's settings.</summary>
        private Dictionary<KeyActionDescriptor, string> originalBindingPaths;

        /// <summary>The original lazy-loading state of the binding service.</summary>
        private bool originalBindingsLoaded;

        /// <summary>The original activation state of the SEE action map.</summary>
        private bool originalActionMapEnabled;

        /// <summary>The binding loader flag used to reload isolated test profiles.</summary>
        private static readonly FieldInfo bindingsLoadedField = typeof(KeyBindings)
            .GetField("bindingsLoaded", BindingFlags.Static | BindingFlags.NonPublic);

        /// <summary>
        /// The root transform of the menu's own canvas.
        /// </summary>
        private Transform MenuRoot => menu.GetComponentInChildren<Canvas>(true).transform;

        /// <summary>
        /// Creates isolated settings and a view whose startup callback never starts networking.
        /// </summary>
        /// <returns>An enumerator waiting for control initialization.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            startupRequests = 0;
            hostRequested = true;
            cancellationRequests = 0;
            originalBindingStoragePath = KeyBindings.InputBindingOverridesPath;
            originalBindingsLoaded = (bool)bindingsLoadedField.GetValue(null);
            InputActionAsset actionAsset = Resources.Load<InputActionAsset>("SEEKeyboardActions");
            originalActionMapEnabled = actionAsset.FindActionMap("SEE", true).enabled;
            originalActionOverrides = actionAsset.SaveBindingOverridesAsJson();
            originalBindingPaths = KeyBindings.AllBindings().SelectMany(group => group)
                .ToDictionary(binding => binding.Value, binding => binding.Value.BindingPath);
            bindingStorageDirectory = Path.Combine(Application.temporaryCachePath, $"SEE-menu-bindings-{System.Guid.NewGuid():N}");
            Directory.CreateDirectory(bindingStorageDirectory);
            KeyBindings.InputBindingOverridesPath = Path.Combine(bindingStorageDirectory, "overrides.json");
            bindingsLoadedField.SetValue(null, false);
            networkObject = new("NetworkManager");
            NetworkManager network = networkObject.AddComponent<NetworkManager>();
            network.NetworkConfig = new NetworkConfig { NetworkTransport = networkObject.AddComponent<UnityTransport>() };
            settingsObject = new("Opening menu test settings");
            settingsObject.SetActive(false);
            settings = settingsObject.AddComponent<UserSetting>();
            settings.enabled = false;
            settings.ConfigPath = new DataPath(Path.Combine(Application.temporaryCachePath, $"SEE-opening-menu-{System.Guid.NewGuid()}.cfg"));
            settingsObject.SetActive(true);
            // SEEStart already renders a camera before avatar loading. Match that environment so
            // frame measurements do not charge first-ever URP initialization to a character load.
            menuCamera = new("Opening menu scene camera", typeof(Camera));
            menuCamera.GetComponent<Camera>().clearFlags = CameraClearFlags.SolidColor;
            menuObject = new("Opening menu test");
            menu = menuObject.AddComponent<OpeningMenuView>();
            menu.Initialize(settings, PlayerInputType.TouchGamepadPlayer, new OpeningMenuConnection(), host =>
            {
                startupRequests++;
                hostRequested = host;
            }, onCancel: () =>
            {
                cancellationRequests++;
                menu.ShowConnection();
            });
            yield return WaitForMenuReady();
        }

        /// <summary>Checks that the controls become interactive after initialization.</summary>
        /// <returns>An enumerator waiting for the menu to become interactive.</returns>
        private IEnumerator WaitForMenuReady()
        {
            float deadline = Time.realtimeSinceStartup + 40;
            while (!menu.IsReady && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(menu.IsReady, Is.True, "The opening menu did not initialize.");
        }

        /// <summary>
        /// Releases the view before removing its isolated settings.
        /// </summary>
        /// <returns>An enumerator waiting for deferred object destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            try
            {
                Object.Destroy(menuObject);
                Object.Destroy(menuCamera);
                yield return null;
                if (settings != null)
                {
                    File.Delete(settings.ConfigPath.Path);
                }
                Object.Destroy(settingsObject);
                Object.Destroy(networkObject);
                yield return null;
            }
            finally
            {
                InputActionAsset actionAsset = Resources.Load<InputActionAsset>("SEEKeyboardActions");
                actionAsset.LoadBindingOverridesFromJson(originalActionOverrides);
                InputActionMap actionMap = actionAsset.FindActionMap("SEE", true);
                if (originalActionMapEnabled)
                {
                    actionMap.Enable();
                }
                else
                {
                    actionMap.Disable();
                }
                foreach (var binding in originalBindingPaths)
                {
                    binding.Key.BindingPath = binding.Value;
                }
                bindingsLoadedField.SetValue(null, originalBindingsLoaded);
                KeyBindings.InputBindingOverridesPath = originalBindingStoragePath;
                if (Directory.Exists(bindingStorageDirectory))
                {
                    Directory.Delete(bindingStorageDirectory, true);
                }
            }
        }

        /// <summary>
        /// Starts on the home screen with real MUIP buttons and exactly one EventSystem.
        /// </summary>
        [Test]
        public void StartsAtHomeWithModernUI()
        {
            Assert.That(MenuRoot.Find("Home").gameObject.activeSelf, Is.True);
            Assert.That(MenuRoot.Find("Connection").gameObject.activeSelf, Is.False);
            Assert.That(MenuRoot.Find("Home/Sidebar/HostButton").GetComponentInChildren<ButtonManager>(), Is.Not.Null);
            Assert.That(Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None), Has.Length.EqualTo(1));
        }

#if UNITY_EDITOR
        /// <summary>Checks actual canvas geometry while resizing the Game view through common desktop formats.</summary>
        /// <returns>An enumerator waiting for resolution changes and UI layout.</returns>
        [UnityTest, Category("SkipOnCI")]
        public IEnumerator LayoutFitsDifferentScreenResolutions()
        {
            // Screen.SetResolution does not resize the Editor's Game view, so use its size selector.
            System.Type viewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            UnityEditor.EditorWindow view = UnityEditor.EditorWindow.GetWindow(viewType);
            PropertyInfo selected = viewType.GetProperty("selectedSizeIndex");
            MethodInfo select = viewType.GetMethod("SizeSelectionCallback");
            int previous = (int)selected.GetValue(view);
            System.Type sizesType = viewType.Assembly.GetType("UnityEditor.GameViewSizes");
            object sizes = typeof(UnityEditor.ScriptableSingleton<>).MakeGenericType(sizesType)
                .GetProperty("instance").GetValue(null);
            object group = sizesType.GetProperty("currentGroup").GetValue(sizes);
            System.Type sizeType = viewType.Assembly.GetType("UnityEditor.GameViewSize");
            object fixedResolution = System.Enum.Parse(viewType.Assembly.GetType("UnityEditor.GameViewSizeType"), "FixedResolution");
            int temporaryIndex = (int)group.GetType().GetMethod("GetTotalCount").Invoke(group, null);
            Vector2Int[] resolutions =
            {
                new(1280, 720), new(1920, 1080), new(2560, 1440), new(3840, 2160),
                new(1024, 768), new(1920, 1200), new(3440, 1440), new(5120, 1440)
            };
            foreach (Vector2Int resolution in resolutions)
            {
                TestContext.WriteLine($"Checking {resolution.x} x {resolution.y}");
                object size = System.Activator.CreateInstance(sizeType,
                    fixedResolution, resolution.x, resolution.y, "SEE layout test");
                group.GetType().GetMethod("AddCustomSize").Invoke(group, new[] { size });
                try
                {
                    select.Invoke(view, new object[] { temporaryIndex, null });
                    view.Repaint();
                    for (int frame = 0; frame < 60 && new Vector2Int(Screen.width, Screen.height) != resolution; frame++)
                    {
                        yield return null;
                    }
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(resolution));
                    yield return null;

                    AssertVisibleControlsFit();
                    Click("Home/Sidebar/HostButton");
                    yield return null;
                    AssertVisibleControlsFit();
                    Click("Connection/Panel/JoinButton");
                    yield return null;
                    AssertVisibleControlsFit();
                    Click("Connection/<BackButton");
                    Click("Home/Sidebar/CharacterButton");
                    yield return null;
                    AssertVisibleControlsFit();
                    Click("Character/<BackButton");
                    Click("Home/Sidebar/SettingsButton");
                    foreach (string tab in new[] { "AudioButton", "VideoButton", "KeybindingsButton" })
                    {
                        Click("Settings/Panel/" + tab);
                        yield return null;
                        AssertVisibleControlsFit();
                    }
                    Click("Settings/<BackButton");
                }
                finally
                {
                    select.Invoke(view, new object[] { previous, null });
                    group.GetType().GetMethod("RemoveCustomSize").Invoke(group, new object[] { temporaryIndex });
                    view.Repaint();
                }
            }
        }

        /// <summary>Checks screen containment, horizontal scroll clipping and overlap of visible controls.</summary>
        private void AssertVisibleControlsFit()
        {
            Canvas.ForceUpdateCanvases();
            Rect screen = new(0, 0, Screen.width, Screen.height);
            List<(RectTransform Control, Rect Bounds)> visible = new();
            IEnumerable<RectTransform> controls = MenuRoot.GetComponentsInChildren<Selectable>()
                .Select(control => (RectTransform)control.transform)
                .Concat(MenuRoot.GetComponentsInChildren<CustomDropdown>().Select(control => (RectTransform)control.transform))
                .Distinct();
            foreach (RectTransform control in controls)
            {
                if (control.GetComponentsInParent<CanvasGroup>().Any(group => group.alpha <= 0.01f))
                {
                    continue;
                }
                Vector3[] corners = new Vector3[4];
                control.GetWorldCorners(corners);
                Rect rect = Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
                foreach (RectMask2D mask in control.GetComponentsInParent<RectMask2D>())
                {
                    mask.rectTransform.GetWorldCorners(corners);
                    Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(corners[0].x - 1), control.name + " clips on the left");
                    Assert.That(rect.xMax, Is.LessThanOrEqualTo(corners[2].x + 1), control.name + " clips on the right");
                    rect.yMin = Mathf.Max(rect.yMin, corners[0].y);
                    rect.yMax = Mathf.Min(rect.yMax, corners[2].y);
                }
                if (rect.height <= 0 || rect.width <= 0)
                {
                    continue;
                }
                Assert.That(rect.xMin, Is.GreaterThanOrEqualTo(screen.xMin - 1), control.name);
                Assert.That(rect.xMax, Is.LessThanOrEqualTo(screen.xMax + 1), control.name);
                Assert.That(rect.yMin, Is.GreaterThanOrEqualTo(screen.yMin - 1), control.name);
                Assert.That(rect.yMax, Is.LessThanOrEqualTo(screen.yMax + 1), control.name);
                foreach ((RectTransform other, Rect otherRect) in visible)
                {
                    if (!control.IsChildOf(other) && !other.IsChildOf(control))
                    {
                        float width = Mathf.Min(rect.xMax, otherRect.xMax) - Mathf.Max(rect.xMin, otherRect.xMin);
                        float height = Mathf.Min(rect.yMax, otherRect.yMax) - Mathf.Max(rect.yMin, otherRect.yMin);
                        Assert.That(width <= 1 || height <= 1, Is.True, $"{control.name} overlaps {other.name}");
                    }
                }
                visible.Add((control, rect));
            }
            Assert.That(visible, Is.Not.Empty);
        }
#endif

        /// <summary>Exposes Host and Join before any character has been prepared.</summary>
        [Test]
        public void HomeIsInteractiveBeforeAvatarPreparation()
        {
            RecreateMenu();
            Assert.That(menu.IsReady, Is.True);
            Assert.That(MenuRoot.Find("Home").gameObject.activeInHierarchy, Is.True);
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            Assert.That(preview.HasPreparedAvatar(SEE.Game.Worlds.PlayerSpawner.Prefabs[0]), Is.False);
            Click("Home/Sidebar/HostButton");
            Assert.That(MenuRoot.Find("Connection").gameObject.activeInHierarchy, Is.True);
        }

        /// <summary>Starts keyboard navigation on Home and keeps focus inside the submitted page.</summary>
        /// <returns>An enumerator waiting for the UI input module to activate.</returns>
        [UnityTest]
        public IEnumerator KeyboardSubmitEntersHostWithASelectedControl()
        {
            yield return null;
            InputSystemUIInputModule module = EventSystem.current.currentInputModule as InputSystemUIInputModule;
            Assert.That(module, Is.Not.Null);
            InputAction submit = module.submit?.action;
            Assert.That(submit, Is.Not.Null, "The UI module needs a Submit action.");
            Assert.That(submit.enabled, Is.True);
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            Assert.That(selected, Is.Not.Null);
            Assert.That(selected.GetComponent<ButtonManager>().buttonText, Is.EqualTo("Host"));
            Assert.That(ExecuteEvents.Execute(selected, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler), Is.True);
            GameObject connectionSelection = EventSystem.current.currentSelectedGameObject;
            Assert.That(connectionSelection, Is.Not.Null);
            Assert.That(connectionSelection.transform.IsChildOf(MenuRoot.Find("Connection")), Is.True);
        }

        /// <summary>
        /// Makes the unavailable telemetry selector visibly dim and non-interactive.
        /// </summary>
        [Test]
        public void DisabledTelemetryIsVisiblyUnavailable()
        {
            Click("Home/Sidebar/JoinButton");
            CustomDropdown dropdown = MenuRoot.Find("Connection/Panel/TelemetryModeDropdown").GetComponentInChildren<CustomDropdown>(true);
            CanvasGroup visual = dropdown.GetComponent<CanvasGroup>();
            Assert.That(dropdown.isInteractable, Is.False);
            Assert.That(visual, Is.Not.Null);
            Assert.That(visual.alpha, Is.LessThanOrEqualTo(0.45f));
            Assert.That(visual.blocksRaycasts, Is.False);
        }

        /// <summary>
        /// Sizes a short option list to its content instead of leaving a large empty panel.
        /// </summary>
        [Test]
        public void ShortDropdownFitsItsOptions()
        {
            CustomDropdown dropdown = MenuRoot.Find("Connection/Panel/TelemetryModeDropdown").GetComponentInChildren<CustomDropdown>(true);
            Assert.That(dropdown.panelSize, Is.InRange(90, 150));
        }

        /// <summary>
        /// Keeps the three connection actions aligned at the same visual size.
        /// </summary>
        [Test]
        public void FooterActionsHaveEqualHeightAndFontSize()
        {
            ButtonManager back = MenuRoot.Find("Connection/<BackButton").GetComponentInChildren<ButtonManager>(true);
            ButtonManager save = MenuRoot.Find("Connection/SaveconfigurationButton").GetComponentInChildren<ButtonManager>(true);
            ButtonManager start = MenuRoot.Find("Connection/StarthostingButton").GetComponentInChildren<ButtonManager>(true);
            Assert.That(((RectTransform)back.transform).rect.height, Is.EqualTo(((RectTransform)save.transform).rect.height).Within(0.1f));
            Assert.That(((RectTransform)back.transform).rect.height, Is.EqualTo(((RectTransform)start.transform).rect.height).Within(0.1f));
            Assert.That(back.textSize, Is.EqualTo(save.textSize));
            Assert.That(back.textSize, Is.EqualTo(start.textSize));
            back.normalText.ForceMeshUpdate(true, true);
            Assert.That(back.normalText.GetParsedText(), Does.StartWith("‹"));
        }

        /// <summary>
        /// Provides visible animated feedback before the first avatar is ready.
        /// </summary>
        /// <returns>An enumerator waiting for asynchronous avatar loading.</returns>
        [UnityTest]
        public IEnumerator CharacterLoadingIndicatorCoversPendingRequest()
        {
            Click("Home/Sidebar/CharacterButton");
            Transform spinner = MenuRoot.Find("Character/Panel/PreviewLoading/LoadingIndicator");
            Assert.That(spinner, Is.Not.Null);
            Assert.That(spinner.gameObject.activeInHierarchy, Is.True);
            Canvas.ForceUpdateCanvases();
            OpeningMenuLoadingIndicator graphic = spinner.GetComponent<OpeningMenuLoadingIndicator>();
            Mesh mesh = graphic.canvasRenderer.GetMesh();
            Assert.That(mesh, Is.Not.Null);
            Assert.That(mesh.vertexCount, Is.GreaterThan(0), "The loading arc must submit visible geometry to the canvas.");
            yield return WaitForCharacter();
            Assert.That(spinner.gameObject.activeInHierarchy, Is.False);
        }

        /// <summary>
        /// Never draws Unity's untextured white fallback while the first avatar loads.
        /// </summary>
        /// <returns>An enumerator waiting for asynchronous loading.</returns>
        [UnityTest]
        public IEnumerator PendingCharacterDoesNotDrawAnUntexturedSurface()
        {
            Click("Home/Sidebar/CharacterButton");
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Assert.That(image.texture != null || !image.enabled, Is.True);
            yield return WaitForCharacter();
            Assert.That(image.enabled, Is.True);
        }

        /// <summary>
        /// Keeps the loading arc centered as it rotates.
        /// </summary>
        [Test]
        public void LoadingArcRotatesAroundItsCenter()
        {
            RectTransform spinner = (RectTransform)MenuRoot.Find("Character/Panel/PreviewLoading/LoadingIndicator");
            Vector3 center = spinner.TransformPoint(spinner.rect.center);
            spinner.localRotation = Quaternion.Euler(0, 0, 90);
            Assert.That(Vector3.Distance(center, spinner.TransformPoint(spinner.rect.center)), Is.LessThan(0.1f));
        }

        /// <summary>
        /// Waits until a visible avatar is ready, failing instead of silently timing out.
        /// </summary>
        /// <returns>An enumerator waiting for the preview load.</returns>
        private IEnumerator WaitForCharacter()
        {
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Transform spinner = MenuRoot.Find("Character/Panel/PreviewLoading/LoadingIndicator");
            float deadline = Time.realtimeSinceStartup + 20;
            while ((image.texture == null || menu.HasPendingAvatarSelection) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(image.texture, Is.Not.Null, "The selected avatar never became ready.");
            Assert.That(menu.HasPendingAvatarSelection, Is.False, "The selected avatar or its switch animation timed out.");
            Assert.That(spinner == null || !spinner.gameObject.activeSelf, Is.True, "The avatar load timed out.");
            yield return null;
        }

        /// <summary>
        /// Decodes and loops the actual city film, and pauses it while the menu is hidden.
        /// </summary>
        /// <returns>An enumerator waiting for decoded video frames.</returns>
        [UnityTest]
        public IEnumerator CityVideoLoopsAndRendersFrames()
        {
            VideoPlayer player = MenuRoot.Find("Backdrop/Image").GetComponent<VideoPlayer>();
            RawImage image = player.GetComponent<RawImage>();
            Assert.That(image.texture, Is.Not.Null, "A poster must cover video preparation.");
            float deadline = Time.realtimeSinceStartup + 10;
            while (player.frame < 1 && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(player.frame, Is.GreaterThanOrEqualTo(1));
            Assert.That(player.isLooping, Is.True);
            Assert.That(image.texture, Is.TypeOf<RenderTexture>());
            Assert.That(image.texture.width, Is.LessThanOrEqualTo(960));
            long frame = player.frame;
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(player.frame, Is.GreaterThan(frame));
            menu.SetVisible(false);
            yield return null;
            Assert.That(player.isPlaying, Is.False);
            menu.SetVisible(true);
            deadline = Time.realtimeSinceStartup + 10;
            while (!player.isPlaying && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(player.isPlaying, Is.True);
            frame = player.frame;
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(player.frame, Is.GreaterThan(frame));
        }

        /// <summary>
        /// Prepares the saved character on Home before the user opens the character page.
        /// </summary>
        /// <returns>An enumerator waiting for the background preparation.</returns>
        [UnityTest]
        public IEnumerator HomePreparesTheInitialAvatar()
        {
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            string name = SEE.Game.Worlds.PlayerSpawner.Prefabs[(int)settings.Player.AvatarIndex];
            float deadline = Time.realtimeSinceStartup + 20;
            while (!preview.HasPreparedAvatar(name) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(preview.HasPreparedAvatar(name), Is.True);
            Assert.That(MenuRoot.Find("Home").gameObject.activeSelf, Is.True);
            Assert.That(MenuRoot.Find("Character").gameObject.activeSelf, Is.False);
        }

        /// <summary>
        /// Prepares the next avatar without changing the visible selection.
        /// </summary>
        /// <returns>An enumerator waiting for lookahead preparation.</returns>
        [UnityTest]
        public IEnumerator CharacterPreparesTheNextAvatar()
        {
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            string next = SEE.Game.Worlds.PlayerSpawner.Prefabs[1];
            float deadline = Time.realtimeSinceStartup + 20;
            while (!preview.HasPreparedAvatar(next) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(preview.HasPreparedAvatar(next), Is.True);
            Assert.That(preview.IsDisplayingAvatar(SEE.Game.Worlds.PlayerSpawner.Prefabs[0]), Is.True);
            Click("Character/Panel/NextButton");
            Assert.That(MenuRoot.Find("Character/Panel/PreviewLoading/LoadingIndicator").gameObject.activeSelf, Is.False);
            yield return WaitForCharacter();
            Assert.That(preview.IsDisplayingAvatar(next), Is.True);
        }

        /// <summary>Lets Unity pick mip levels for the visible original model.</summary>
        /// <returns>An enumerator waiting for a real preview.</returns>
        [UnityTest]
        public IEnumerator AvatarDoesNotPinFullResolutionMipmaps()
        {
            Assert.That(QualitySettings.streamingMipmapsActive, Is.True);
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == image.texture);
            Texture2D[] textures = camera.transform.root.Find("Turntable").GetComponentsInChildren<Renderer>()
                .SelectMany(renderer => renderer.sharedMaterials)
                .Where(material => material != null)
                .SelectMany(material => material.GetTexturePropertyNames().Select(property => material.GetTexture(property)))
                .OfType<Texture2D>().Where(texture => texture.streamingMipmaps).Distinct().ToArray();
            Assert.That(textures, Is.Not.Empty);
            Assert.That(textures.Select(texture => texture.requestedMipmapLevel), Is.All.LessThan(0));
        }

        /// <summary>Submits avatar warmup through the render loop without a synchronous manual camera draw.</summary>
        /// <returns>An enumerator observing actual warmup camera submissions.</returns>
        [UnityTest]
        public IEnumerator AvatarWarmupDoesNotBlockOnManualCameraRendering()
        {
            bool submitted = false;
            bool manualDraw = false;
            void Rendered(UnityEngine.Rendering.ScriptableRenderContext _, Camera camera)
            {
                if (camera.name != "Avatar Warmup Camera")
                {
                    return;
                }
                submitted = true;
                manualDraw |= !camera.enabled;
            }
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += Rendered;
            try
            {
                Click("Home/Sidebar/CharacterButton");
                yield return WaitForCharacter();
                Assert.That(submitted, Is.True, "Warmup must actually submit the character before showing it.");
                Assert.That(manualDraw, Is.False, "A disabled camera was rendered synchronously from a coroutine.");
            }
            finally
            {
                UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= Rendered;
            }
        }

        /// <summary>
        /// Uses the design's circular thumb while retaining native keyboard volume changes.
        /// </summary>
        [Test]
        public void AudioSliderRetainsKeyboardAndMuteBehavior()
        {
            Click("Home/Sidebar/SettingsButton");
            Slider slider = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/MusicSlider").GetComponentInChildren<Slider>(true);
            Assert.That(slider.handleRect.rect.width, Is.EqualTo(slider.handleRect.rect.height));
            Assert.That(slider.handleRect.gameObject.activeInHierarchy, Is.True);
            Assert.That(slider.fillRect, Is.Null);
            Assert.That(slider.navigation.mode, Is.EqualTo(Navigation.Mode.Automatic));
            slider.value = 0.5f;
            slider.OnMove(new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right });
            Assert.That(slider.value, Is.EqualTo(0.6f).Within(0.001f));
            slider.value = 0;
            Assert.That(settings.Audio.MusicVolume, Is.EqualTo(0.6f).Within(0.001f));
            Assert.That(settings.Audio.MusicMuted, Is.True);
            Slider effects = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/SoundEffectsSlider").GetComponentInChildren<Slider>(true);
            effects.value = 0.4f;
            effects.value = 0;
            Assert.That(settings.Audio.SoundEffectsVolume, Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(settings.Audio.SoundEffectsMuted, Is.True);
        }

        /// <summary>
        /// Disables cached skin updates after leaving Character and restores the selected preview on reentry.
        /// </summary>
        /// <returns>An enumerator waiting for a ready model.</returns>
        [UnityTest]
        public IEnumerator HiddenCharacterDoesNotUpdateCachedSkins()
        {
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Single(value => value.targetTexture == image.texture);
            Transform turntable = camera.transform.root.Find("Turntable");
            Click("Character/<BackButton");
            Assert.That(turntable.gameObject.activeInHierarchy, Is.False);
            Assert.That(turntable.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.gameObject.activeInHierarchy), Is.False);
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            Assert.That(turntable.GetComponentsInChildren<Renderer>(), Is.Not.Empty);
        }

        /// <summary>
        /// Gives a newly requested previous character priority over its speculative next neighbor.
        /// </summary>
        /// <returns>An enumerator observing request preemption and later lookahead recovery.</returns>
        [UnityTest]
        public IEnumerator PreviousSelectionPreemptsSpeculativePreparation()
        {
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            string first = SEE.Game.Worlds.PlayerSpawner.Prefabs[0];
            string previous = SEE.Game.Worlds.PlayerSpawner.Prefabs.Last();
            float deadline = Time.realtimeSinceStartup + 20;
            while (!Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                       .Any(value => value.name == first && value.root.name == "Character Preview Stage")
                   && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(preview.HasPreparedAvatar(first), Is.False);
            Click("Home/Sidebar/CharacterButton");
            Click("Character/Panel/PreviousButton");
            yield return WaitForCharacter();
            Assert.That(preview.IsDisplayingAvatar(previous), Is.True);
            Assert.That(preview.HasPreparedAvatar(first), Is.False);
            deadline = Time.realtimeSinceStartup + 20;
            while (!preview.HasPreparedAvatar(first) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(preview.HasPreparedAvatar(first), Is.True, "Preemption must not blacklist a valid neighbor.");
        }

        /// <summary>
        /// Blurs a one-pixel impulse into a continuous bell without secondary ridges.
        /// </summary>
        [Test]
        public void BackgroundGaussianHasNoSecondaryRidges()
        {
            Shader shader = Resources.Load<Shader>("UI/OpeningMenu/BackdropBlur");
            Material material = new(shader);
            Texture2D source = new(64, 1, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            Color[] pixels = Enumerable.Repeat(Color.black, 64).ToArray();
            pixels[32] = Color.white;
            source.SetPixels(pixels);
            source.Apply();
            RenderTexture target = new(64, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            Texture2D result = new(64, 1, TextureFormat.RGBAFloat, false, true);
            RenderTexture previous = RenderTexture.active;
            try
            {
                material.SetVector("_Direction", Vector2.right);
                Graphics.Blit(source, target, material);
                RenderTexture.active = target;
                result.ReadPixels(new Rect(0, 0, 64, 1), 0, 0);
                result.Apply();
                Color[] response = result.GetPixels();
                for (int offset = 1; offset <= 8; offset++)
                {
                    Assert.That(response[32 + offset].r, Is.LessThanOrEqualTo(response[31 + offset].r + 0.0001f),
                                $"The filter creates a secondary ridge at offset {offset}.");
                }
            }
            finally
            {
                RenderTexture.active = previous;
                target.Release();
                Object.Destroy(target);
                Object.Destroy(result);
                Object.Destroy(source);
                Object.Destroy(material);
            }
        }

        /// <summary>
        /// Sends client mode through the real Join and startup controls.
        /// </summary>
        [Test]
        public void JoinSelectionReachesStartupCallback()
        {
            Click("Home/Sidebar/JoinButton");
            Click("Connection/StarthostingButton");
            Assert.That(startupRequests, Is.EqualTo(1));
            Assert.That(hostRequested, Is.False);
        }

        /// <summary>
        /// Offers a working Cancel action while either startup mode is pending.
        /// </summary>
        /// <param name="hosting">Whether the loading page represents a host.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void LoadingCanBeCancelled(bool hosting)
        {
            menu.ShowLoading(hosting);
            Click("Loading/Panel/CancelButton");
            Assert.That(cancellationRequests, Is.EqualTo(1));
            Assert.That(MenuRoot.Find("Loading").gameObject.activeSelf, Is.False);
            Assert.That(MenuRoot.Find("Connection").gameObject.activeSelf, Is.True);
        }

        /// <summary>
        /// Opens either connection mode directly and still allows switching through its tabs.
        /// </summary>
        /// <param name="hosting">Whether to enter through the Host action.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void HomeActionsPreselectConnectionMode(bool hosting)
        {
            Click(hosting ? "Home/Sidebar/HostButton" : "Home/Sidebar/JoinButton");
            Click("Connection/StarthostingButton");
            Assert.That(hostRequested, Is.EqualTo(hosting));
            Click(hosting ? "Connection/Panel/JoinButton" : "Connection/Panel/HostButton");
            Click("Connection/StarthostingButton");
            Assert.That(hostRequested, Is.EqualTo(!hosting));
        }

        /// <summary>
        /// Keeps the Home highlight on the hovered button after returning from a submenu.
        /// </summary>
        /// <returns>An enumerator waiting for pointer-state animations.</returns>
        [UnityTest]
        public IEnumerator HomeHoverReplacesBackgroundWithBlue()
        {
            Transform sidebar = MenuRoot.Find("Home/Sidebar");
            Image host = sidebar.Find("HostButton").GetComponentInChildren<ButtonManager>().GetComponent<Image>();
            Image settingsButton = sidebar.Find("SettingsButton").GetComponentInChildren<ButtonManager>().GetComponent<Image>();
            Color normal = settingsButton.color;
            PointerEventData pointer = new(EventSystem.current);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(host.color, Is.EqualTo(normal), "The initial keyboard selection must not look hovered.");

            Click("Home/Sidebar/CharacterButton");
            Click("Character/<BackButton");
            ExecuteEvents.Execute(settingsButton.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(settingsButton.color.b, Is.GreaterThan(settingsButton.color.r + 0.3f));
            Assert.That(settingsButton.color.a, Is.GreaterThan(0.9f));
            Assert.That(host.color, Is.EqualTo(normal));
            ExecuteEvents.Execute(settingsButton.gameObject, pointer, ExecuteEvents.pointerExitHandler);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(settingsButton.color, Is.EqualTo(normal));

            AxisEventData move = new(EventSystem.current) { moveDir = MoveDirection.Down, moveVector = Vector2.down };
            ExecuteEvents.Execute(host.gameObject, move, ExecuteEvents.moveHandler);
            Image join = sidebar.Find("JoinButton").GetComponentInChildren<ButtonManager>().GetComponent<Image>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(join.gameObject));
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(join.color.b, Is.GreaterThan(join.color.r + 0.3f));

            ExecuteEvents.Execute(settingsButton.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(join.color, Is.EqualTo(normal));
            Assert.That(settingsButton.color.b, Is.GreaterThan(settingsButton.color.r + 0.3f));

            ExecuteEvents.Execute(settingsButton.gameObject, pointer, ExecuteEvents.pointerExitHandler);
            EventSystem.current.SetSelectedGameObject(host.gameObject, move);
            Assert.That(menu.ShowKeyboardFocus, Is.True);
            EventSystem.current.SetSelectedGameObject(null);
            Assert.That(ExecuteEvents.ExecuteHierarchy(sidebar.gameObject, pointer, ExecuteEvents.pointerDownHandler),
                        Is.Not.Null);
            yield return new WaitForSecondsRealtime(0.2f);
            Assert.That(host.color, Is.EqualTo(normal));
        }

        /// <summary>Keeps the active Host segment and keyboard focus on Join visually distinct.</summary>
        /// <returns>An enumerator waiting for the keyboard focus outline to draw.</returns>
        [UnityTest]
        public IEnumerator ConnectionKeyboardFocusIsVisibleBeforeSubmit()
        {
            Click("Home/Sidebar/HostButton");
            Transform panel = MenuRoot.Find("Connection/Panel");
            ButtonManager join = panel.Find("JoinButton").GetComponentInChildren<ButtonManager>();
            AxisEventData move = new(EventSystem.current) { moveDir = MoveDirection.Right, moveVector = Vector2.right };
            EventSystem.current.SetSelectedGameObject(join.gameObject, move);
            yield return null;
            Graphic outline = join.transform.Find("KeyboardFocus").GetComponent<Graphic>();
            Assert.That(outline.enabled, Is.True);
            Assert.That(join.GetComponent<Image>().color, Is.EqualTo(Color.clear));
            Assert.That(MenuRoot.Find("Connection/StarthostingButton").GetComponentInChildren<ButtonManager>().buttonText,
                        Is.EqualTo("Start hosting"));
            ExecuteEvents.Execute(join.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            yield return null;
            Assert.That(outline.enabled, Is.False);
        }

        /// <summary>Reports a binding save failure visibly and clears the warning after retrying the same key.</summary>
        [Test]
        public void BindingSaveFailureIsVisibleAndRetryable()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            KeyActionDescriptor descriptor = KeyBindings.AllBindings().SelectMany(group => group).First().Value;
            string originalPath = descriptor.BindingPath;
            string path = Enumerable.Range(13, 12).Reverse().Select(key => $"<Keyboard>/f{key}")
                .First(candidate => KeyBindings.AllBindings().SelectMany(group => group)
                    .All(binding => binding.Value.BindingPath != candidate));
            ButtonManager row = MenuRoot.Find("Settings/Panel/Keybindings/Bindings/Viewport/Content")
                .GetComponentsInChildren<ButtonManager>().First();
            TMP_Text warning = MenuRoot.Find("Settings/Panel/BindingSaveWarning").GetComponent<TMP_Text>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo apply = typeof(OpeningMenuView).GetMethod("ApplyBinding", flags);
            FieldInfo descriptorField = typeof(OpeningMenuView).GetField("bindingToRebind", flags);
            FieldInfo buttonField = typeof(OpeningMenuView).GetField("bindingButton", flags);
            string overrides = KeyBindings.InputBindingOverridesPath;
            Assert.That(Directory.Exists(overrides), Is.False);
            try
            {
                Directory.CreateDirectory(overrides);
                descriptorField.SetValue(menu, descriptor);
                buttonField.SetValue(menu, row);
                apply.Invoke(menu, new object[] { path });
                Assert.That(descriptor.BindingPath, Is.EqualTo(path));
                Assert.That(row.buttonText, Is.EqualTo(KeyBindings.BindingDisplayName(path)));
                Assert.That(warning.gameObject.activeInHierarchy, Is.True);
                Assert.That(warning.text, Does.Contain("could not be saved").And.Contain("this session"));
                Assert.That(warning.raycastTarget, Is.False);

                Directory.Delete(overrides);
                descriptorField.SetValue(menu, descriptor);
                buttonField.SetValue(menu, row);
                apply.Invoke(menu, new object[] { path });
                Assert.That(warning.text, Is.Empty);
                Assert.That(File.Exists(overrides), Is.True);
            }
            finally
            {
                if (Directory.Exists(overrides))
                {
                    Directory.Delete(overrides);
                }
                KeyBindings.SetBindingForPath(descriptor, originalPath);
                File.Delete(overrides);
            }
        }

        /// <summary>Cleared bindings survive loading and can be assigned again without colliding with each other.</summary>
        [Test]
        public void ClearBindingsPersistAndCanBeRebound()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            KeyValuePair<KeyAction, KeyActionDescriptor>[] bindings = KeyBindings.AllBindings()
                .SelectMany(group => group).Take(2).ToArray();
            string[] originalPaths = bindings.Select(binding => binding.Value.BindingPath).ToArray();
            InputActionAsset asset = Resources.Load<InputActionAsset>("SEEKeyboardActions");
            string originalOverrides = asset.SaveBindingOverridesAsJson();
            string overrides = KeyBindings.InputBindingOverridesPath;
            FieldInfo loaded = typeof(KeyBindings).GetField("bindingsLoaded", BindingFlags.Static | BindingFlags.NonPublic);
            try
            {
                Transform content = MenuRoot.Find("Settings/Panel/Keybindings/Bindings/Viewport/Content");
                foreach ((KeyAction action, KeyActionDescriptor descriptor) in bindings)
                {
                    Transform section = content.Find(descriptor.Category + "Section");
                    section.Find(action + "ClearButton").GetComponentInChildren<ButtonManager>().onClick.Invoke();
                    Assert.That(section.Find(action + "Button").GetComponentInChildren<ButtonManager>().buttonText,
                                Is.EqualTo("Unbound"));
                }

                // Discard the in-memory overrides so the assertions exercise the saved file.
                asset.RemoveAllBindingOverrides();
                loaded.SetValue(null, false);
                KeyBindings.LoadKeyBindings();
                foreach ((KeyAction action, KeyActionDescriptor descriptor) in bindings)
                {
                    Assert.That(descriptor.BindingPath, Is.Empty);
                    Assert.That(asset.FindAction(action.ToString(), true).bindings[0].effectivePath, Is.Empty);
                }

                string path = Enumerable.Range(13, 12).Select(key => $"<Keyboard>/f{key}")
                    .First(candidate => KeyBindings.AllBindings().SelectMany(group => group)
                        .All(binding => binding.Value.BindingPath != candidate));
                KeyBindings.SetBindingForPath(bindings[0].Value, path);
                Assert.That(asset.FindAction(bindings[0].Key.ToString(), true).bindings[0].effectivePath, Is.EqualTo(path));
                Assert.That(bindings[1].Value.BindingPath, Is.Empty);
            }
            finally
            {
                asset.LoadBindingOverridesFromJson(originalOverrides);
                for (int i = 0; i < bindings.Length; i++)
                {
                    bindings[i].Value.BindingPath = originalPaths[i];
                }
                loaded.SetValue(null, true);
                File.Delete(overrides);
            }
        }

        /// <summary>Reveals keyboard-selected settings and restores focus after cancelling a rebind.</summary>
        /// <returns>An enumerator waiting for layout and deferred focus restoration.</returns>
        [UnityTest]
        public IEnumerator BindingNavigationRevealsAndRestoresTheFocusedRow()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            yield return null;
            Transform bindings = MenuRoot.Find("Settings/Panel/Keybindings/Bindings/Viewport/Content");
            ButtonManager row = bindings.GetComponentsInChildren<ButtonManager>().Last(button => button.buttonText != "×");
            ScrollRect scroll = row.GetComponentInParent<ScrollRect>();
            AxisEventData move = new(EventSystem.current) { moveDir = MoveDirection.Down, moveVector = Vector2.down };
            EventSystem.current.SetSelectedGameObject(row.gameObject, move);
            yield return null;
            yield return null;
            RectTransform rowRect = (RectTransform)row.transform;
            float bottom = scroll.viewport.InverseTransformPoint(rowRect.TransformPoint(rowRect.rect.min)).y;
            float top = scroll.viewport.InverseTransformPoint(rowRect.TransformPoint(rowRect.rect.max)).y;
            Assert.That(bottom, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
            Assert.That(top, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));

            string originalLabel = row.buttonText;
            ExecuteEvents.Execute(row.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
            Assert.That(row.buttonText, Is.EqualTo("Press a key..."));
            KeyBindings.CancelInteractiveRebind();
            yield return null;
            yield return null;
            Assert.That(MenuRoot.Find("Settings").gameObject.activeInHierarchy, Is.True);
            Assert.That(row.buttonText, Is.EqualTo(originalLabel));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(row.gameObject));
        }

        /// <summary>
        /// Cycles backwards and forwards through the registered avatars and applies the player identity.
        /// </summary>
        [Test]
        public void CharacterSelectionWrapsAndAppliesIdentity()
        {
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            Assert.That(MenuRoot.Find("Character").gameObject.activeSelf, Is.True);
            Click("Character/Panel/PreviousButton");
            Assert.That(MenuRoot.Find("Character/Panel/AvatarName").GetComponent<TMP_Text>().text, Is.EqualTo("Susan"));
            Click("Character/Panel/NextButton");
            Assert.That(MenuRoot.Find("Character/Panel/AvatarName").GetComponent<TMP_Text>().text, Is.EqualTo("Caleb"));
            MenuRoot.Find("Character/Panel/PlayerName").GetComponent<TMP_InputField>().text = "  Ada  ";
            Click("Character/<BackButton");
            Assert.That(settings.Player.PlayerName, Is.EqualTo("Ada"));
            Assert.That(settings.Player.AvatarIndex, Is.Zero);
            Assert.That(MenuRoot.Find("Home").gameObject.activeSelf, Is.True);
        }

        /// <summary>
        /// Rejects whitespace names without overwriting the existing player identity.
        /// </summary>
        [Test]
        public void CharacterRejectsBlankName()
        {
            settings.Player.PlayerName = "Existing player";
            Click("Home/Sidebar/CharacterButton");
            MenuRoot.Find("Character/Panel/PlayerName").GetComponent<TMP_InputField>().text = "   ";
            Click("Character/<BackButton");
            Assert.That(settings.Player.PlayerName, Is.EqualTo("Existing player"));
            Assert.That(MenuRoot.Find("Character").gameObject.activeSelf, Is.True);
            Assert.That(MenuRoot.Find("Character/Panel/CharacterError").GetComponent<TMP_Text>().text, Is.Not.Empty);
        }

        /// <summary>Returns Home when a character change cannot be saved to disk.</summary>
        [Test]
        public void CharacterBackWorksWhenSettingsCannotBeWritten()
        {
            DataPath originalPath = settings.ConfigPath;
            try
            {
                settings.ConfigPath = new DataPath(Path.GetDirectoryName(originalPath.Path));
                Click("Home/Sidebar/CharacterButton");
                MenuRoot.Find("Character/Panel/PlayerName").GetComponent<TMP_InputField>().text = "Ada";
                Click("Character/<BackButton");
                Assert.That(MenuRoot.Find("Home").gameObject.activeInHierarchy, Is.True);
                Assert.That(settings.Player.PlayerName, Is.EqualTo("Ada"));
            }
            finally
            {
                settings.ConfigPath = originalPath;
            }
        }

        /// <summary>
        /// Allows Escape to discard an invalid name and avatar draft without trapping the user.
        /// </summary>
        /// <returns>An enumerator waiting for the saved and draft previews.</returns>
        [UnityTest]
        public IEnumerator CharacterEscapeDiscardsInvalidDraft()
        {
            settings.Player.PlayerName = "Existing player";
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            Click("Character/Panel/NextButton");
            yield return WaitForCharacter();
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            IReadOnlyList<string> prefabs = SEE.Game.Worlds.PlayerSpawner.Prefabs;
            Assert.That(preview.IsDisplayingAvatar(prefabs[1]), Is.True);

            MenuRoot.Find("Character/Panel/PlayerName").GetComponent<TMP_InputField>().text = "   ";
            menu.CancelCharacter();
            Assert.That(MenuRoot.Find("Home").gameObject.activeSelf, Is.True);
            Assert.That(settings.Player.PlayerName, Is.EqualTo("Existing player"));
            Assert.That(settings.Player.AvatarIndex, Is.Zero);

            Click("Home/Sidebar/CharacterButton");
            Assert.That(preview.IsDisplayingAvatar(prefabs[0]), Is.True,
                        "Reopening Character must show the saved avatar immediately when its preview is cached.");
        }

        /// <summary>
        /// Keeps the preview free of player scripts and renders only while its page is visible.
        /// </summary>
        /// <returns>An enumerator waiting for rendering and page lifecycle events.</returns>
        [UnityTest]
        public IEnumerator CharacterPreviewHasNoGameplayBehaviours()
        {
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Assert.That(image.texture, Is.Not.Null);
            yield return new WaitForSecondsRealtime(0.2f);
            Color32[] colors = ReadPreviewPixels((RenderTexture)image.texture);
            int[] visibleColumns = Enumerable.Range(0, colors.Length)
                .Where(index => colors[index].a > 30 && (colors[index].r > 15 || colors[index].g > 15 || colors[index].b > 15))
                .Select(index => index % image.texture.width).ToArray();
            Assert.That(visibleColumns, Has.Length.GreaterThan(1000), "The model must actually render into its preview.");
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == image.texture);
            Assert.That(camera.enabled, Is.True);
            Assert.That((visibleColumns.Min() + visibleColumns.Max()) * 0.5f,
                        Is.EqualTo(image.texture.width * 0.5f).Within(image.texture.width * 0.12f), "The visible model must be centered.");
            Assert.That(camera.transform.root.GetComponentsInChildren<MonoBehaviour>(true), Is.Empty);
            Transform turntable = camera.transform.root.Find("Turntable");
            SkinnedMeshRenderer[] previewSkins = turntable.GetComponentsInChildren<SkinnedMeshRenderer>();
            Assert.That(previewSkins, Is.Not.Empty);
            GameObject originalAvatar = Resources.Load<GameObject>("Materials/CC4/Caleb/Prefabs/Caleb");
            SkinnedMeshRenderer[] originalSkins = originalAvatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (SkinnedMeshRenderer skin in previewSkins)
            {
                Assert.That(originalSkins.Any(original => original.sharedMesh == skin.sharedMesh
                    && original.sharedMaterials.SequenceEqual(skin.sharedMaterials)), Is.True,
                    $"The renderer {skin.name} must use the original avatar's mesh and materials.");
            }
            Click("Character/<BackButton");
            yield return null;
            Assert.That(camera.gameObject.activeInHierarchy, Is.False);
        }

        /// <summary>
        /// Smoothly rotates and zooms the model through the preview's actual pointer handlers.
        /// </summary>
        /// <returns>An enumerator waiting for the interpolated transforms.</returns>
        [UnityTest]
        public IEnumerator CharacterPreviewRespondsToDragAndScroll()
        {
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            GameObject preview = MenuRoot.Find("Character/Panel/Preview").gameObject;
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == preview.GetComponent<RawImage>().texture);
            Transform turntable = camera.transform.root.Find("Turntable");
            Quaternion rotation = turntable.localRotation;
            float distance = camera.transform.localPosition.magnitude;
            PointerEventData pointer = new(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                delta = new Vector2(180, 0),
                scrollDelta = new Vector2(0, 3)
            };
            ExecuteEvents.Execute(preview, pointer, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(preview, pointer, ExecuteEvents.scrollHandler);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(Quaternion.Angle(rotation, turntable.localRotation), Is.GreaterThan(10));
            Assert.That(camera.transform.localPosition.magnitude, Is.LessThan(distance));
            for (int i = 0; i < 50; i++)
            {
                ExecuteEvents.Execute(preview, pointer, ExecuteEvents.scrollHandler);
            }
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(camera.transform.localPosition.magnitude, Is.GreaterThan(distance * 0.1f));
        }

        /// <summary>
        /// Keeps the complete text cursor inside the input viewport and aligned with its glyphs.
        /// </summary>
        /// <returns>An enumerator waiting for TMP's actual caret geometry.</returns>
        [UnityTest]
        public IEnumerator InputCaretMatchesTextLine()
        {
            Click("Home/Sidebar/JoinButton");
            TMP_InputField input = MenuRoot.Find("Connection/Panel/Port").GetComponent<TMP_InputField>();
            input.caretBlinkRate = 0;
            EventSystem.current.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
            yield return null;
            input.caretPosition = 2;
            input.ForceLabelUpdate();
            Canvas.ForceUpdateCanvases();
            input.Rebuild(CanvasUpdate.LatePreRender);
            TMP_SelectionCaret caret = input.textViewport.GetComponentInChildren<TMP_SelectionCaret>();
            Assert.That(caret, Is.Not.Null);
            Mesh mesh = caret.GetComponent<CanvasRenderer>().GetMesh();
            Assert.That(mesh.vertexCount, Is.GreaterThanOrEqualTo(4));
            Vector3[] vertices = mesh.vertices.Select(vertex => input.textViewport.InverseTransformPoint(caret.transform.TransformPoint(vertex))).ToArray();
            Assert.That(vertices.Max(vertex => vertex.y), Is.LessThanOrEqualTo(input.textViewport.rect.yMax));
            Assert.That(vertices.Min(vertex => vertex.y), Is.GreaterThanOrEqualTo(input.textViewport.rect.yMin));
            TMP_CharacterInfo glyph = input.textComponent.textInfo.characterInfo[1];
            float glyphBottom = input.textViewport.InverseTransformPoint(input.textComponent.transform.TransformPoint(new Vector3(0, glyph.descender, 0))).y;
            Assert.That(vertices.Min(vertex => vertex.y), Is.EqualTo(glyphBottom).Within(1));
        }

        /// <summary>
        /// Zooms into the face under the pointer and allows the enlarged character to be panned.
        /// </summary>
        /// <returns>An enumerator waiting for smooth zoom and pan.</returns>
        [UnityTest]
        public IEnumerator CharacterZoomFollowsPointerAndCanPan()
        {
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Single(candidate => candidate.targetTexture == image.texture);
            Transform head = camera.transform.root.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Head);
            Vector3 before = camera.WorldToViewportPoint(head.position);
            Rect rect = image.rectTransform.rect;
            Vector3 local = new(rect.xMin + before.x * rect.width, rect.yMin + before.y * rect.height, 0);
            PointerEventData pointer = new(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, image.rectTransform.TransformPoint(local)),
                scrollDelta = new Vector2(0, 8)
            };
            float distance = camera.transform.localPosition.z;
            ExecuteEvents.Execute(image.gameObject, pointer, ExecuteEvents.scrollHandler);
            yield return new WaitForSecondsRealtime(0.7f);
            Assert.That(camera.transform.localPosition.z, Is.LessThan(distance * 0.35f));
            Vector3 after = camera.WorldToViewportPoint(head.position);
            Assert.That(Vector2.Distance(before, after), Is.LessThan(0.09f), "The face under the pointer must stay in the same part of the preview.");
            Vector3 position = camera.transform.localPosition;
            pointer.button = PointerEventData.InputButton.Middle;
            pointer.delta = new Vector2(120, 80);
            ExecuteEvents.Execute(image.gameObject, pointer, ExecuteEvents.dragHandler);
            yield return new WaitForSecondsRealtime(0.4f);
            Assert.That(Vector2.Distance(position, camera.transform.localPosition), Is.GreaterThan(0.05f));
        }

        /// <summary>
        /// Keeps the end of a long editable value and its cursor visible instead of ellipsizing it.
        /// </summary>
        /// <returns>An enumerator waiting for text generation and horizontal caret scrolling.</returns>
        [UnityTest]
        public IEnumerator LongInputKeepsEndAndCaretVisible()
        {
            Click("Home/Sidebar/JoinButton");
            TMP_InputField input = MenuRoot.Find("Connection/Panel/BackendAPI").GetComponent<TMP_InputField>();
            input.text = "https://example.org/" + new string('n', 100);
            input.caretBlinkRate = 0;
            input.ActivateInputField();
            yield return null;
            input.caretPosition = input.text.Length;
            input.ForceLabelUpdate();
            yield return null;
            Canvas.ForceUpdateCanvases();
            input.Rebuild(CanvasUpdate.LatePreRender);
            TMP_CharacterInfo last = input.textComponent.textInfo.characterInfo[input.text.Length - 1];
            Assert.That(last.isVisible, Is.True, "Editing must retain the final glyph instead of replacing it with an ellipsis.");
            TMP_SelectionCaret caret = input.textViewport.GetComponentInChildren<TMP_SelectionCaret>();
            Vector3[] vertices = caret.GetComponent<CanvasRenderer>().GetMesh().vertices
                .Select(vertex => input.textViewport.InverseTransformPoint(caret.transform.TransformPoint(vertex))).ToArray();
            Assert.That(vertices, Has.Length.GreaterThanOrEqualTo(4));
            Assert.That(vertices.Min(vertex => vertex.x), Is.GreaterThanOrEqualTo(input.textViewport.rect.xMin));
            Assert.That(vertices.Max(vertex => vertex.x), Is.LessThanOrEqualTo(input.textViewport.rect.xMax + 0.01f));
        }

        /// <summary>
        /// Returns to centered full-body framing at the maximum zoom-out distance.
        /// </summary>
        /// <returns>An enumerator waiting for both camera movements.</returns>
        [UnityTest]
        public IEnumerator CharacterZoomOutEndsAtCenteredFullBody()
        {
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Single(candidate => candidate.targetTexture == image.texture);
            Vector3 before = camera.WorldToViewportPoint(camera.transform.root.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Head).position);
            Rect rect = image.rectTransform.rect;
            Vector3 local = new(rect.xMin + before.x * rect.width, rect.yMin + before.y * rect.height, 0);
            PointerEventData pointer = new(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, image.rectTransform.TransformPoint(local)),
                scrollDelta = new Vector2(0, -3)
            };
            ExecuteEvents.Execute(image.gameObject, pointer, ExecuteEvents.scrollHandler);
            yield return new WaitForSecondsRealtime(0.7f);
            Transform head = camera.transform.root.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Head);
            Vector3 headInView = camera.WorldToViewportPoint(head.position);
            Assert.That(headInView.x, Is.EqualTo(0.5f).Within(0.15f));
            Assert.That(headInView.y, Is.InRange(0.5f, 1f));
            OpeningMenuCharacterPreview preview = image.GetComponent<OpeningMenuCharacterPreview>();
            BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.That((float)typeof(OpeningMenuCharacterPreview).GetField("targetZoom", flags).GetValue(preview), Is.EqualTo(1f));
            Assert.That((Vector3)typeof(OpeningMenuCharacterPreview).GetField("targetFocus", flags).GetValue(preview), Is.EqualTo(Vector3.zero));
        }

        /// <summary>
        /// Centers every registered avatar independently of its authored skin bounds and the previous selection.
        /// </summary>
        /// <returns>An enumerator waiting for each rendered character.</returns>
        [UnityTest]
        public IEnumerator EveryCharacterIsCentered()
        {
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Single(candidate => candidate.targetTexture == image.texture);
            Transform turntable = camera.transform.root.Find("Turntable");
            foreach (string name in SEE.Game.Worlds.PlayerSpawner.Prefabs)
            {
                yield return WaitForCharacter();
                Transform[] active = turntable.Cast<Transform>().Where(child => child.gameObject.activeSelf).ToArray();
                Assert.That(active, Has.Length.EqualTo(1), name);
                Assert.That(active[0].name, Is.EqualTo(name));
                Assert.That(image.color.a, Is.EqualTo(1).Within(0.01f), name);
                Color32[] colors = ReadPreviewPixels((RenderTexture)image.texture);
                int width = image.texture.width;
                int height = image.texture.height;
                Assert.That(colors[0].a, Is.LessThanOrEqualTo(64), "The preview background must be transparent.");
                int[] visible = Enumerable.Range(0, colors.Length).Where(index => colors[index].a > 64).ToArray();
                Assert.That(visible, Is.Not.Empty, name);
                float centerX = (visible.Min(index => index % width) + visible.Max(index => index % width)) * 0.5f;
                float centerY = (visible.Min(index => index / width) + visible.Max(index => index / width)) * 0.5f;
                // Alpha edges have one pixel of rasterization uncertainty.
                Assert.That(centerX, Is.EqualTo(width * 0.5f).Within(width * 0.02f + 1), name);
                Assert.That(centerY, Is.EqualTo(height * 0.5f).Within(height * 0.03f + 1), name);
                Click("Character/Panel/NextButton");
            }
        }

        /// <summary>
        /// Coalesces rapid selection changes, animates the result and releases the previous render models.
        /// </summary>
        /// <returns>An enumerator waiting for model transitions and deferred destruction.</returns>
        [UnityTest]
        public IEnumerator CharacterSwitchSettlesOnLatestModel()
        {
            settings.Player.AvatarIndex = 0;
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            Click("Character/Panel/NextButton");
            Click("Character/Panel/NextButton");
            Click("Character/Panel/NextButton");
            RawImage image = MenuRoot.Find("Character/Panel/Preview").GetComponent<RawImage>();
            Assert.That(MenuRoot.Find("Character/Panel/PreviewLoading/LoadingIndicator").gameObject.activeSelf, Is.True);
            yield return WaitForCharacter();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == image.texture);
            Transform turntable = camera.transform.root.Find("Turntable");
            Assert.That(turntable.Cast<Transform>().Count(child => child.gameObject.activeSelf), Is.EqualTo(1));
            Assert.That(turntable.childCount, Is.LessThanOrEqualTo(3));
            Assert.That(turntable.Cast<Transform>().Single(child => child.gameObject.activeSelf).name, Is.EqualTo("Eddy"));
            Assert.That(image.color.a, Is.EqualTo(1).Within(0.01f));
            Animator animator = turntable.GetComponentInChildren<Animator>();
            Assert.That(animator, Is.Not.Null);
            Transform[] bones = Enumerable.Range(0, (int)HumanBodyBones.LastBone)
                .Select(index => animator.GetBoneTransform((HumanBodyBones)index)).Where(bone => bone != null).ToArray();
            Quaternion[] rotations = bones.Select(bone => bone.localRotation).ToArray();
            float movement = 0;
            for (int sample = 0; sample < 8; sample++)
            {
                yield return new WaitForSecondsRealtime(0.15f);
                movement = Mathf.Max(movement, bones.Select((bone, index) => Quaternion.Angle(rotations[index], bone.localRotation)).Max());
            }
            Assert.That(movement, Is.GreaterThan(0.02f), "The idle clip must move the skeleton.");
        }

        /// <summary>Never presents a queued cached model after a newer cold selection supersedes it.</summary>
        /// <returns>An enumerator checking the visible model throughout the interrupted transition.</returns>
        [UnityTest]
        public IEnumerator ANewSelectionCancelsTheQueuedModel()
        {
            Click("Home/Sidebar/CharacterButton");
            yield return WaitForCharacter();
            OpeningMenuCharacterPreview preview = MenuRoot.Find("Character/Panel/Preview").GetComponent<OpeningMenuCharacterPreview>();
            string cached = SEE.Game.Worlds.PlayerSpawner.Prefabs[1];
            string latest = SEE.Game.Worlds.PlayerSpawner.Prefabs[2];
            float deadline = Time.realtimeSinceStartup + 20;
            while (!preview.HasPreparedAvatar(cached) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.That(preview.HasPreparedAvatar(cached), Is.True);
            Assert.That(preview.HasPreparedAvatar(latest), Is.False);
            RawImage image = preview.GetComponent<RawImage>();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == image.texture);
            Transform cachedModel = camera.transform.root.Find($"Turntable/{cached}");

            Click("Character/Panel/NextButton");
            yield return null;
            Click("Character/Panel/NextButton");
            deadline = Time.realtimeSinceStartup + 20;
            while (!preview.IsDisplayingAvatar(latest) && Time.realtimeSinceStartup < deadline)
            {
                Assert.That(cachedModel == null || !cachedModel.gameObject.activeSelf, Is.True,
                            "A superseded transition activated the wrong character.");
                yield return null;
            }
            yield return WaitForCharacter();
            Assert.That(preview.IsDisplayingAvatar(latest), Is.True);
        }

        /// <summary>
        /// Preserves the preferred input mode through the same save callback used by application exit.
        /// </summary>
        [Test]
        public void QuitSavePreservesSelectedInputType()
        {
            MethodInfo saveOnQuit = typeof(UserSetting).GetMethod("SaveOnQuit", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(saveOnQuit.Invoke(settings, null), Is.True);
            settings.Load();
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.TouchGamepadPlayer));
        }

        /// <summary>
        /// Releases the menu's persistence override so later gameplay input changes can be saved.
        /// </summary>
        [Test]
        public void HiddenMenuDoesNotOverrideGameplayInputPreference()
        {
            settings.InputType = menu.SelectedInputType;
            menu.SetVisible(false);
            settings.InputType = PlayerInputType.DesktopPlayer;
            settings.Save();
            settings.Load();
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.DesktopPlayer));
        }

        /// <summary>
        /// Saves network preferences independently of starting a host or client.
        /// </summary>
        [Test]
        public void ConnectionCanBeSavedWithoutConnecting()
        {
            Click("Home/Sidebar/JoinButton");
            MenuRoot.Find("Connection/Panel/Port").GetComponent<TMP_InputField>().text = "45231";
            MenuRoot.Find("Connection/Panel/RoomPassword").GetComponent<TMP_InputField>().text = "test password";
            Click("Connection/SaveconfigurationButton");
            settings.Network.ServerPort = 1234;
            settings.Network.RoomPassword = "changed";
            settings.Load();
            Assert.That(settings.Network.ServerPort, Is.EqualTo(45231));
            Assert.That(settings.Network.RoomPassword, Is.EqualTo("test password"));
            Assert.That(startupRequests, Is.Zero);
        }

        /// <summary>
        /// Resets the incoming model's temporary slide when its page is interrupted and reopened.
        /// </summary>
        /// <returns>An enumerator waiting for the incoming half of the transition.</returns>
        [UnityTest]
        public IEnumerator InterruptedCharacterTransitionRestoresCenteredPosition()
        {
            Click("Home/Sidebar/CharacterButton");
            Click("Character/Panel/NextButton");
            GameObject previewObject = MenuRoot.Find("Character/Panel/Preview").gameObject;
            yield return WaitForCharacter();
            Camera camera = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)
                .Single(candidate => candidate.targetTexture == previewObject.GetComponent<RawImage>().texture);
            GameObject currentModel = camera.transform.root.Find("Turntable").Cast<Transform>()
                .Single(child => child.gameObject.activeSelf).gameObject;
            Vector3 center = currentModel.transform.localPosition;
            Assert.That(currentModel.name, Is.EqualTo("Carlos"));
            // Reproduce an incoming slide offset exactly when navigation interrupts it.
            currentModel.transform.localPosition += Vector3.right * 0.1f;
            Click("Character/<BackButton");
            Click("Home/Sidebar/CharacterButton");
            Assert.That(Vector3.Distance(currentModel.transform.localPosition, center), Is.LessThan(0.001f));
        }

        /// <summary>
        /// Refreshes the displayed resolution from the actual window after startup preferences migrate.
        /// </summary>
        /// <returns>An enumerator waiting for the recreated menu.</returns>
        [UnityTest]
        public IEnumerator VideoShowsRequestedDisplayPreferences()
        {
            string[] keys = { "SEE.DisplayWidth", "SEE.DisplayHeight", "SEE.DisplayMode" };
            bool[] existed = keys.Select(PlayerPrefs.HasKey).ToArray();
            int[] previous = keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
            Vector2Int originalResolution = new(Screen.width, Screen.height);
            FullScreenMode originalMode = Screen.fullScreenMode;
            int width = originalResolution.x == 1280 ? 1600 : 1280;
            try
            {
                PlayerPrefs.SetInt(keys[0], width);
                PlayerPrefs.SetInt(keys[1], 720);
                PlayerPrefs.SetInt(keys[2], (int)FullScreenMode.Windowed);
                OpeningMenuDisplaySettings.Restore();
                RecreateMenu();
                yield return WaitForMenuReady();
                Assert.That(keys.Any(PlayerPrefs.HasKey), Is.False);
                Click("Home/Sidebar/SettingsButton");
                Click("Settings/Panel/VideoButton");
                Transform content = MenuRoot.Find("Settings/Panel/Video/Viewport/Content");
                CustomDropdown resolution = content.Find("ResolutionDropdown").GetComponentInChildren<CustomDropdown>(true);
                Assert.That(resolution.items[resolution.selectedItemIndex].itemName, Is.EqualTo($"{OpeningMenuDisplaySettings.Resolution.x} x {OpeningMenuDisplaySettings.Resolution.y}"));
                CustomDropdown mode = content.Find("DisplayModeDropdown").GetComponentInChildren<CustomDropdown>(true);
                string expectedMode = OpeningMenuDisplaySettings.Mode switch
                {
                    FullScreenMode.Windowed => "Windowed",
                    FullScreenMode.FullScreenWindow => "Fullscreen",
                    FullScreenMode.ExclusiveFullScreen => "Exclusive fullscreen",
                    FullScreenMode.MaximizedWindow => "Maximized window",
                    _ => throw new System.InvalidOperationException("Unsupported display mode.")
                };
                Assert.That(mode.items[mode.selectedItemIndex].itemName, Is.EqualTo(expectedMode));
            }
            finally
            {
                Screen.SetResolution(originalResolution.x, originalResolution.y, originalMode);
                for (int i = 0; i < keys.Length; i++)
                {
                    if (existed[i])
                    {
                        PlayerPrefs.SetInt(keys[i], previous[i]);
                    }
                    else
                    {
                        PlayerPrefs.DeleteKey(keys[i]);
                    }
                }
            }
        }

        /// <summary>Reinitializes the menu while retaining the isolated settings.</summary>
        private void RecreateMenu()
        {
            GameObject oldCanvas = MenuRoot.gameObject;
            Object.DestroyImmediate(menu);
            Object.DestroyImmediate(oldCanvas);
            menu = menuObject.AddComponent<OpeningMenuView>();
            menu.Initialize(settings, PlayerInputType.TouchGamepadPlayer, new OpeningMenuConnection(), _ => { });
        }

        /// <summary>
        /// Rejects malformed form input without applying network settings or starting a connection.
        /// </summary>
        [Test]
        public void InvalidPortShowsValidationMessage()
        {
            Click("Home/Sidebar/HostButton");
            MenuRoot.Find("Connection/Panel/Port").GetComponent<TMP_InputField>().SetTextWithoutNotify("65536");
            Assert.That(menu.TryApplyConnection(), Is.False);
            Assert.That(MenuRoot.Find("Connection").GetComponentsInChildren<TMP_Text>().Any(text => text.text.Contains("0 and 65535")), Is.True);
            Assert.That(startupRequests, Is.Zero);
        }

        /// <summary>
        /// Resets a MUIP dropdown's logical open state when changing tabs.
        /// </summary>
        /// <returns>An enumerator waiting for page initialization between interactions.</returns>
        [UnityTest]
        public IEnumerator DropdownReopensAfterChangingTabs()
        {
            Click("Home/Sidebar/SettingsButton");
            yield return null;
            CustomDropdown dropdown = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/MicrophoneDropdown").GetComponentInChildren<CustomDropdown>(true);
            dropdown.Animate();
            Assert.That(dropdown.listCG.blocksRaycasts, Is.True);
            Click("Settings/Panel/VideoButton");
            Click("Settings/Panel/AudioButton");
            yield return null;
            Assert.That(dropdown.listCG.blocksRaycasts, Is.False);
            dropdown.Animate();
            Assert.That(dropdown.listCG.blocksRaycasts, Is.True);
        }

        /// <summary>Exercises the real audio sources even when the audio service starts after the menu.</summary>
        /// <returns>An enumerator waiting for audio initialization and playback.</returns>
        [UnityTest]
        public IEnumerator AudioControlsApplyToLateStartingService()
        {
            GameObject host = new("Menu audio integration test");
            AudioManagerImpl manager = host.AddComponent<AudioManagerImpl>();
            manager.PlayerObject = host;
            AudioClip music = AudioClip.Create("Test music", 88200, 1, 44100, false);
            manager.LobbyMusic = manager.GameMusic = music;
            manager.HoverSoundEffect = Resources.Load<AudioClip>("Audio/mouse-hover");
            manager.ClickSoundEffect = Resources.Load<AudioClip>("Audio/new_click");
            try
            {
                yield return null;
                Click("Home/Sidebar/SettingsButton");
                Slider slider = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/MusicSlider").GetComponentInChildren<Slider>();
                AudioSource source = host.GetComponents<AudioSource>().Single(audio => audio.clip == music);
                slider.value = 0.42f;
                yield return null;
                Assert.That(source.volume, Is.EqualTo(0.42f).Within(0.001f));
                Assert.That(source.mute, Is.False);
                Assert.That(source.isPlaying, Is.True);
                slider.value = 0;
                yield return null;
                Assert.That(source.mute, Is.True);
                slider.value = 0.6f;
                yield return null;
                Assert.That(source.isPlaying, Is.True, "Unmuting must resume music");
                Assert.That(source.volume, Is.EqualTo(0.6f).Within(0.001f));
                Slider effects = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/SoundEffectsSlider").GetComponentInChildren<Slider>();
                effects.value = 0.25f;
                AudioSource cue = host.GetComponents<AudioSource>().Single(audio => audio != source);
                GameObject button = MenuRoot.Find("Settings/<BackButton").GetComponentInChildren<ButtonManager>().gameObject;
                PointerEventData pointer = new(EventSystem.current);
                ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerEnterHandler);
                Assert.That(cue.clip, Is.EqualTo(manager.HoverSoundEffect));
                Assert.That(cue.volume, Is.EqualTo(0.25f).Within(0.001f));
                ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerDownHandler);
                Assert.That(cue.clip, Is.EqualTo(Resources.Load<AudioClip>("Audio/MenuClick")));
                effects.value = 0;
                Assert.That(cue.mute, Is.True);
            }
            finally
            {
                Object.Destroy(host);
                Object.Destroy(music);
            }
        }

        /// <summary>Ensures an edited numeric value is committed before the settings are saved.</summary>
        /// <returns>An enumerator waiting for the input field to take focus.</returns>
        [UnityTest]
        public IEnumerator SavingCommitsFocusedVolumeField()
        {
            Click("Home/Sidebar/SettingsButton");
            TMP_InputField input = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content/MusicValue").GetComponent<TMP_InputField>();
            EventSystem.current.SetSelectedGameObject(input.gameObject);
            input.ActivateInputField();
            yield return null;
            input.text = "18";
            menu.SaveSettings();
            Assert.That(settings.Audio.MusicVolume, Is.EqualTo(0.18f).Within(0.001f));
            settings.Audio.MusicVolume = 1;
            settings.Load();
            Assert.That(settings.Audio.MusicVolume, Is.EqualTo(0.18f).Within(0.001f));
        }

        /// <summary>Checks every connection choice is retained while the menu stays in desktop mode.</summary>
        [Test]
        public void ConnectionSwitchesApplyAndPersist()
        {
            Click("Home/Sidebar/HostButton");
            Transform panel = MenuRoot.Find("Connection/Panel");
#if ENABLE_VR
            SwitchManager vr = panel.Find("EnableVR").GetComponentInChildren<SwitchManager>();
            vr.SetOn();
            Assert.That(menu.SelectedInputType, Is.EqualTo(PlayerInputType.VRPlayer));
#else
            SwitchManager vr = panel.Find("EnableVR(unavailable)").GetComponentInChildren<SwitchManager>();
            Assert.That(vr.switchButton.interactable, Is.False);
            Assert.That(vr.isOn, Is.False);
#endif
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.DesktopPlayer));
            SwitchManager telemetry = panel.Find("Telemetry").GetComponentInChildren<SwitchManager>();
            telemetry.SetOn();
            CustomDropdown mode = panel.Find("TelemetryModeDropdown").GetComponentInChildren<CustomDropdown>();
            mode.SetDropdownIndex(1);
            mode.onValueChanged.Invoke(1);
            panel.Find("TelemetryURL").GetComponent<TMP_InputField>().text = "https://example.test/v1/traces";
            CustomDropdown voice = panel.Find("VoiceChatDropdown").GetComponentInChildren<CustomDropdown>();
            voice.SetDropdownIndex(2);
            voice.onValueChanged.Invoke(2);
            Click("Connection/SaveconfigurationButton");
            settings.Load();
#if ENABLE_VR
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.VRPlayer));
#endif
            Assert.That(settings.Telemetry.Mode, Is.EqualTo(SEE.Tools.OpenTelemetry.TelemetryMode.Remote));
            Assert.That(settings.Telemetry.ServerURL, Is.EqualTo("https://example.test/v1/traces"));
            Assert.That(settings.VoiceChat, Is.EqualTo(VoiceChatSystems.LiveKit));
#if ENABLE_VR
            vr.SetOff();
#endif
            mode.Animate();
            Assert.That(mode.isOn, Is.True);
            telemetry.SetOff();
            Assert.That(mode.isOn, Is.False);
#if ENABLE_VR
            Assert.That(menu.SelectedInputType, Is.EqualTo(PlayerInputType.DesktopPlayer));
#endif
            Assert.That(menu.TryApplyConnection(), Is.True);
            Assert.That(settings.Telemetry.Mode, Is.EqualTo(SEE.Tools.OpenTelemetry.TelemetryMode.Disabled));
        }

        /// <summary>Keeps the Join address while showing the configured listener in Host mode.</summary>
        [Test]
        public void HostKeepsJoinAddressDraft()
        {
            UnityTransport transport = networkObject.GetComponent<UnityTransport>();
            transport.ConnectionData.ServerListenAddress = "127.0.0.1";
            Click("Home/Sidebar/JoinButton");
            Transform panel = MenuRoot.Find("Connection/Panel");
            TMP_InputField address = panel.Find("ServerIP").GetComponent<TMP_InputField>();
            address.text = "::1";
            Click("Connection/Panel/HostButton");
            Assert.That(address.gameObject.activeInHierarchy, Is.False);
            Assert.That(panel.GetComponentsInChildren<TMP_Text>().Any(label => label.text == "0.0.0.0"), Is.True);
            Assert.That(menu.TryApplyConnection(), Is.True);
            Assert.That(transport.ConnectionData.Address, Is.Not.EqualTo("::1"));
            Click("Connection/Panel/JoinButton");
            Assert.That(address.text, Is.EqualTo("::1"));
            Assert.That(menu.TryApplyConnection(), Is.True);
            Assert.That(transport.ConnectionData.Address, Is.EqualTo("::1"));
        }

        /// <summary>Shows existing Dissonance processing preferences independently of LiveKit.</summary>
        [Test]
        public void DissonanceControlsUseExistingBackendPreferences()
        {
            bool noise = VoiceChat.DissonanceNoiseSuppression;
            bool echo = VoiceChat.DissonanceEchoCancellation;
            settings.Audio.Microphone.NoiseSuppression = !noise;
            settings.Audio.Microphone.EchoCancellation = !echo;
            Click("Home/Sidebar/HostButton");
            CustomDropdown voice = MenuRoot.Find("Connection/Panel/VoiceChatDropdown").GetComponentInChildren<CustomDropdown>();
            int index = voice.items.FindIndex(item => item.itemName == nameof(VoiceChatSystems.Dissonance));
            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            voice.SetDropdownIndex(index);
            voice.onValueChanged.Invoke(index);
            Assert.That(menu.TryApplyConnection(), Is.True);
            Click("Connection/<BackButton");
            Click("Home/Sidebar/SettingsButton");
            Transform content = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content");
            Assert.That(content.Find("NoiseCancellation").GetComponentInChildren<SwitchManager>().isOn, Is.EqualTo(noise));
            Assert.That(content.Find("EchoCancellation").GetComponentInChildren<SwitchManager>().isOn, Is.EqualTo(echo));
            Assert.That(VoiceChat.DissonanceNoiseSuppression, Is.EqualTo(noise));
            Assert.That(VoiceChat.DissonanceEchoCancellation, Is.EqualTo(echo));
        }

        /// <summary>Checks edits are persisted even when navigation happens before the field loses focus.</summary>
        [Test]
        public void VideoFieldsPersistWhileEditing()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/VideoButton");
            Transform content = MenuRoot.Find("Settings/Panel/Video/Viewport/Content");
            content.Find("LiveKitURL").GetComponent<TMP_InputField>().text = "wss://example.test";
            content.Find("TokenURL").GetComponent<TMP_InputField>().text = "https://example.test/token";
            content.Find("RoomName").GetComponent<TMP_InputField>().text = "test-room";
            menu.SaveSettings();
            settings.Load();
            Assert.That(settings.Video.LiveKitUrl, Is.EqualTo("wss://example.test"));
            Assert.That(settings.Video.TokenUrl, Is.EqualTo("https://example.test/token"));
            Assert.That(settings.Video.RoomName, Is.EqualTo("test-room"));
        }

        /// <summary>Checks a mode and resolution chosen in the same frame preserve both requests.</summary>
        [Test]
        public void DisplayRequestsRetainSelectedMode()
        {
            string[] keys = { OpeningMenuDisplaySettings.ModeKey, OpeningMenuDisplaySettings.WidthKey, OpeningMenuDisplaySettings.HeightKey };
            int?[] original = keys.Select(key => PlayerPrefs.HasKey(key) ? (int?)PlayerPrefs.GetInt(key) : null).ToArray();
            int width = Screen.width;
            int height = Screen.height;
            FullScreenMode mode = Screen.fullScreenMode;
            try
            {
                OpeningMenuDisplaySettings.SetMode(FullScreenMode.Windowed);
                OpeningMenuDisplaySettings.SetResolution(new Vector2Int(1280, 720));
                Assert.That(OpeningMenuDisplaySettings.Mode, Is.EqualTo(FullScreenMode.Windowed));
                Assert.That(OpeningMenuDisplaySettings.Resolution, Is.EqualTo(new Vector2Int(1280, 720)));
            }
            finally
            {
                Screen.SetResolution(width, height, mode);
                for (int index = 0; index < keys.Length; index++)
                {
                    if (original[index].HasValue)
                    {
                        PlayerPrefs.SetInt(keys[index], original[index].Value);
                    }
                    else
                    {
                        PlayerPrefs.DeleteKey(keys[index]);
                    }
                }
            }
        }

        /// <summary>
        /// Applies actual MUIP slider and switch events to in-memory audio preferences.
        /// </summary>
        [Test]
        public void ModernUIAudioControlsUpdatePreferences()
        {
            Click("Home/Sidebar/SettingsButton");
            Transform content = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content");
            SliderManager volume = content.Find("MusicSlider").GetComponentInChildren<SliderManager>(true);
            Assert.That(volume.mainSlider.wholeNumbers, Is.False);
            volume.mainSlider.value = 0.37f;
            Assert.That(volume.mainSlider.value, Is.EqualTo(0.37f).Within(0.0001f));
            Assert.That(settings.Audio.MusicVolume, Is.EqualTo(0.37f).Within(0.0001f));
            Assert.That(settings.Audio.MusicMuted, Is.False);
            SwitchManager gain = content.Find("AutoGainControl").GetComponentInChildren<SwitchManager>(true);
            gain.SetOn();
            Assert.That(settings.Audio.Microphone.AutoGainControl, Is.True);
            Assert.That(gain.saveValue, Is.False);
            Assert.That(volume.enableSaving, Is.False);
        }

        /// <summary>
        /// Persists the selected input preference without changing the desktop menu environment.
        /// </summary>
        [Test]
        public void SavingPreferencesPreservesSelectedInputType()
        {
            Click("Home/Sidebar/SettingsButton");
            Transform content = MenuRoot.Find("Settings/Panel/Audio/Viewport/Content");
            content.Find("MusicSlider").GetComponentInChildren<SliderManager>(true).mainSlider.value = 0.41f;
            menu.SaveSettings();
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.DesktopPlayer));
            settings.Load();
            Assert.That(settings.InputType, Is.EqualTo(PlayerInputType.TouchGamepadPlayer));
        }

        /// <summary>
        /// Cancels pending key capture when another action category is selected.
        /// </summary>
        [Test]
        public void ChangingCategoryCancelsKeyCapture()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            Transform bindings = MenuRoot.Find("Settings/Panel/Keybindings/Bindings/Viewport/Content");
            ButtonManager binding = bindings.GetComponentsInChildren<ButtonManager>().First();
            binding.onClick.Invoke();
            Assert.That(binding.buttonText, Is.EqualTo("Press a key..."));
            Click("Settings/Panel/Keybindings/Categories/Viewport/Content/GeneralButton");
            Assert.That(MenuRoot.GetComponentsInChildren<TMP_Text>().Any(text => text.text == "Press a key..."), Is.False);
        }

        /// <summary>
        /// Keeps all binding sections alive and aligns every clicked anchor, including the final one.
        /// </summary>
        /// <returns>An enumerator waiting for scroll updates between anchor selections.</returns>
        [UnityTest]
        public IEnumerator CategoryAnchorsScrollWithoutReplacingBindings()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            yield return null;
            ScrollRect scroll = MenuRoot.Find("Settings/Panel/Keybindings/Bindings").GetComponent<ScrollRect>();
            Transform categories = MenuRoot.Find("Settings/Panel/Keybindings/Categories/Viewport/Content");
            ButtonManager[] anchors = categories.GetComponentsInChildren<ButtonManager>();
            ButtonManager[] bindings = scroll.content.GetComponentsInChildren<ButtonManager>();
            Assert.That(scroll.content.childCount, Is.EqualTo(anchors.Length));
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
            foreach (ButtonManager anchor in anchors)
            {
                anchor.OnSubmit(new BaseEventData(EventSystem.current));
                yield return null;
                RectTransform section = scroll.content.GetChild(anchor.transform.parent.GetSiblingIndex()) as RectTransform;
                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(-section.anchoredPosition.y).Within(1));
                AssertActiveCategory(anchor);
                Assert.That(scroll.content.GetComponentsInChildren<ButtonManager>(), Is.EqualTo(bindings));
            }
        }

        /// <summary>
        /// Tracks wheel and scrollbar movement and keeps the highlighted sidebar anchor visible.
        /// </summary>
        /// <returns>An enumerator waiting for scroll events to update the highlighted category.</returns>
        [UnityTest]
        public IEnumerator ManualScrollingUpdatesCategoryHighlight()
        {
            Click("Home/Sidebar/SettingsButton");
            Click("Settings/Panel/KeybindingsButton");
            yield return null;
            ScrollRect scroll = MenuRoot.Find("Settings/Panel/Keybindings/Bindings").GetComponent<ScrollRect>();
            ScrollRect categories = MenuRoot.Find("Settings/Panel/Keybindings/Categories").GetComponent<ScrollRect>();
            int index = scroll.content.childCount / 2;
            RectTransform section = (RectTransform)scroll.content.GetChild(index);
            float offset = -section.anchoredPosition.y + 120;
            scroll.OnScroll(new PointerEventData(EventSystem.current)
            {
                scrollDelta = new Vector2(0, -offset / scroll.scrollSensitivity)
            });
            yield return null;
            AssertActiveCategory(categories.content.GetChild(index).GetComponentInChildren<ButtonManager>());
            scroll.verticalScrollbar.value = 0;
            yield return null;
            RectTransform lastAnchor = (RectTransform)categories.content.GetChild(categories.content.childCount - 1);
            AssertActiveCategory(lastAnchor.GetComponentInChildren<ButtonManager>());
            float anchorTop = -lastAnchor.anchoredPosition.y;
            float visibleTop = categories.content.anchoredPosition.y;
            Assert.That(anchorTop, Is.GreaterThanOrEqualTo(visibleTop - 1));
            Assert.That(anchorTop + lastAnchor.rect.height, Is.LessThanOrEqualTo(visibleTop + categories.viewport.rect.height + 1));
            scroll.verticalScrollbar.value = 1;
            yield return null;
            AssertActiveCategory(categories.content.GetChild(0).GetComponentInChildren<ButtonManager>());
        }

        /// <summary>Checks that switching modes moves the shared fill through intermediate positions.</summary>
        /// <returns>An enumerator observing the animation independently of gameplay time.</returns>
        [UnityTest]
        public IEnumerator ConnectionSelectionSlidesBetweenModes()
        {
            menu.ShowConnection();
            yield return null;
            RectTransform fill = MenuRoot.Find("Connection/Panel/ConnectionSelection").GetComponent<RectTransform>();
            float start = fill.anchoredPosition.x;
            MethodInfo select = typeof(OpeningMenuView).GetMethod("SelectHost", BindingFlags.NonPublic | BindingFlags.Instance);
            select.Invoke(menu, new object[] { false });
            Assert.That(fill.anchoredPosition.x, Is.EqualTo(start));
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.That(fill.anchoredPosition.x, Is.GreaterThan(start).And.LessThan(808));
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(fill.anchoredPosition.x, Is.EqualTo(808).Within(0.5f));
            select.Invoke(menu, new object[] { true });
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.That(fill.anchoredPosition.x, Is.GreaterThan(536).And.LessThan(808));
            yield return new WaitForSecondsRealtime(0.8f);
            Assert.That(fill.anchoredPosition.x, Is.EqualTo(536).Within(0.5f));
        }

        /// <summary>
        /// Verifies the visible glyph bounds, including the enlarged Back chevron, match the button center.
        /// </summary>
        /// <returns>An enumerator waiting for the actual connection controls to initialize.</returns>
        [UnityTest]
        public IEnumerator ButtonGlyphsAreVerticallyCentered()
        {
            menu.ShowConnection();
            yield return null;
            Canvas.ForceUpdateCanvases();
            foreach (ButtonManager button in MenuRoot.GetComponentsInChildren<ButtonManager>())
            {
                foreach (TextMeshProUGUI label in button.GetComponentsInChildren<TextMeshProUGUI>())
                {
                    label.ForceMeshUpdate();
                    float min = float.PositiveInfinity;
                    float max = float.NegativeInfinity;
                    foreach (TMP_CharacterInfo character in label.textInfo.characterInfo.Take(label.textInfo.characterCount))
                    {
                        if (!character.isVisible)
                        {
                            continue;
                        }
                        min = Mathf.Min(min, character.bottomLeft.y);
                        max = Mathf.Max(max, character.topRight.y);
                    }
                    if (!float.IsInfinity(min))
                    {
                        Assert.That((min + max) / 2, Is.EqualTo(label.rectTransform.rect.center.y).Within(0.5f), button.name);
                    }
                }
            }
        }

        /// <summary>Reads the rendered preview without leaving a temporary texture or changing the active target.</summary>
        /// <param name="target">The non-null preview render target.</param>
        /// <returns>The preview pixels in row order.</returns>
        private static Color32[] ReadPreviewPixels(RenderTexture target)
        {
            RenderTexture previous = RenderTexture.active;
            Texture2D pixels = new(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
                return pixels.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.Destroy(pixels);
            }
        }

        /// <summary>
        /// Checks that exactly the expected sidebar anchor has the visible accent background.
        /// </summary>
        /// <param name="expected">The non-null anchor expected to be highlighted.</param>
        private void AssertActiveCategory(ButtonManager expected)
        {
            Transform categories = MenuRoot.Find("Settings/Panel/Keybindings/Categories/Viewport/Content");
            ButtonManager[] highlighted = categories.GetComponentsInChildren<ButtonManager>()
                .Where(button => button.GetComponent<UnityEngine.UI.Image>().color.a > 0.5f).ToArray();
            Assert.That(highlighted, Is.EqualTo(new[] { expected }));
        }

        /// <summary>
        /// Submits a visible MUIP button through the same event interface as keyboard navigation.
        /// </summary>
        /// <param name="path">The hierarchy path relative to the menu canvas.</param>
        private void Click(string path)
        {
            Transform container = MenuRoot.Find(path);
            Assert.That(container, Is.Not.Null, path);
            ButtonManager button = container.GetComponentInChildren<ButtonManager>();
            Assert.That(button, Is.Not.Null, path);
            Assert.That(button.gameObject.activeInHierarchy && button.isInteractable
                        && button.GetComponent<Button>().IsInteractable(), Is.True, path);
            Assert.That(ExecuteEvents.Execute(button.gameObject, new BaseEventData(EventSystem.current),
                                             ExecuteEvents.submitHandler), Is.True, path);
        }
    }
}
