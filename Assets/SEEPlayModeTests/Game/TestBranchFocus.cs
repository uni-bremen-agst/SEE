using NUnit.Framework;
using SEE.Components.GameNodes.BranchCity;
using SEE.Controls.CodeCityActions;
using SEE.Controls.Interactables;
using SEE.Controls.KeyActions;
using SEE.Factories;
using SEE.GraphProviders.VCS;
using SEE.UI;
using SEE.UI.PopupMenus;
using SEE.UI.StateIndicator;
using SEE.UI.Window;
using SEE.UI.Window.BranchWindow;
using SEE.Utils;
using SEE.VCS;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// PlayMode tests for <see cref="BranchFocus"/> in a small room: what disappears, what
    /// stays, and that everything is as before afterwards, however the view ends.
    /// </summary>
    internal class TestBranchFocus : TestUI
    {
        /// <summary>
        /// The time within which the camera must have arrived, in seconds.
        /// </summary>
        private const float timeout = 5;

        /// <summary>
        /// The objects created by the test.
        /// </summary>
        private readonly List<GameObject> created = new();

        /// <summary>
        /// The city under test.
        /// </summary>
        private BranchCity city;

        /// <summary>
        /// The game object of the city.
        /// </summary>
        private GameObject cityObject;

        /// <summary>
        /// The building of a file.
        /// </summary>
        private GameObject building;

        /// <summary>
        /// A piece of furniture.
        /// </summary>
        private GameObject furniture;

        /// <summary>
        /// The camera of the player.
        /// </summary>
        private Camera playerCamera;

        /// <summary>
        /// The space containing the window.
        /// </summary>
        private WindowSpace space;

        /// <summary>
        /// The window of the city.
        /// </summary>
        private BranchWindow window;

        /// <summary>
        /// The mouse operated by the test.
        /// </summary>
        private Mouse mouse;

        /// <summary>
        /// The keyboard operated by the test.
        /// </summary>
        private Keyboard keyboard;

        /// <summary>
        /// The original setting of whether input counts while the application is in the background.
        /// </summary>
        private InputSettings.BackgroundBehavior backgroundBehavior;

        /// <summary>
        /// The original setting of which input the game gets in the editor.
        /// </summary>
        private InputSettings.EditorInputBehaviorInPlayMode editorInputBehavior;

        /// <summary>
        /// Builds the room, the city and its window.
        /// </summary>
        /// <returns>Enumerator to wait until the window is laid out.</returns>
        [UnitySetUp]
        public IEnumerator BuildRoom()
        {
            backgroundBehavior = InputSystem.settings.backgroundBehavior;
            editorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            // The game view has no focus while the tests are run.
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode
                = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard = InputSystem.AddDevice<Keyboard>();
            if (EventSystem.current == null)
            {
                New("Event system").AddComponent<EventSystem>().gameObject.AddComponent<InputSystemUIInputModule>();
            }
            SEEInput.KeyboardShortcutsEnabled = true;

            foreach (Camera other in Camera.allCameras)
            {
                other.enabled = false;
            }
            GameObject player = New("Player");
            player.transform.SetPositionAndRotation(new Vector3(0, 0, -5), Quaternion.Euler(0, 20, 0));
            LocalPlayer.Instance = player;
            GameObject head = New("Camera", player.transform);
            head.tag = Tags.MainCamera;
            head.transform.SetLocalPositionAndRotation(new Vector3(0, 1.6f, 0.1f), Quaternion.Euler(10, 0, 0));
            playerCamera = head.AddComponent<Camera>();
            playerCamera.nearClipPlane = 0.01f;
            head.AddComponent<ZoomActionDesktop>();
            // One that was disabled before is to stay disabled.
            head.AddComponent<ShuffleAction>().enabled = false;

            furniture = Cube("Table", null, new Vector3(0, 0.4f, 0), new Vector3(3, 0.8f, 3));
            Cube("Hidden already", null, new Vector3(4, 0, 0), Vector3.one).GetComponent<Renderer>().forceRenderingOff = true;
            New("Screen").AddComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            GameObject foreign = Cube("Other city", null, new Vector3(3, 1, 0), Vector3.one);
            foreign.AddComponent<InteractableGraphElement>();
            foreign.layer = Layers.InteractableGraphObjects;

            cityObject = Cube("City", null, new Vector3(0, 0.9f, 0), new Vector3(2.5f, 0.01f, 2.5f));
            building = Cube("src/File.cs", cityObject.transform, new Vector3(0.5f, 1, 0.3f), new Vector3(0.2f, 0.2f, 0.2f));
            building.tag = Tags.Node;
            city = cityObject.AddComponent<BranchCity>();
            city.EnableTrialMerge = true;
            BranchConflictReport report = new(2, new[] { "origin/master", "origin/a", "origin/b" }, "origin/master", 30,
                                              new BranchConflictReport.PairOutcome[] { }, TimeSpan.Zero);
            // Set directly, as the properties would start to work on a repository.
            SetField("trialMergeReport", report);
            SetField("selectedBranch", "origin/a");

            space = New("Window space").AddComponent<WindowSpace>();
            window = cityObject.AddComponent<BranchWindow>();
            window.City = city;
            window.Title = BranchWindow.TitleFor(city);
            space.AddWindow(window);
            space.ActiveWindow = window;
            for (int i = 0; i < 5; i++)
            {
                yield return null;
            }
        }

        /// <summary>
        /// Destroys what the test has created.
        /// </summary>
        /// <returns>Enumerator to wait until it is destroyed.</returns>
        [UnityTearDown]
        public IEnumerator DestroyRoom()
        {
            if (space != null && window != null)
            {
                space.CloseWindow(window);
                yield return null;
            }
            foreach (GameObject gameObject in created)
            {
                if (gameObject != null)
                {
                    Destroyer.Destroy(gameObject);
                }
            }
            created.Clear();
            LocalPlayer.Instance = null;
            InputSystem.RemoveDevice(mouse);
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = backgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInputBehavior;
            yield return null;
            SEEInput.KeyboardShortcutsEnabled = true;
        }

        /// <summary>
        /// The room disappears, including what is created later; the city stays, and the
        /// camera shows the building without cutting anything.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator OnlyTheCityIsVisible()
        {
            Vector3 place = building.transform.position;
            Vector3 player = LocalPlayer.Instance.transform.position;
            yield return Enter();

            Assert.That(furniture.GetComponent<Renderer>().forceRenderingOff, Is.True);
            Assert.That(GameObject.Find("Screen").GetComponent<Canvas>().enabled, Is.False);
            Assert.That(GameObject.Find("Other city").layer, Is.EqualTo(Layers.NonInteractableGraphObjects));
            Assert.That(city.GetComponentsInChildren<Renderer>().Any(renderer => renderer.forceRenderingOff), Is.False);
            Assert.That(building.transform.position, Is.EqualTo(place));
            Assert.That(LocalPlayer.Instance.transform.position, Is.EqualTo(player));
            Assert.That(playerCamera.GetComponent<ZoomActionDesktop>().enabled, Is.False);
            Assert.That(GameObject.Find("FocusReminder").GetComponentInChildren<TextMeshProUGUI>().text,
                        Is.EqualTo("Esc: back to the room"));

            Vector3 onScreen = playerCamera.WorldToViewportPoint(building.transform.position);
            Assert.That(onScreen.x, Is.InRange(0f, 1f));
            Assert.That(onScreen.y, Is.InRange(0f, 1f));
            Assert.That(onScreen.z, Is.GreaterThan(playerCamera.nearClipPlane));

            // One of them beneath an object that has been there before.
            GameObject late = Cube("Late", null, new Vector3(2, 0, 2), Vector3.one);
            GameObject lateChild = Cube("Late child", furniture.transform, new Vector3(1, 1, 2), Vector3.one);
            yield return new WaitForSecondsRealtime(0.7f);
            Assert.That(lateChild.GetComponent<Renderer>().forceRenderingOff, Is.True);
            Assert.That(late.GetComponent<Renderer>().forceRenderingOff, Is.True);
            yield return Leave();
            Assert.That(late.GetComponent<Renderer>().forceRenderingOff, Is.False);
        }

        /// <summary>
        /// Entering and leaving ten times gives exactly the initial state.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        [Timeout(120000)]
        public IEnumerator TenTimesGiveTheInitialState()
        {
            string before = Snapshot();
            for (int i = 0; i < 10; i++)
            {
                yield return Enter();
                Assert.That(Snapshot(), Is.Not.EqualTo(before));
                yield return Leave();
                yield return null;
                Assert.That(Snapshot(), Is.EqualTo(before), $"After {i + 1} times");
            }
        }

        /// <summary>
        /// The spheres, lines, colors and indicators are changed in the view and are exactly as before
        /// afterwards, also if the city shows its branch anew in between.
        /// </summary>
        [UnityTest]
        [LoadScene]
        [Timeout(120000)]
        public IEnumerator LookIsRestored()
        {
            AuthorSphere[] spheres = AddAuthors();
            StateIndicator indicator = LocalPlayer.Instance.AddComponent<StateIndicator>();
            yield return null;
            yield return null;
            GameObject panel = (GameObject)typeof(AbstractStateIndicator)
                .GetField("Indicator", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(indicator);
            Assert.That(panel.activeSelf, Is.True);
            int materials = 0;
            string look = Look();
            string before = Snapshot();
            for (int i = 0; i < 10; i++)
            {
                yield return Enter();
                Assert.That(Look(), Is.Not.EqualTo(look));
                Assert.That(panel.activeSelf, Is.False);
                Assert.That(spheres[0].GetComponent<Renderer>().HasPropertyBlock(), Is.True);
                Assert.That(building.GetComponent<Renderer>().HasPropertyBlock(), Is.False);
                Assert.That(building.transform.parent.GetComponent<Renderer>().HasPropertyBlock(), Is.True);
                if (i % 2 == 0)
                {
                    SetFiles(building);
                    yield return null;
                    yield return null;
                }
                yield return Leave();
                yield return null;
                Assert.That(Look(), Is.EqualTo(look), $"After {i + 1} times");
                Assert.That(Snapshot(), Is.EqualTo(before), $"After {i + 1} times");
                Assert.That(panel.activeSelf, Is.True);
                Assert.That(GameObject.Find("FocusLabels"), Is.Null);
                if (i == 0)
                {
                    // Not before the first time, which loads the material they are copied from.
                    materials = LineMaterials();
                }
            }
            Assert.That(LineMaterials(), Is.EqualTo(materials));

            static int LineMaterials()
            {
                return Resources.FindObjectsOfTypeAll<Material>().Count(material => material.name.Contains("PortalFreeLine"));
            }
        }

        /// <summary>
        /// The names of files and authors are shown, and the spheres stay above the city on the
        /// screen while the camera circles around it.
        /// </summary>
        [UnityTest]
        [LoadScene]
        public IEnumerator SpheresNeverHideTheCity()
        {
            AuthorSphere[] spheres = AddAuthors();
            yield return Enter();
            yield return new WaitForSecondsRealtime(1);
            Assert.That(Names(), Is.EquivalentTo(new[] { "File.cs", "Other.cs", "Anna", "Ben" }));

            OrbitCamera orbit = (OrbitCamera)typeof(BranchFocus)
                .GetField("orbit", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(city.GetComponent<BranchFocus>());
            for (int i = 0; i < 24; i++)
            {
                orbit.Press(Vector2.zero, 1);
                orbit.Move(new Vector2(2, 0));
                orbit.Move(new Vector2(62, 0));
                orbit.Release();
                yield return null;
                yield return null;
                Vector3 anna = playerCamera.WorldToViewportPoint(spheres[0].transform.position);
                Vector3 ben = playerCamera.WorldToViewportPoint(spheres[1].transform.position);
                Assert.That(anna.x, Is.LessThan(ben.x));
                foreach (GameObject file in city.BranchFileNodes)
                {
                    Assert.That(anna.y, Is.GreaterThan(playerCamera.WorldToViewportPoint(file.transform.position).y));
                }
            }
            yield return Leave();
        }

        /// <summary>
        /// The window shows the full name of the branch and the authors only in the view, and has
        /// its usual look outside.
        /// </summary>
        [UnityTest]
        [LoadScene]
        public IEnumerator WindowShowsAuthorsOnlyInTheView()
        {
            AddAuthors();
            window.gameObject.SendMessage("MarkOutdated");
            yield return null;
            yield return null;
            string before = Texts();
            Assert.That(before, Does.Contain("2 authors: Anna, Ben").And.Not.Contain("Anna: 2 files"));
            yield return Enter();
            yield return null;
            Assert.That(Texts(), Does.Contain("Anna: 2 files").And.Contain("Ben: 1 file").And.Contain("a\n0 conflicts"));
            yield return Leave();
            yield return null;
            yield return null;
            Assert.That(Texts(), Is.EqualTo(before));

            string Texts()
            {
                return string.Join("|", window.Window.transform.Find("Content").GetComponentsInChildren<TextMeshProUGUI>()
                                              .Select(text => $"{text.text} {text.fontSize} {text.color} "
                                                              + $"{((RectTransform)text.transform.parent.parent).rect.size}"));
            }
        }

        /// <summary>
        /// The room is back at once if the city is destroyed.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ReturnsWhenTheCityIsDestroyed()
        {
            string before = Snapshot(withCity: false);
            yield return Enter();
            space.CloseWindow(window);
            Object.Destroy(city.gameObject);
            yield return null;
            yield return null;
            Assert.That(Snapshot(withCity: false), Is.EqualTo(before));
        }

        /// <summary>
        /// The room is back if the city is no longer drawn, as after resetting its data.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ReturnsWhenTheCityIsReset()
        {
            string before = Snapshot(withCity: false);
            yield return Enter();
            Object.Destroy(building);
            yield return null;
            yield return null;
            Assert.That(BranchFocus.IsShown(city), Is.False);
            Assert.That(Snapshot(withCity: false), Is.EqualTo(before));
        }

        /// <summary>
        /// The view is left when a transition starts and when no branch is chosen any longer.
        /// </summary>
        /// <param name="isTransition">Whether a transition starts.</param>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator LeavesWhenTheCityChanges([Values] bool isTransition)
        {
            string before = Snapshot(withWindow: false);
            yield return Enter();
            SetField(isTransition ? "transitionRunning" : "selectedBranch", isTransition ? true : null);
            yield return Until(FocusPhase.Room);
            Assert.That(Snapshot(withWindow: false), Is.EqualTo(before));
        }

        /// <summary>
        /// The room is back if an exception is thrown while entering, after some changes
        /// have been made.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ReturnsAfterAnException()
        {
            string before = Snapshot();
            PropertyInfo files = typeof(BranchCity).GetProperty(nameof(BranchCity.BranchFileNodes),
                                                                BindingFlags.NonPublic | BindingFlags.Instance);
            object original = files.GetValue(city);
            files.SetValue(city, null);
            LogAssert.Expect(LogType.Exception, new Regex(nameof(ArgumentNullException)));
            BranchFocus.Enter(city);
            yield return null;
            yield return null;
            files.SetValue(city, original);
            Assert.That(BranchFocus.IsShown(city), Is.False);
            Assert.That(Snapshot(), Is.EqualTo(before));
        }

        /// <summary>
        /// Escape closes an open menu first and leaves the view with the next press.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator EscapeClosesTheMenuFirst()
        {
            PopupMenu menu = New("Menu").AddComponent<PopupMenu>();
            yield return null;
            yield return Enter();
            menu.ShowWith(new PopupMenuEntry[] { new PopupMenuHeading("Test") }, new Vector2(100, 100));
            yield return null;
            Assert.That(menu.IsOpen, Is.True);

            yield return Press(Key.Escape);
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(Phase(), Is.EqualTo(FocusPhase.Focus));

            yield return Press(Key.Escape);
            Assert.That(Phase(), Is.EqualTo(FocusPhase.Leaving));
            yield return Until(FocusPhase.Room);
        }

        /// <summary>
        /// Escape ends the search in the window without leaving the view.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator EscapeInTheSearchDoesNotLeave()
        {
            yield return Enter();
            TMP_InputField field = window.Window.GetComponentInChildren<TMP_InputField>();
            field.ActivateInputField();
            yield return null;
            yield return null;
            Assert.That(field.isFocused, Is.True);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null;
            // As the field does it itself in the frame in which it reads the key from the system.
            field.DeactivateInputField();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            for (int i = 0; i < 5; i++)
            {
                yield return null;
            }
            Assert.That(field.isFocused, Is.False);
            Assert.That(Phase(), Is.EqualTo(FocusPhase.Focus));

            yield return Press(Key.Escape);
            Assert.That(Phase(), Is.EqualTo(FocusPhase.Leaving));
            yield return Until(FocusPhase.Room);
        }

        /// <summary>
        /// Dragging with either button turns the camera, a click does not, and the wheel zooms.
        /// Selecting is possible again afterwards.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator MouseMovesTheCamera([Values(UnityEngine.InputSystem.LowLevel.MouseButton.Left,
                                                       UnityEngine.InputSystem.LowLevel.MouseButton.Right)]
                                               UnityEngine.InputSystem.LowLevel.MouseButton button)
        {
            yield return Enter();
            Quaternion before = playerCamera.transform.rotation;
            // At the right edge, where there is neither the window nor an object.
            Vector2 start = new(Screen.width - 5, Screen.height - 5);
            yield return MoveMouse(new MouseState { position = start });
            yield return MoveMouse(new MouseState { position = start }.WithButton(button));
            yield return MoveMouse(new MouseState { position = start - new Vector2(2, 0) }.WithButton(button));
            Assert.That(playerCamera.transform.rotation, Is.EqualTo(before));
            yield return MoveMouse(new MouseState { position = start - new Vector2(10, 0) }.WithButton(button));
            yield return MoveMouse(new MouseState { position = start - new Vector2(60, 0) }.WithButton(button));
            Assert.That(Quaternion.Angle(playerCamera.transform.rotation, before), Is.GreaterThan(5));
            yield return MoveMouse(new MouseState { position = start });
            Assert.That(SEEInput.SelectionEnabled, Is.True);

            Vector3 position = playerCamera.transform.position;
            yield return MoveMouse(new MouseState { position = start, scroll = new Vector2(0, 1) });
            Assert.That(Vector3.Distance(playerCamera.transform.position, position), Is.GreaterThan(0.05f));
            yield return Leave();
        }

        /// <summary>
        /// Looking for new objects stays cheap in a room and a city as large as the real ones,
        /// with most buildings hidden and with an avatar.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        [Timeout(120000)]
        public IEnumerator SearchIsCheapInALargeCity()
        {
            for (int i = 0; i < 2400; i++)
            {
                GameObject file = Cube($"File {i}", cityObject.transform,
                                       new Vector3(-1.2f + 0.04f * (i % 60), 0.95f, -1.2f + 0.05f * (i / 60)), 0.03f * Vector3.one);
                file.tag = Tags.Node;
                file.AddComponent<InteractableGraphElement>();
                New("Label", file.transform).AddComponent<TextMeshPro>();
                New("Antenna", file.transform).AddComponent<MeshRenderer>();
                file.SetActive(i < 40);
            }
            for (int i = 0; i < 500; i++)
            {
                Transform shelf = Cube($"Shelf {i}", null, new Vector3(5, 0, i), Vector3.one).transform;
                for (int j = 0; j < 40; j++)
                {
                    New("Part", shelf);
                }
            }
            // Inactive so that it does not start to work without a network; it is searched all the same.
            GameObject cloakroom = New("Cloakroom");
            cloakroom.SetActive(false);
            Object.Instantiate(Resources.Load<GameObject>("Prefabs/Players/CC4/Caleb"), cloakroom.transform);

            yield return Enter();
            SceneIsolation isolation = (SceneIsolation)typeof(BranchFocus)
                .GetField("isolation", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(city.GetComponent<BranchFocus>());
            Assert.That(isolation.HiddenRenderers, Is.GreaterThan(500));
            const int calls = 500;
            int passes = 0;
            double sum = 0;
            List<double> durations = new();
            for (int i = 0; i < calls; i++)
            {
                System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
                passes += isolation.Search(0.3) ? 1 : 0;
                durations.Add(stopwatch.Elapsed.TotalMilliseconds);
                sum += durations[^1];
                if (i % 20 == 0)
                {
                    yield return null;
                }
            }
            durations.Sort();
            Debug.Log($"Search: {sum / calls:F2} ms on average, {durations[^1]:F2} ms at most, {passes} passes.\n");
            Assert.That(passes, Is.GreaterThan(1));
            Assert.That(sum / calls, Is.LessThan(1));
            // Not the maximum: another program may interrupt this one once.
            Assert.That(durations[calls * 99 / 100], Is.LessThan(3));
            yield return Leave();
        }

        /// <summary>
        /// A building that can be seen is hit by the ray of the mouse from all sides and at
        /// all distances, where the reach in the room does not suffice.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        [Timeout(120000)]
        public IEnumerator EveryVisibleBuildingCanBeClicked()
        {
            // As in a real city, whose ground is a node, too; it limits how far one can zoom out.
            cityObject.tag = Tags.Node;
            building.AddComponent<InteractableGraphElement>();
            building.layer = Layers.InteractableGraphObjects;
            typeof(BranchCity).GetProperty(nameof(BranchCity.BranchFileNodes), BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(city, new List<GameObject>() { building });
            yield return Enter();
            // Beneath the window, nothing can be clicked.
            space.CloseWindow(window);
            // Hovering would be told to the other players, but there is no network.
            playerCamera.eventMask = 0;
            yield return null;
            OrbitCamera orbit = (OrbitCamera)typeof(BranchFocus)
                .GetField("orbit", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(city.GetComponent<BranchFocus>());
            int beyondRoomReach = 0;
            // Zooming out from the nearest to the farthest distance.
            for (int i = 0; i < 20; i++)
            {
                orbit.Zoom(1);
            }
            for (int step = 0; step < 10; step++)
            {
                for (int yaw = 0; yaw < 4; yaw++)
                {
                    orbit.Press(Vector2.zero, 1);
                    // The way of the first movement does not count.
                    orbit.Move(new Vector2(2, 0));
                    orbit.Move(new Vector2(300, 40 * (yaw % 2 == 0 ? 1 : -1)));
                    orbit.Release();
                    yield return null;
                    yield return null;
                    Vector3 onScreen = playerCamera.WorldToScreenPoint(building.transform.position);
                    yield return MoveMouse(new MouseState { position = onScreen });
                    Assert.That(Raycasting.RaycastInteractableObjectBase(out RaycastHit hit, out InteractableObjectBase found), Is.True,
                                $"At a distance of {orbit.Distance}");
                    Assert.That(found.gameObject, Is.EqualTo(building));
                    beyondRoomReach += hit.distance > Raycasting.InteractionRadius ? 1 : 0;
                }
                for (int i = 0; i < 4; i++)
                {
                    orbit.Zoom(-1);
                }
            }
            Assert.That(beyondRoomReach, Is.GreaterThan(0));
            yield return Leave();
            Assert.That(Raycasting.InteractableReach, Is.EqualTo(Raycasting.InteractionRadius));
        }

        /// <summary>
        /// Everything else is back if the camera is destroyed first, as it may be when Play mode
        /// is stopped. An exception would make the test fail.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ReturnsWhenTheCameraIsDestroyed()
        {
            yield return Enter();
            Object.Destroy(playerCamera.gameObject);
            yield return null;
            yield return null;
            Assert.That(BranchFocus.IsShown(city), Is.False);
            Assert.That(furniture.GetComponent<Renderer>().forceRenderingOff, Is.False);
            Assert.That(Raycasting.InteractableReach, Is.EqualTo(Raycasting.InteractionRadius));
        }

        /// <summary>
        /// The view gets along without the event system, which is gone first when Play mode is
        /// stopped. An exception would make the test fail.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator EventSystemMayBeGone()
        {
            yield return Enter();
            EventSystem eventSystem = EventSystem.current;
            eventSystem.enabled = false;
            Assert.That(EventSystem.current, Is.Null);
            yield return null;
            yield return null;
            Assert.That(Phase(), Is.EqualTo(FocusPhase.Focus));
            eventSystem.enabled = true;
            yield return Leave();
        }

        /// <summary>
        /// The window is narrow and high as long as the view is shown.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator WindowIsNarrow()
        {
            DynamicPanels.Panel panel = window.Window.GetComponentInParent<DynamicPanels.Panel>();
            Vector2 size = panel.Size;
            yield return Enter();
            Vector2 screen = panel.Canvas.Size;
            Assert.That(panel.Size.x, Is.LessThanOrEqualTo(Mathf.Max(0.3f * screen.x, panel.MinSize.x) + 0.5f));
            Assert.That(panel.Size.y, Is.GreaterThan(0.9f * screen.y));
            yield return Leave();
            Assert.That(panel.Size, Is.EqualTo(size));
        }

        #region Helpers

        /// <summary>
        /// Enters the view.
        /// </summary>
        /// <returns>Enumerator to wait until the camera has arrived.</returns>
        private IEnumerator Enter()
        {
            Assert.That(BranchFocus.Obstacle(city), Is.Null);
            BranchFocus.Enter(city);
            yield return Until(FocusPhase.Focus);
        }

        /// <summary>
        /// Leaves the view.
        /// </summary>
        /// <returns>Enumerator to wait until the camera is back.</returns>
        private IEnumerator Leave()
        {
            BranchFocus.Leave(city);
            yield return Until(FocusPhase.Room);
        }

        /// <summary>
        /// Waits for a phase.
        /// </summary>
        /// <param name="phase">The phase.</param>
        /// <returns>Enumerator to wait.</returns>
        private IEnumerator Until(FocusPhase phase)
        {
            float end = Time.realtimeSinceStartup + timeout;
            yield return null;
            while (Phase() != phase && Time.realtimeSinceStartup < end)
            {
                yield return null;
            }
            Assert.That(Phase(), Is.EqualTo(phase));
        }

        /// <summary>
        /// The current phase of the view.
        /// </summary>
        /// <returns>The phase.</returns>
        private FocusPhase Phase() => city.GetComponent<BranchFocus>().Phase;

        /// <summary>
        /// Presses and releases a key.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>Enumerator to wait until it is released.</returns>
        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        /// <summary>
        /// Changes the state of the mouse.
        /// </summary>
        /// <param name="state">The new state.</param>
        /// <returns>Enumerator to wait until it has been noticed.</returns>
        private IEnumerator MoveMouse(MouseState state)
        {
            InputSystem.QueueStateEvent(mouse, state);
            yield return null;
            yield return null;
        }

        /// <summary>
        /// Gives the city a second file, two authors with spheres and lines, a summary and a conflict.
        /// </summary>
        /// <returns>The spheres.</returns>
        private AuthorSphere[] AddAuthors()
        {
            GameObject second = Cube("src/Other.cs", cityObject.transform, new Vector3(-0.8f, 1, -0.5f), 0.2f * Vector3.one);
            second.tag = Tags.Node;
            GameObject directory = Cube("src", cityObject.transform, new Vector3(0, 0.91f, 0), new Vector3(2, 0.01f, 2));
            directory.tag = Tags.Node;
            building.transform.SetParent(directory.transform, true);
            second.transform.SetParent(directory.transform, true);

            Material material = MaterialsFactory.New(MaterialsFactory.ShaderType.PortalFree, Color.red);
            string[] authors = { "Anna <anna@example.org>", "Ben <ben@example.org>" };
            AuthorSphere[] spheres = new AuthorSphere[2];
            for (int i = 0; i < 2; i++)
            {
                GameObject sphere = AuthorSphere.CreateAuthor(cityObject, new FileAuthor(authors[i]), material, new Vector3(i, 3, 1));
                created.Add(sphere);
                spheres[i] = sphere.GetComponent<AuthorSphere>();
            }
            AddLine(spheres[0], building, material);
            AddLine(spheres[0], second, material);
            AddLine(spheres[1], second, material);
            Dictionary<string, IReadOnlyList<string>> authorsByFile = new()
            {
                [building.name] = new[] { authors[0] },
                [second.name] = authors
            };
            SetField("branchSummary", new BranchSummary("origin/a", "1", "origin/master", "2", isDefault: false, aheadBy: 1, behindBy: 0,
                                                        new[] { building.name, second.name }, fileCount: 2, linesAdded: 7, linesDeleted: 2,
                                                        authors, authorsByFile, fromCache: false, TimeSpan.Zero,
                                                        new Dictionary<string, (int, int)>
                                                        {
                                                            [building.name] = (3, 1),
                                                            [second.name] = (4, 1)
                                                        }));
            SetFiles(building, second);
            return spheres;
        }

        /// <summary>
        /// Draws a line as the city does it.
        /// </summary>
        /// <param name="sphere">The sphere of the author.</param>
        /// <param name="file">The file.</param>
        /// <param name="material">The material.</param>
        private void AddLine(AuthorSphere sphere, GameObject file, Material material)
        {
            New($"Line to {file.name}", cityObject.transform).AddComponent<BranchViewEdge>()
                .Draw(sphere.transform, file, 0.02f, material);
        }

        /// <summary>
        /// Tells the city which files the branch has, as if it had shown it anew.
        /// </summary>
        /// <param name="files">The files.</param>
        private void SetFiles(params GameObject[] files)
        {
            typeof(BranchCity).GetProperty(nameof(BranchCity.BranchFileNodes), BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(city, new List<GameObject>(files));
        }

        /// <summary>
        /// How the city looks: colors, spheres and lines.
        /// </summary>
        /// <returns>The state.</returns>
        private string Look()
        {
            List<string> lines = new();
            foreach (Renderer renderer in cityObject.GetComponentsInChildren<Renderer>(true))
            {
                Transform place = renderer.transform;
                lines.Add($"{renderer.name} {renderer.sharedMaterial.GetInstanceID()} {(renderer.sharedMaterial.HasProperty("_Color") ? renderer.sharedMaterial.color : default)} "
                          + $"{renderer.HasPropertyBlock()} {renderer.forceRenderingOff} {place.localPosition:R} {place.localScale:R}");
                if (renderer is LineRenderer line)
                {
                    lines.Add($"  {line.startWidth:R} {line.endWidth:R} {line.startColor} {line.endColor} "
                              + $"{line.GetPosition(0):F4} {line.GetPosition(1):F4}");
                }
            }
            return string.Join("\n", lines);
        }

        /// <summary>
        /// The names shown currently.
        /// </summary>
        /// <returns>The names.</returns>
        private static List<string> Names()
        {
            return GameObject.Find("FocusLabels").GetComponentsInChildren<CanvasGroup>().Where(label => label.alpha > 0)
                .Select(label => label.GetComponentInChildren<TextMeshProUGUI>().text).ToList();
        }

        /// <summary>
        /// Everything the view changes, as a text.
        /// </summary>
        /// <param name="withCity">Whether to include the city, its cursor and its window.</param>
        /// <param name="withWindow">Whether to include the objects of the UI.</param>
        /// <returns>The text.</returns>
        private string Snapshot(bool withCity = true, bool withWindow = true)
        {
            List<string> lines = new()
            {
                $"{playerCamera.transform.localPosition:R} {playerCamera.transform.localRotation:R}",
                $"{playerCamera.clearFlags} {playerCamera.backgroundColor} {playerCamera.fieldOfView:R}",
                $"{playerCamera.nearClipPlane:R} {playerCamera.farClipPlane:R}",
                $"{playerCamera.useOcclusionCulling} {playerCamera.eventMask}",
                $"{playerCamera.projectionMatrix} {Raycasting.InteractableReach}",
                $"{LocalPlayer.Instance.transform.position:R} {LocalPlayer.Instance.transform.rotation:R}",
                $"{SEEInput.SelectionEnabled} {SEEInput.KeyboardShortcutsEnabled} {GameObject.Find("FocusReminder") == null}"
            };
            foreach (GameObject gameObject in created)
            {
                if (gameObject == null || !withCity && (gameObject == cityObject || gameObject == building))
                {
                    continue;
                }
                lines.Add($"{gameObject.name} {gameObject.layer} {gameObject.activeSelf} {gameObject.transform.position:R}");
                foreach (Component component in gameObject.GetComponents<Component>())
                {
                    if (component is Renderer renderer)
                    {
                        lines.Add($"  {renderer.enabled} {renderer.forceRenderingOff}");
                    }
                    // The component of the view itself stays, but does nothing.
                    else if (component is Behaviour behaviour and not BranchFocus)
                    {
                        lines.Add($"  {behaviour.GetType().Name} {behaviour.enabled}");
                    }
                }
            }
            if (withCity && withWindow)
            {
                RectTransform panel = window.Window.GetComponentInParent<DynamicPanels.Panel>().RectTransform;
                lines.Add($"{panel.anchoredPosition:R} {panel.sizeDelta:R}");
            }
            return string.Join("\n", lines);
        }

        /// <summary>
        /// Creates a game object to be destroyed after the test.
        /// </summary>
        /// <param name="name">Its name.</param>
        /// <param name="parent">Its parent; may be null.</param>
        /// <returns>The game object.</returns>
        private GameObject New(string name, Transform parent = null)
        {
            GameObject result = new(name);
            result.transform.SetParent(parent, false);
            created.Add(result);
            return result;
        }

        /// <summary>
        /// Creates a visible box to be destroyed after the test.
        /// </summary>
        /// <param name="name">Its name.</param>
        /// <param name="parent">Its parent; may be null.</param>
        /// <param name="position">Its position in the world.</param>
        /// <param name="size">Its size in the world.</param>
        /// <returns>The box.</returns>
        private GameObject Cube(string name, Transform parent, Vector3 position, Vector3 size)
        {
            GameObject result = GameObject.CreatePrimitive(PrimitiveType.Cube);
            result.name = name;
            result.transform.position = position;
            result.transform.localScale = size;
            result.transform.SetParent(parent, true);
            created.Add(result);
            return result;
        }

        /// <summary>
        /// Sets a private field of the city.
        /// </summary>
        /// <param name="name">The name of the field.</param>
        /// <param name="value">The value.</param>
        private void SetField(string name, object value)
        {
            typeof(BranchCity).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(city, value);
        }

        #endregion
    }
}
