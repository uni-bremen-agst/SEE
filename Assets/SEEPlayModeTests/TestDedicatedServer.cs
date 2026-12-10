using NUnit.Framework;
using SEE.Cities;
using SEE.Game;
using SEE.UserSettings;
using SEE.Utils;
using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using SEE.Game.Drawable;
using SEE.Game.Drawable.Configurations;
using SEE.Game.Drawable.Line;
using SEE.Game.Drawable.ValueHolders;
using SEE.Net.Actions.Drawable;
using System.Linq;

namespace SEE.Net
{
    /// <summary>
    /// Regression tests for dedicated server startup, shutdown and restart without local player input.
    /// Also verifies drawable action processing without a local camera.
    /// </summary>
    internal class TestDedicatedServer : TestSEEGame
    {
        /// <inheritdoc/>
        protected override bool StartAsDedicatedServer => true;

        /// <summary>
        /// Verifies that a dedicated server has no local player, supports GUI queries without an event system,
        /// and releases its network state before restarting.
        /// </summary>
        /// <returns>An enumerator that runs and verifies two independent server sessions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDedicatedServerRestart()
        {
            yield return AssertServerReady();
            NetworkManager previousManager = NetworkManager.Singleton;
            ActionNetwork previousActionNetwork = Network.ActionNetworkInst;

            yield return TearDown();

            Assert.That(previousManager == null, Is.True, "The previous network manager survived teardown.");
            Assert.That(previousActionNetwork == null, Is.True, "The previous action network survived teardown.");
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True,
                        "The previous action network reference was not cleared.");
            Assert.That(Network.NetworkActionList, Is.Empty, "The previous action history was not cleared.");
            Assert.That(LocalPlayer.Instance == null, Is.True, "A local player remains after shutdown.");

            yield return SetUp();
            yield return AssertServerReady();
            Assert.That(ReferenceEquals(NetworkManager.Singleton, previousManager), Is.False);
            Assert.That(ReferenceEquals(Network.ActionNetworkInst, previousActionNetwork), Is.False);
        }

        /// <summary>
        /// Verifies that a dedicated server processes line creation, updates and scaling without a camera.
        /// Checks that the resulting configuration retains the data required for drawable synchronization.
        /// </summary>
        /// <returns>An enumerator that waits for the server and exercises the drawable actions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestDrawableActionsWithoutCamera()
        {
            yield return AssertServerReady();
            Assert.That(Camera.main == null, Is.True, "The test requires no main camera.");

            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null);
            Assert.That(surface != null, Is.True, "No initialized drawable surface was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            string parentName = GameFinder.GetDrawableSurfaceParentName(surface);
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            Vector3[] positions = { Vector3.zero, new Vector3(0.1f, 0f, 0f), new Vector3(0.1f, 0.1f, 0f) };
            LineConf configuration = new()
            {
                ID = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N"),
                Position = Vector3.zero,
                EulerAngles = Vector3.zero,
                Scale = Vector3.one,
                OrderInLayer = holder.OrderInLayer,
                AssociatedPage = holder.CurrentPage,
                RendererPositions = positions,
                OriginalStartAnchor = positions[0],
                OriginalEndAnchor = positions[2],
                Loop = true,
                ColorKind = ColorKind.Monochrome,
                PrimaryColor = Color.red,
                Thickness = 0.005f,
                LineKind = LineKind.Solid,
                Tiling = 1f,
                FillOutStatus = true,
                FillOutColor = Color.blue,
                LineCapStart = LineCapConf.CreateNone(),
                LineCapEnd = LineCapConf.CreateNone()
            };

            try
            {
                // Simulate an action requested by a remote client without starting another network process.
                DrawNetAction drawAction = new(surface.name, parentName, configuration) { Requester = 1 };
                drawAction.ExecuteOnServer();
                GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID);
                Assert.That(line != null, Is.True, "The server did not create the line.");
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);

                configuration.RendererPositions[1] = new Vector3(0.2f, 0f, 0f);
                drawAction.ExecuteOnServer();
                Assert.That(GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID), Is.SameAs(line));

                Vector3 scale = new(2f, 2f, 1f);
                ScaleNetAction scaleAction = new(surface.name, parentName, configuration.ID, scale) { Requester = 1 };
                scaleAction.ExecuteOnServer();

                LineConf restored = LineConf.GetLine(line);
                Assert.That(restored, Is.Not.Null);
                Assert.That(restored.RendererPositions, Is.EqualTo(configuration.RendererPositions));
                Assert.That(restored.Scale, Is.EqualTo(scale));
                Assert.That(restored.Loop, Is.True);
                Assert.That(restored.PrimaryColor, Is.EqualTo(Color.red));
                Assert.That(restored.Thickness, Is.EqualTo(configuration.Thickness));
                Assert.That(restored.FillOutStatus, Is.True);
                Assert.That(restored.FillOutColor, Is.EqualTo(Color.blue));
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);
                Assert.That(LogAssert.ignoreFailingMessages, Is.False);
            }
            finally
            {
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies that finishing a freehand drawing on the server synchronizes its pivot, renderer positions,
        /// and original anchors without a local camera.
        /// </summary>
        /// <returns>An enumerator that waits for the server and checks the freehand drawing actions.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator TestFreehandDrawingPivotSynchronization()
        {
            yield return AssertServerReady();
            Assert.That(Camera.main == null, Is.True);

            GameObject surface = GameObject.FindGameObjectsWithTag(Tags.Drawable)
                .FirstOrDefault(candidate => candidate.GetComponent<DrawableHolder>() != null);
            Assert.That(surface != null, Is.True, "No initialized drawable surface was found.");
            DrawableHolder holder = surface.GetComponent<DrawableHolder>();
            string parentName = GameFinder.GetDrawableSurfaceParentName(surface);
            int previousMaxOrder = ValueHolder.MaxOrderInLayer;
            Vector3[] positions = { new(0.1f, 0.1f, 0f), new(0.3f, 0.2f, 0f), new(0.4f, 0.4f, 0f) };
            LineConf configuration = new()
            {
                ID = ValueHolder.LinePrefix + System.Guid.NewGuid().ToString("N"),
                Position = new Vector3(0f, 0f, -0.01f),
                EulerAngles = Vector3.zero,
                Scale = Vector3.one,
                OrderInLayer = holder.OrderInLayer,
                AssociatedPage = holder.CurrentPage,
                RendererPositions = new Vector3[] { positions[0] },
                OriginalStartAnchor = positions[0],
                OriginalEndAnchor = positions[0],
                ColorKind = ColorKind.Monochrome,
                PrimaryColor = Color.red,
                Thickness = 0.005f,
                LineKind = LineKind.Solid,
                Tiling = 1f,
                LineCapStart = LineCapConf.CreateNone(),
                LineCapEnd = LineCapConf.CreateNone(),
                FreehandLine = true
            };

            try
            {
                DrawNetAction drawAction = new(surface.name, parentName, configuration) { Requester = 1 };
                drawAction.ExecuteOnServer();
                GameObject line = GameFinder.FindAttachedOrLocalDescendant(surface, configuration.ID);
                Assert.That(line != null, Is.True, "The server did not create the line.");
                for (int i = 1; i < positions.Length; i++)
                {
                    DrawingNetAction pointAction = new(surface.name, parentName, configuration.ID, positions[i], i)
                    { Requester = 1 };
                    pointAction.ExecuteOnServer();
                }

                DrawingFinishNetAction finishAction = new(surface.name, parentName, configuration.ID, false, null)
                { Requester = 1 };
                finishAction.ExecuteOnServer();

                LineConf finished = LineConf.GetLine(line);
                Vector3 expectedPivot = configuration.Position + positions[1];
                Assert.That(Vector3.Distance(finished.Position, expectedPivot), Is.LessThan(0.0001f));
                Assert.That(finished.RendererPositions.Length, Is.EqualTo(positions.Length));
                for (int i = 0; i < positions.Length; i++)
                {
                    Vector3 expected = positions[i] - positions[1];
                    Assert.That(Vector3.Distance(finished.RendererPositions[i], expected), Is.LessThan(0.0001f));
                }
                Assert.That(finished.OriginalStartAnchor, Is.EqualTo(finished.RendererPositions[0]));
                Assert.That(finished.OriginalEndAnchor, Is.EqualTo(finished.RendererPositions[2]));
                Assert.That(finished.FreehandLine, Is.True);
                Assert.That(line.GetComponent<MeshCollider>().sharedMesh == null, Is.True);
            }
            finally
            {
                ValueHolder.MaxOrderInLayer = previousMaxOrder;
            }
        }

        /// <summary>
        /// Verifies the server role, spawned network objects and absence of local player input.
        /// Exercises the GUI query with desktop input and no event system to cover the original exception.
        /// </summary>
        /// <returns>An enumerator that waits for server initialization and verifies its state.</returns>
        private static IEnumerator AssertServerReady()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null, Is.True, "The network manager is missing.");
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }

            Assert.That(manager.IsServer && !manager.IsClient && !manager.IsHost, Is.True);
            Assert.That(manager.IsListening && !manager.ShutdownInProgress, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.Zero, "The test requires an isolated server.");
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);
            Assert.That(Network.ActionNetworkInst.NetworkManager, Is.SameAs(manager));
            Assert.That(UserSetting.Instance.InputType, Is.EqualTo(PlayerInputType.None));
            Assert.That(LocalPlayer.Instance == null, Is.True, "The server spawned a local player.");
            foreach (NetworkObject networkObject in Object.FindObjectsByType<NetworkObject>(FindObjectsSortMode.None))
            {
                Assert.That(networkObject.IsSpawned && networkObject.IsPlayerObject, Is.False,
                            "A player object was spawned without a client.");
            }
            Assert.That(Object.FindObjectsByType<CitySelectionManager>(FindObjectsSortMode.None), Is.Not.Empty);
            Assert.That(EventSystem.current == null, Is.True, "The test requires no event system.");

            UserSetting settings = UserSetting.Instance;
            PlayerInputType previousInputType = settings.InputType;
            try
            {
                settings.InputType = PlayerInputType.DesktopPlayer;
                Assert.That(Raycasting.IsMouseOverGUI(), Is.False);
            }
            finally
            {
                settings.InputType = previousInputType;
            }

            // Allow the city selection components to run their regular updates without a local player.
            float observationDeadline = Time.realtimeSinceStartup + 1f;
            while (Time.realtimeSinceStartup < observationDeadline)
            {
                yield return null;
            }
            Assert.That(LocalPlayer.Instance == null, Is.True);
            Assert.That(manager.IsListening, Is.True);
            // The test runner must still fail on unexpected errors, assertions and exceptions.
            Assert.That(LogAssert.ignoreFailingMessages, Is.False);
        }
    }
}
