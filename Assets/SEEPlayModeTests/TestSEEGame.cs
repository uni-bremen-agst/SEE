using Michsky.MUIP;
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using SEE.Extensions;
using SEE.Game.City;
using SEE.Tools.OpenTelemetry;
using SEE.UI;
using SEE.UI.RuntimeConfigMenu;
using SEE.UserSettings;

/// <summary>
/// Tests for SEE networking.
/// </summary>
namespace SEE.Net
{
    /// <summary>
    /// Starts a host through the opening menu before each derived play-mode test.
    /// </summary>
    internal class TestSEEGame
    {
        /// <summary>
        /// The scene containing the opening menu.
        /// </summary>
        private const string startScene = "SEEStart";

        /// <summary>
        /// The scene loaded when a host starts successfully.
        /// </summary>
        private const string worldScene = "SEENewWorld";

        /// <summary>
        /// The scene loaded to unload the test's world scene.
        /// </summary>
        private const string emptyScene = "Empty";

        /// <summary>
        /// The runtime server port override that the opening menu must preserve.
        /// </summary>
        private const string serverPortVariable = "SEE_SERVER_PORT";

        /// <summary>
        /// The path of the host navigation button relative to the opening-menu canvas.
        /// </summary>
        private const string hostNavigationPath = "Home/Sidebar/HostButton";

        /// <summary>
        /// The path of the startup action relative to the opening-menu canvas.
        /// </summary>
        private const string hostButtonPath = "Connection/StarthostingButton";

        /// <summary>
        /// Network environment overrides to restore after the fixture.
        /// </summary>
        private readonly Dictionary<string, string> originalEnvironment = new();

        /// <summary>The backend identity that was active before the test.</summary>
        private string originalServerId;

        /// <summary>The network action history that was active before the test.</summary>
        private List<string> originalNetworkActions;

        /// <summary>
        /// The temporary settings file used by the current test.
        /// </summary>
        private string temporaryConfigPath;

        /// <summary>
        /// The persistent network manager created by this test's startup scene.
        /// </summary>
        private NetworkManager networkManager;

        /// <summary>The scene containing objects that survive ordinary scene transitions.</summary>
        private Scene persistentScene;

        /// <summary>The persistent objects owned by the runner before this test loaded its scenes.</summary>
        private HashSet<GameObject> originalPersistentRoots;

        /// <summary>
        /// Whether the fixture starts a dedicated server instead of a host.
        /// </summary>
        protected virtual bool StartAsDedicatedServer => false;

        /// <summary>
        /// Prevents backend sync from clearing the multiplayer cache and isolates the host's network actions.
        /// </summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            originalServerId = Network.ServerId;
            originalNetworkActions = Network.NetworkActionList;
            if (!Application.isEditor && System.Environment.GetCommandLineArgs()
                .Any(argument => argument is "--id" or "--host" or "--password" or "--port" or "--launch-as-server"))
            {
                Assert.Ignore("Player network arguments override the isolated host settings.");
            }

            foreach (string variable in new[] { serverPortVariable, "SEE_SERVER_ID", "SEE_BACKEND_API", "SEE_SERVER_PASSWORD" })
            {
                originalEnvironment[variable] = System.Environment.GetEnvironmentVariable(variable);
                System.Environment.SetEnvironmentVariable(variable, variable == serverPortVariable ? "0" : null);
            }
            Network.ServerId = null;
            Network.NetworkActionList = new();
            SceneManager.sceneLoaded += ConfigureStartScene;
        }

        /// <summary>
        /// Configures the test's settings before the opening menu is built.
        /// </summary>
        /// <param name="scene">The loaded scene.</param>
        /// <param name="_">The unused loading mode.</param>
        private void ConfigureStartScene(Scene scene, LoadSceneMode _)
        {
            if (scene.name != startScene)
            {
                return;
            }

            networkManager = NetworkManager.Singleton;
            UserSetting settings = UserSetting.Instance;
            settings.ConfigPath = new(temporaryConfigPath);
            settings.InputType = PlayerInputType.DesktopPlayer;
            settings.Telemetry.Mode = TelemetryMode.Disabled;
            settings.VoiceChat = VoiceChatSystems.None;
            settings.Network.GameScene = worldScene;
            settings.Network.ServerIP4Address = "127.0.0.1";
            settings.Network.ServerPort = 7777;
            settings.Network.BackendServerAPI = string.Empty;
            settings.Network.RoomPassword = string.Empty;
        }

        /// <summary>
        /// Opens the start scene, starts the selected network role and waits for the world.
        /// Hosts are started through the opening menu, dedicated servers through the network configuration.
        /// </summary>
        /// <returns>An enumerator that waits for the menu, network startup and scene transition.</returns>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            GameObject sceneProbe = new("SEE host test ownership");
            Object.DontDestroyOnLoad(sceneProbe);
            persistentScene = sceneProbe.scene;
            originalPersistentRoots = new(persistentScene.GetRootGameObjects());
            originalPersistentRoots.Remove(sceneProbe);
            Object.Destroy(sceneProbe);
            temporaryConfigPath = Path.GetTempFileName();

            // Hide legacy preferences until the menu has initialized to avoid changing the window or
            // migrating user data.
            Dictionary<string, int> displayPreferences = new();
            OpeningMenuView menu = null;
            try
            {
                foreach (string key in new[]
                         {
                             OpeningMenuDisplaySettings.WidthKey,
                             OpeningMenuDisplaySettings.HeightKey,
                             OpeningMenuDisplaySettings.ModeKey
                         })
                {
                    if (PlayerPrefs.HasKey(key))
                    {
                        displayPreferences.Add(key, PlayerPrefs.GetInt(key));
                        PlayerPrefs.DeleteKey(key);
                    }
                }

                SceneManager.LoadScene(startScene, LoadSceneMode.Single);
                float menuDeadline = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < menuDeadline)
                {
                    menu = Object.FindAnyObjectByType<OpeningMenuView>();
                    if (SceneManager.GetActiveScene().name == startScene && menu != null && menu.IsReady)
                    {
                        break;
                    }
                    yield return null;
                }
            }
            finally
            {
                foreach (KeyValuePair<string, int> preference in displayPreferences)
                {
                    PlayerPrefs.SetInt(preference.Key, preference.Value);
                }
            }

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(startScene), "The start scene did not load.");
            Assert.That(menu != null && menu.IsReady, Is.True, "The main menu did not finish loading.");
            Assert.That(networkManager != null, Is.True,
                        $"There is no {nameof(NetworkManager)} in scene {startScene}.");

            bool dedicatedServer = StartAsDedicatedServer;
            bool? serverStarted = null;
            string serverMessage = null;
            if (!dedicatedServer)
            {
                PressButton(hostNavigationPath);
                yield return null;
            }
            Assert.That(Network.ServerId, Is.Null.Or.Empty, "A backend identity was supplied before startup.");
            Assert.That(UserSetting.Instance.Network.BackendServerAPI, Is.Empty, "The network must start offline.");

            if (dedicatedServer)
            {
                // Release the menu preview because dedicated servers bypass the regular menu startup.
                menu.SetVisible(false);
                UserSetting.Instance.InputType = PlayerInputType.DesktopPlayer;
                UserSetting.Instance.Network.StartServer((success, message) =>
                {
                    serverStarted = success;
                    serverMessage = message;
                });
            }
            else
            {
                PressButton(hostButtonPath);
            }

            float worldDeadline = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < worldDeadline && serverStarted != false
                   && (SceneManager.GetActiveScene().name != worldScene || networkManager == null
                       || !networkManager.IsServer || networkManager.IsClient == dedicatedServer
                       || !networkManager.IsListening || networkManager.ShutdownInProgress
                       || (dedicatedServer ? serverStarted != true : networkManager.LocalClient.PlayerObject == null)))
            {
                yield return null;
            }

            if (dedicatedServer)
            {
                Assert.That(serverStarted, Is.True, serverMessage);
            }
            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(worldScene), "The game scene did not load.");
            Assert.That(networkManager != null, Is.True, "The NetworkManager was destroyed during startup.");
            Assert.That(networkManager.IsServer, Is.True, "The server did not start.");
            Assert.That(networkManager.IsClient, Is.EqualTo(!dedicatedServer), "Unexpected local client state.");
            Assert.That(networkManager.IsHost, Is.EqualTo(!dedicatedServer), "Unexpected network role.");
            Assert.That(networkManager.IsListening, Is.True, "The network is not listening.");
            Assert.That(networkManager.ShutdownInProgress, Is.False, "The network is shutting down.");

            yield return WaitForWorldInitialization();
        }

        /// <summary>
        /// Lets the world's startup work complete before a test can shut down the scene.
        /// </summary>
        /// <returns>An enumerator waiting for the runtime controls and pre-drawn cities.</returns>
        private static IEnumerator WaitForWorldInitialization()
        {
            RuntimeConfigMenu runtimeConfig = Object.FindAnyObjectByType<RuntimeConfigMenu>();
            SEECity[] drawnCities = Object.FindObjectsByType<SEECity>(FindObjectsSortMode.None)
                .Where(city => city.GetType() == typeof(SEECity) && city.gameObject.IsCodeCityDrawn()).ToArray();

            float deadline = Time.realtimeSinceStartup + 30f;
            while (((runtimeConfig != null && !runtimeConfig.TryGetComponent<RuntimeTabMenu>(out _))
                    || drawnCities.Any(city => city.LoadedGraph == null))
                   && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (runtimeConfig != null)
            {
                Assert.That(runtimeConfig.GetComponent<RuntimeTabMenu>(), Is.Not.Null, "The runtime configuration menu did not initialize.");
            }
            Assert.That(drawnCities.All(city => city.LoadedGraph != null), Is.True, "A drawn code city did not finish loading.");

            // The new tab components start on the next frame and then yield once before updating their controls.
            yield return null;
            yield return null;
        }

        /// <summary>
        /// Shuts down the network, unloads the test scene and releases test-owned persistent objects.
        /// Keeps the network manager and user settings available until scene unloading has completed.
        /// Removes the temporary settings file.
        /// </summary>
        /// <returns>An enumerator that waits for network shutdown and the empty scene.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            bool shutdownCompleted = true;
            try
            {
                if (networkManager != null)
                {
                    if (networkManager.IsListening)
                    {
                        networkManager.Shutdown();
                    }

                    float shutdownDeadline = Time.realtimeSinceStartup + 10f;
                    while (networkManager != null && networkManager.ShutdownInProgress
                           && Time.realtimeSinceStartup < shutdownDeadline)
                    {
                        yield return null;
                    }

                    shutdownCompleted = networkManager == null || (!networkManager.ShutdownInProgress
                        && !networkManager.IsListening && !networkManager.IsClient && !networkManager.IsServer);
                }
            }
            finally
            {
                SceneManager.LoadScene(emptyScene, LoadSceneMode.Single);
            }

            float emptySceneDeadline = Time.realtimeSinceStartup + 30f;
            while (SceneManager.GetActiveScene().name != emptyScene && Time.realtimeSinceStartup < emptySceneDeadline)
            {
                yield return null;
            }
            yield return null;

            // Scene objects must complete their destruction before the persistent network manager is destroyed.
            if (networkManager != null)
            {
                Object.Destroy(networkManager.gameObject);
                yield return null;
            }

            if (persistentScene.IsValid() && originalPersistentRoots != null)
            {
                // Release services such as FACSvatar, preserving objects owned by the runner.
                foreach (GameObject root in persistentScene.GetRootGameObjects())
                {
                    if (root != null && !originalPersistentRoots.Contains(root))
                    {
                        Object.Destroy(root);
                    }
                }
                yield return null;
            }

            if (temporaryConfigPath != null)
            {
                File.Delete(temporaryConfigPath);
                temporaryConfigPath = null;
            }

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(emptyScene), "The test scene was not unloaded.");
            Assert.That(shutdownCompleted, Is.True, "The network did not shut down before unloading the test scene.");
            Assert.That(networkManager == null, Is.True, "The persistent networkManager was not destroyed.");
            Assert.That(NetworkManager.Singleton == null, Is.True, "A NetworkManager remains after test teardown.");
        }

        /// <summary>
        /// Unregisters the settings callback and restores network state and environment overrides.
        /// </summary>
        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            SceneManager.sceneLoaded -= ConfigureStartScene;
            Network.ServerId = originalServerId;
            Network.NetworkActionList = originalNetworkActions;
            foreach (KeyValuePair<string, string> variable in originalEnvironment)
            {
                System.Environment.SetEnvironmentVariable(variable.Key, variable.Value);
            }
        }

        /// <summary>
        /// Submits the active button at the given path through Unity's event system.
        /// </summary>
        /// <param name="buttonPath">The button wrapper path relative to the opening-menu canvas.</param>
        private static void PressButton(string buttonPath)
        {
            OpeningMenuView menu = Object.FindAnyObjectByType<OpeningMenuView>();
            Assert.That(menu, Is.Not.Null, "The opening menu has not initialized.");
            Canvas menuCanvas = menu.GetComponentInChildren<Canvas>();
            Assert.That(menuCanvas, Is.Not.Null, "The opening menu has no active canvas.");
            Transform container = menuCanvas.transform.Find(buttonPath);
            Assert.That(container, Is.Not.Null, $"Button path {buttonPath} was not found.");
            ButtonManager manager = container.GetComponentInChildren<ButtonManager>();
            Assert.That(manager, Is.Not.Null, $"Button path {buttonPath} has no active MUIP button.");
            Assert.That(manager.GetComponent<Button>(), Is.Not.Null, $"Button path {buttonPath} has no submit handler.");
            bool submitted = ExecuteEvents.Execute(manager.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
            Assert.That(submitted, Is.True, $"Button path {buttonPath} did not handle submit.");
        }
    }
}
