using DG.Tweening;
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.Controls.Interactables;
using SEE.Factories;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.Operator;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.Net.Actions;
using SEE.UserSettings;
using SEE.Utils;
using SEE.Controls.ReversibleActions;
using SEE.XR;

namespace SEE.Gizmos
{
    /// <summary>
    /// Verifies hover cleanup through Unity destruction while a real network host is running.
    /// </summary>
    internal sealed class TestCityCursorIntegration : TestSEEGame
    {
        /// <summary>
        /// The temporary city containing the test graph and cursor.
        /// </summary>
        private GameObject cityObject;

        /// <summary>
        /// The temporary representation of the graph element under test.
        /// </summary>
        private GameObject elementObject;

        /// <summary>
        /// Destroys remaining test objects before the base fixture shuts down the network.
        /// </summary>
        /// <returns>An enumerator waiting for destruction of the test objects.</returns>
        [UnityTearDown]
        public IEnumerator TearDownCursor()
        {
            if (elementObject != null)
            {
                Destroyer.Destroy(elementObject);
                yield return null;
            }
            if (cityObject != null)
            {
                Object.Destroy(cityObject);
                yield return null;
            }
            elementObject = null;
            cityObject = null;
        }

        /// <summary>
        /// Verifies destruction of a hovered node that still belongs to its graph.
        /// </summary>
        /// <returns>An enumerator executing the integration scenario.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroyHoveredNode()
        {
            yield return VerifyHoverCleanup(false, false);
        }

        /// <summary>
        /// Verifies destruction of a hovered node after graph removal and threshold tracking.
        /// </summary>
        /// <returns>An enumerator executing the integration scenario.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroyRemovedHoveredNode()
        {
            yield return VerifyHoverCleanup(false, true);
        }

        /// <summary>
        /// Verifies destruction of a hovered edge that still belongs to its graph.
        /// </summary>
        /// <returns>An enumerator executing the integration scenario.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroyHoveredEdge()
        {
            yield return VerifyHoverCleanup(true, false);
        }

        /// <summary>
        /// Verifies destruction of a hovered edge after graph removal and threshold tracking.
        /// </summary>
        /// <returns>An enumerator executing the integration scenario.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroyRemovedHoveredEdge()
        {
            yield return VerifyHoverCleanup(true, true);
        }

        /// <summary>
        /// Verifies that serialized interaction actions resolve a real graph node and update its client-side state.
        /// Replays received actions on an isolated host without requiring a second client or mouse input.
        /// </summary>
        /// <returns>An enumerator waiting for the test city cursor to initialize.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ApplySerializedInteractionActions()
        {
            cityObject = new GameObject("Interaction Network Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 0f;
            Graph graph = new("InteractionNetworkGraph");
            FieldInfo loadedGraph = typeof(SEECity).GetField(
                "loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);
            CityCursor cursor = cityObject.AddComponent<CityCursor>();

            Node node = new() { ID = "InteractionNetworkTest-" + System.Guid.NewGuid().ToString("N") };
            graph.AddNode(node);
            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = node.ID;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            elementObject.GetComponent<Renderer>().material =
                MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;
            Assert.That(cursor.Cursor, Is.Not.Null);
            Assert.That(InteractableObject.Get(node.ID), Is.SameAs(interactable));

            try
            {
                ReplayInteractionAction(new SetHoverNetAction(interactable, (uint)HoverFlag.World));
                Assert.That(interactable.IsHoverFlagSet(HoverFlag.World), Is.True);
                Assert.That(InteractableObject.HoveredObjects, Does.Contain(interactable));
                Assert.That(cursor.Cursor.GetFocusses(), Does.Contain(interactable));

                ReplayInteractionAction(new SetHoverNetAction(interactable, 0));
                Assert.That(interactable.IsHovered, Is.False);
                Assert.That(InteractableObject.HoveredObjects.Contains(interactable), Is.False);
                Assert.That(cursor.Cursor.GetFocusses(), Is.Empty);

                ReplayInteractionAction(new SetSelectNetAction(interactable, true));
                Assert.That(interactable.IsSelected, Is.True);
                Assert.That(InteractableObject.SelectedObjects, Does.Contain(interactable));

                ReplayInteractionAction(new SetSelectNetAction(interactable, false));
                Assert.That(interactable.IsSelected, Is.False);
                Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);

                ReplayInteractionAction(new SetGrabNetAction(interactable, true));
                Assert.That(interactable.IsGrabbed, Is.True);
                Assert.That(InteractableObject.GrabbedObjects, Does.Contain(interactable));
                Assert.That(interactable.IsInteractable(), Is.False);

                ReplayInteractionAction(new SetGrabNetAction(interactable, false));
                Assert.That(interactable.IsGrabbed, Is.False);
                Assert.That(InteractableObject.GrabbedObjects.Contains(interactable), Is.False);
            }
            finally
            {
                if (interactable.IsHovered)
                {
                    interactable.SetHoverFlags(0, false);
                }
                if (interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
                if (interactable.IsGrabbed)
                {
                    interactable.SetGrab(false, false);
                }
            }
        }

        /// <summary>
        /// Verifies that a remote hover-out on another node does not clear the local world hover target.
        /// </summary>
        /// <returns>An enumerator waiting for the test nodes to initialize.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator RemoteHoverOutPreservesLocalWorldHover()
        {
            yield return VerifyLocalWorldHover(false);
        }

        /// <summary>
        /// Verifies that local world hovering works even when a remote player is hovering over the same node.
        /// </summary>
        /// <returns>An enumerator waiting for the test node to initialize.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator LocalWorldHoverWithExistingRemoteHover()
        {
            yield return VerifyLocalWorldHover(true);
        }

        /// <summary>
        /// Replays a remote hover interaction while the local player hovers over a test node.
        /// Verifies that the local world hover target and server-side registration survive a remote hover-out.
        /// </summary>
        /// <param name="sameNode">Whether both players hover over the same node.</param>
        /// <returns>An enumerator waiting for the test objects to initialize.</returns>
        private IEnumerator VerifyLocalWorldHover(bool sameNode)
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);
            ulong localClientId = manager.LocalClientId;
            const ulong remoteClientId = ulong.MaxValue - 1;

            cityObject = new GameObject("Local World Hover Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("LocalWorldHoverGraph");
            FieldInfo loadedGraph = typeof(SEECity).GetField(
                "loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);
            cityObject.AddComponent<CityCursor>();

            string prefix = "LocalWorldHover-" + System.Guid.NewGuid().ToString("N");
            GameObject remoteObject = null;
            try
            {
                InteractableGraphElement local = CreateWorldHoverTestNode(graph, prefix + "-Local", out elementObject);
                InteractableGraphElement remote = sameNode
                    ? local
                    : CreateWorldHoverTestNode(graph, prefix + "-Remote", out remoteObject);
                yield return null;

                SetHoverNetAction remoteHover = new(remote, (uint)HoverFlag.World) { Requester = remoteClientId };
                SetHoverNetAction remoteHoverOut = new(remote, 0) { Requester = remoteClientId };
                if (sameNode)
                {
                    ReplayInteractionAction(remoteHover);
                }

                local.SetHoverFlag(HoverFlag.World, true, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local),
                            "Local world hovering did not establish the local hover target.");
                HashSet<InteractableObject> hovered;
                Assert.That(SetHoverNetAction.HoveredObjects.TryGetValue(localClientId, out hovered)
                            && hovered.Contains(local), Is.True, "The server did not register the local hover.");

                if (!sameNode)
                {
                    ReplayInteractionAction(remoteHover);
                }
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local));

                ReplayInteractionAction(remoteHoverOut);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local),
                            "The remote hover-out cleared the local world hover target.");
                Assert.That(SetHoverNetAction.HoveredObjects.TryGetValue(localClientId, out hovered)
                            && hovered.Contains(local), Is.True);

                local.SetHoverFlag(HoverFlag.World, false, true);
                Assert.That(ReferenceEquals(InteractableObject.HoveredObjectWithWorldFlag, null), Is.True);
                Assert.That(SetHoverNetAction.HoveredObjects.TryGetValue(localClientId, out hovered)
                            && hovered.Contains(local), Is.False,
                            "The server retained the local hover after hover-out.");
            }
            finally
            {
                if (remoteObject != null)
                {
                    Destroyer.Destroy(remoteObject);
                }
            }
        }

        /// <summary>
        /// Creates and registers a test node with an interactable component in the temporary city.
        /// </summary>
        /// <param name="graph">The graph to which the test node is added.</param>
        /// <param name="id">The unique identifier of the test node.</param>
        /// <param name="nodeObject">The created GameObject representing the test node.</param>
        /// <returns>The interactable component of the created node.</returns>
        private InteractableGraphElement CreateWorldHoverTestNode(Graph graph, string id, out GameObject nodeObject)
        {
            Node node = new() { ID = id };
            graph.AddNode(node);
            nodeObject = new GameObject(id) { tag = Tags.Node };
            nodeObject.transform.SetParent(cityObject.transform, false);
            nodeObject.AddComponent<NodeRef>().Value = node;
            GraphElementIDMap.Add(nodeObject);
            return nodeObject.AddComponent<InteractableGraphElement>();
        }

        /// <summary>
        /// Verifies that a remote client's disconnect releases its grabbed node and server-side registration.
        /// Repeated disconnects are harmless, and grabs still owned by another client remain active.
        /// Simulates server disconnect callbacks without starting additional client processes.
        /// </summary>
        /// <returns>An enumerator waiting for network and node initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DisconnectReleasesGrabbedNode()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1));
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Disconnect Grab Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("DisconnectGrabGraph");
            Node node = new() { ID = "DisconnectGrabTest-" + System.Guid.NewGuid().ToString("N") };
            graph.AddNode(node);

            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = node.ID;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            elementObject.GetComponent<Renderer>().material =
                MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;

            if (interactable == null)
            {
                throw new AssertionException("The test node was not created.");
            }

            const ulong disconnectedClient = ulong.MaxValue - 1;
            const ulong remainingClient = ulong.MaxValue - 2;
            Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(disconnectedClient), Is.False);
            Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(remainingClient), Is.False);
            try
            {
                SetGrabNetAction grab = new(interactable, true) { Requester = disconnectedClient };
                ActionSerializer.Deserialize(ActionSerializer.Serialize(grab)).ExecuteOnServer();
                ReplayInteractionAction(grab);

                Assert.That(SetGrabNetAction.GrabbedObjects[disconnectedClient], Does.Contain(interactable));
                Assert.That(interactable.IsGrabbed, Is.True);
                Assert.That(interactable.IsInteractable(), Is.False);

                MethodInfo disconnect = typeof(Network).GetMethod(
                    "OnClientDisconnectCallbackForServer", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(disconnect, Is.Not.Null);
                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                yield return null;

                Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(disconnectedClient), Is.False,
                            "The disconnected client retained its server-side grab registration.");
                if (interactable == null)
                {
                    throw new AssertionException("The grabbed node was destroyed during disconnect.");
                }
                Assert.That(interactable.IsGrabbed, Is.False, "The disconnected client left the node grabbed.");
                Assert.That(InteractableObject.GrabbedObjects.Contains(interactable), Is.False);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(disconnectedClient), Is.False);
                Assert.That(interactable.IsGrabbed, Is.False);

                // Simulate overlapping grab registrations before either client disconnects.
                ActionSerializer.Deserialize(ActionSerializer.Serialize(grab)).ExecuteOnServer();
                SetGrabNetAction remainingGrab = new(interactable, true) { Requester = remainingClient };
                ActionSerializer.Deserialize(ActionSerializer.Serialize(remainingGrab)).ExecuteOnServer();
                ReplayInteractionAction(grab);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                yield return null;

                Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(disconnectedClient), Is.False);
                Assert.That(SetGrabNetAction.GrabbedObjects[remainingClient], Does.Contain(interactable));
                Assert.That(interactable.IsGrabbed, Is.True, "The remaining client's grab was released.");
                Assert.That(interactable.IsInteractable(), Is.False);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { remainingClient });
                yield return null;

                Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(remainingClient), Is.False);
                Assert.That(interactable.IsGrabbed, Is.False, "The last client's grab was not released.");
                Assert.That(InteractableObject.GrabbedObjects.Contains(interactable), Is.False);
            }
            finally
            {
                SetGrabNetAction.GrabbedObjects.Remove(disconnectedClient);
                SetGrabNetAction.GrabbedObjects.Remove(remainingClient);
                if (interactable != null && interactable.IsGrabbed)
                {
                    interactable.SetGrab(false, false);
                }
            }
        }

        /// <summary>
        /// Verifies that disconnecting a client releases its exclusive hover while preserving
        /// hovers still registered by other clients and the local world hover target.
        /// Repeated disconnects must be harmless.
        /// </summary>
        /// <returns>An enumerator waiting for network and node initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DisconnectReleasesHoveredNodes()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1));
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Disconnect Hover Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("DisconnectHoverGraph");
            FieldInfo loadedGraph =
                typeof(SEECity).GetField("loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);
            cityObject.AddComponent<CityCursor>();

            string prefix = "DisconnectHover-" + System.Guid.NewGuid().ToString("N");
            InteractableGraphElement local = CreateWorldHoverTestNode(graph, prefix + "-Local", out elementObject);
            InteractableGraphElement exclusive = CreateWorldHoverTestNode(graph, prefix + "-Exclusive", out _);
            InteractableGraphElement shared = CreateWorldHoverTestNode(graph, prefix + "-Shared", out _);
            yield return null;

            const ulong disconnectedClient = ulong.MaxValue - 1;
            const ulong remainingClient = ulong.MaxValue - 2;
            ulong localClient = manager.LocalClientId;
            MethodInfo disconnect = typeof(Network).GetMethod(
                "OnClientDisconnectCallbackForServer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(disconnect, Is.Not.Null);

            try
            {
                local.SetHoverFlag(HoverFlag.World, true, true);

                SetHoverNetAction exclusiveHover = new(exclusive, (uint)HoverFlag.World)
                {
                    Requester = disconnectedClient
                };
                SetHoverNetAction sharedHover = new(shared, (uint)HoverFlag.World)
                {
                    Requester = disconnectedClient
                };
                SetHoverNetAction remainingHover = new(shared, (uint)HoverFlag.World)
                {
                    Requester = remainingClient
                };

                ReplayInteractionAction(exclusiveHover);
                ReplayInteractionAction(sharedHover);
                exclusiveHover.ExecuteOnServer();
                sharedHover.ExecuteOnServer();
                remainingHover.ExecuteOnServer();

                Assert.That(SetHoverNetAction.HoveredObjects[disconnectedClient], Does.Contain(exclusive));
                Assert.That(SetHoverNetAction.HoveredObjects[disconnectedClient], Does.Contain(shared));
                Assert.That(SetHoverNetAction.HoveredObjects[remainingClient], Does.Contain(shared));
                Assert.That(exclusive.IsHovered, Is.True);
                Assert.That(shared.IsHovered, Is.True);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local));

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                yield return null;

                Assert.That(SetHoverNetAction.HoveredObjects.ContainsKey(disconnectedClient), Is.False,
                            "The disconnected client retained its server-side hover registration.");
                Assert.That(exclusive.IsHovered, Is.False, "The disconnected client left its exclusive hover active.");
                Assert.That(InteractableObject.HoveredObjects.Contains(exclusive), Is.False);
                Assert.That(shared.IsHovered, Is.True, "The remaining client's hover was released.");
                Assert.That(SetHoverNetAction.HoveredObjects[remainingClient], Does.Contain(shared));
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local));
                Assert.That(SetHoverNetAction.HoveredObjects[localClient], Does.Contain(local));

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                Assert.That(shared.IsHovered, Is.True);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { remainingClient });
                yield return null;

                Assert.That(SetHoverNetAction.HoveredObjects.ContainsKey(remainingClient), Is.False,
                            "The last client retained its server-side hover registration.");
                Assert.That(shared.IsHovered, Is.False, "The last client's hover was not released.");
                Assert.That(InteractableObject.HoveredObjects.Contains(shared), Is.False);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(local));
                Assert.That(SetHoverNetAction.HoveredObjects[localClient], Does.Contain(local));
            }
            finally
            {
                SetHoverNetAction.HoveredObjects.Remove(disconnectedClient);
                SetHoverNetAction.HoveredObjects.Remove(remainingClient);
                if (exclusive != null && exclusive.IsHovered)
                {
                    exclusive.SetHoverFlags(0, false);
                }
                if (shared != null && shared.IsHovered)
                {
                    shared.SetHoverFlags(0, false);
                }
                if (local != null && ReferenceEquals(InteractableObject.HoveredObjectWithWorldFlag, local))
                {
                    local.SetHoverFlag(HoverFlag.World, false, true);
                }
            }
        }

        /// <summary>
        /// Verifies that disconnecting the last client registered for a selected node releases its selection,
        /// stops blinking and leaves no active selection when the stored network actions are replayed.
        /// </summary>
        /// <returns>An enumerator waiting for network and node initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DisconnectReleasesSelectedNode()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1));
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Disconnect Selection Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 1f;
            Graph graph = new("DisconnectSelectionGraph");
            Node node = new() { ID = "DisconnectSelection-" + System.Guid.NewGuid().ToString("N") };
            graph.AddNode(node);

            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = node.ID;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            Renderer renderer = elementObject.GetComponent<Renderer>();
            renderer.material = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;

            const ulong disconnectedClient = ulong.MaxValue - 1;
            const ulong remainingClient = ulong.MaxValue - 2;
            MethodInfo disconnect = typeof(Network).GetMethod(
                "OnClientDisconnectCallbackForServer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(disconnect, Is.Not.Null);

            try
            {
                SetSelectNetAction selected = new(interactable, true) { Requester = disconnectedClient };
                SetSelectNetAction remainingSelection = new(interactable, true) { Requester = remainingClient };

                // Simulate two remote requests through the actual host's server action processing.
                selected.Execute();
                remainingSelection.Execute();
                deadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < deadline
                       && (!SetSelectNetAction.SelectedObjects.ContainsKey(disconnectedClient)
                           || !SetSelectNetAction.SelectedObjects.ContainsKey(remainingClient)))
                {
                    yield return null;
                }
                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(disconnectedClient), Is.True);
                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(remainingClient), Is.True);
                Assert.That(SetSelectNetAction.SelectedObjects[disconnectedClient], Does.Contain(interactable));
                Assert.That(SetSelectNetAction.SelectedObjects[remainingClient], Does.Contain(interactable));
                Assert.That(Network.NetworkActionList, Does.Contain(ActionSerializer.Serialize(selected)));

                // The host does not execute its own client RPCs.
                ReplayInteractionAction(selected);
                Assert.That(interactable.IsSelected, Is.True);
                List<Tween> tweens = DOTween.TweensByTarget(renderer.material);
                Assert.That(tweens, Is.Not.Null);
                Tween blink = tweens.Find(tween => tween.IsActive() && tween.Loops() == -1);
                Assert.That(blink, Is.Not.Null);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                yield return null;

                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(disconnectedClient), Is.False,
                            "The disconnected client retained its server-side selection registration.");
                Assert.That(SetSelectNetAction.SelectedObjects[remainingClient], Does.Contain(interactable));
                Assert.That(interactable.IsSelected, Is.True, "The remaining client's selection was released.");
                Assert.That(blink.IsActive(), Is.True);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { disconnectedClient });
                Assert.That(interactable.IsSelected, Is.True);

                disconnect.Invoke(UserSetting.Instance.Network, new object[] { remainingClient });
                yield return null;

                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(remainingClient), Is.False);
                Assert.That(interactable.IsSelected, Is.False, "The last client's selection was not released.");
                Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
                Assert.That(blink.IsActive(), Is.False, "The node continued blinking after disconnect.");

                // Replay the relevant stored actions on the now unselected node as a late joiner would.
                foreach (string serializedAction in Network.NetworkActionList)
                {
                    if (ActionSerializer.Deserialize(serializedAction) is SetSelectNetAction selection
                        && selection.ID == node.ID)
                    {
                        selection.ExecuteOnClient();
                    }
                }
                Assert.That(interactable.IsSelected, Is.False, "A late joiner received an obsolete selection.");
                Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
            }
            finally
            {
                SetSelectNetAction.SelectedObjects.Remove(disconnectedClient);
                SetSelectNetAction.SelectedObjects.Remove(remainingClient);
                if (interactable != null && interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
            }
        }

        /// <summary>
        /// Verifies that a shared deselection clears every registration for the deselected node
        /// without removing other selections belonging to those clients.
        /// </summary>
        /// <returns>An enumerator waiting for network and node initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator SharedDeselectionClearsServerRegistrations()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Shared Selection Registration Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("SharedSelectionRegistrationGraph");
            FieldInfo loadedGraph =
                typeof(SEECity).GetField("loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);

            string prefix = "SharedSelection-" + System.Guid.NewGuid().ToString("N");
            InteractableGraphElement shared = CreateWorldHoverTestNode(graph, prefix + "-Shared", out elementObject);
            InteractableGraphElement other = CreateWorldHoverTestNode(graph, prefix + "-Other", out _);
            yield return null;

            const ulong firstClient = ulong.MaxValue - 1;
            const ulong secondClient = ulong.MaxValue - 2;
            try
            {
                new SetSelectNetAction(shared, true) { Requester = firstClient }.Execute();
                new SetSelectNetAction(shared, true) { Requester = secondClient }.Execute();
                new SetSelectNetAction(other, true) { Requester = firstClient }.Execute();
                yield return null;

                Assert.That(SetSelectNetAction.SelectedObjects[firstClient], Does.Contain(shared));
                Assert.That(SetSelectNetAction.SelectedObjects[firstClient], Does.Contain(other));
                Assert.That(SetSelectNetAction.SelectedObjects[secondClient], Does.Contain(shared));

                new SetSelectNetAction(shared, false) { Requester = secondClient }.Execute();
                yield return null;

                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(secondClient), Is.False);
                Assert.That(SetSelectNetAction.SelectedObjects[firstClient].Contains(shared), Is.False);
                Assert.That(SetSelectNetAction.SelectedObjects[firstClient], Does.Contain(other));
            }
            finally
            {
                SetSelectNetAction.SelectedObjects.Remove(firstClient);
                SetSelectNetAction.SelectedObjects.Remove(secondClient);
            }
        }

        /// <summary>
        /// Verifies that shutting down the network clears server-side hover, selection, and grab registrations.
        /// Sends real network actions from the host without setting local interaction flags.
        /// </summary>
        /// <returns>An enumerator waiting for network startup, action processing, and shutdown.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ShutdownClearsServerInteractionRegistrations()
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Interaction Shutdown Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("InteractionShutdownGraph");
            Node node = new() { ID = "InteractionShutdownTest-" + System.Guid.NewGuid().ToString("N") };
            graph.AddNode(node);

            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = node.ID;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            elementObject.GetComponent<Renderer>().material =
                MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;

            Assert.That(interactable != null, Is.True);
            Assert.That(InteractableObject.Get(node.ID), Is.SameAs(interactable));
            ulong clientId = manager.LocalClientId;
            try
            {
                new SetHoverNetAction(interactable, (uint)HoverFlag.World).Execute();
                new SetSelectNetAction(interactable, true).Execute();
                new SetGrabNetAction(interactable, true).Execute();

                deadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < deadline
                       && (!SetHoverNetAction.HoveredObjects.ContainsKey(clientId)
                           || !SetSelectNetAction.SelectedObjects.ContainsKey(clientId)
                           || !SetGrabNetAction.GrabbedObjects.ContainsKey(clientId)))
                {
                    yield return null;
                }

                Assert.That(SetHoverNetAction.HoveredObjects.ContainsKey(clientId), Is.True);
                Assert.That(SetSelectNetAction.SelectedObjects.ContainsKey(clientId), Is.True);
                Assert.That(SetGrabNetAction.GrabbedObjects.ContainsKey(clientId), Is.True);
                Assert.That(SetHoverNetAction.HoveredObjects[clientId], Does.Contain(interactable));
                Assert.That(SetSelectNetAction.SelectedObjects[clientId], Does.Contain(interactable));
                Assert.That(SetGrabNetAction.GrabbedObjects[clientId], Does.Contain(interactable));

                manager.Shutdown();
                deadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < deadline && (manager.IsListening || manager.ShutdownInProgress))
                {
                    yield return null;
                }

                Assert.That(manager.IsListening || manager.ShutdownInProgress, Is.False);
                Assert.That(ReferenceEquals(Network.ActionNetworkInst, null), Is.True);
                Assert.That(SetHoverNetAction.HoveredObjects, Is.Empty, "Server hovers survived shutdown.");
                Assert.That(SetSelectNetAction.SelectedObjects, Is.Empty, "Server selections survived shutdown.");
                Assert.That(SetGrabNetAction.GrabbedObjects, Is.Empty, "Server grabs survived shutdown.");
            }
            finally
            {
                SetHoverNetAction.HoveredObjects.Remove(clientId);
                SetSelectNetAction.SelectedObjects.Remove(clientId);
                SetGrabNetAction.GrabbedObjects.Remove(clientId);
            }
        }

        /// <summary>
        /// Verifies indefinite and finite node blinking, deselection, and animation cleanup on disable.
        /// Checks that disabling and re-enabling a blinking node preserves its original target color.
        /// </summary>
        /// <returns>An enumerator waiting for the test node and its operator to initialize.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ReceivedSelectionStartsAndStopsBlinking()
        {
            cityObject = new GameObject("Selection Animation Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 1f;

            Graph graph = new("SelectionAnimationGraph");
            Node node = new() { ID = "SelectionAnimationTest-" + System.Guid.NewGuid().ToString("N") };
            graph.AddNode(node);
            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = node.ID;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            Renderer renderer = elementObject.GetComponent<Renderer>();
            renderer.material = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;

            Material material = renderer.material;
            Color originalColor = material.color;
            try
            {
                ReplayInteractionAction(new SetSelectNetAction(interactable, true));
                Assert.That(interactable.IsSelected, Is.True);

                List<Tween> tweens = DOTween.TweensByTarget(material);
                Assert.That(tweens, Is.Not.Null, "Selection did not start a material animation.");
                Tween blink = tweens.Find(tween => tween.IsActive() && tween.Loops() == -1);
                Assert.That(blink, Is.Not.Null, "Selection did not start an indefinite blink.");

                ReplayInteractionAction(new SetSelectNetAction(interactable, false));
                Assert.That(interactable.IsSelected, Is.False);
                Assert.That(blink.IsActive(), Is.False);
                Assert.That(material.color, Is.EqualTo(originalColor));

                NodeOperator nodeOperator = elementObject.GetComponent<NodeOperator>();
                Assert.That(nodeOperator, Is.Not.Null);
                nodeOperator.Blink(3);
                tweens = DOTween.TweensByTarget(material);
                Assert.That(tweens, Is.Not.Null);
                Tween finiteBlink = tweens.Find(tween => tween.IsActive() && tween.Loops() == 6);
                Assert.That(finiteBlink, Is.Not.Null, "Three blinks must use six color transitions.");

                nodeOperator.Blink(0);
                Assert.That(finiteBlink.IsActive(), Is.False);
                Assert.That(material.color, Is.EqualTo(originalColor));

                nodeOperator.Blink(-1, 0f);
                Assert.That(DOTween.TweensByTarget(material), Is.Null);
                Assert.That(material.color, Is.EqualTo(originalColor));

                ReplayInteractionAction(new SetSelectNetAction(interactable, true));
                Assert.That(interactable.IsSelected, Is.True);
                tweens = DOTween.TweensByTarget(material);
                Assert.That(tweens, Is.Not.Null);
                Tween pendingBlink = tweens.Find(tween => tween.IsActive() && tween.Loops() == -1);
                Assert.That(pendingBlink, Is.Not.Null);

                // Advance the animation deterministically to an intermediate color.
                pendingBlink.Goto(pendingBlink.Duration(false) * 0.5f, false);
                Assert.That(material.color, Is.Not.EqualTo(originalColor),
                            "The blink must change the material color before disabling the operator.");

                nodeOperator.enabled = false;
                bool blinkStopped = !pendingBlink.IsActive();
                Color disabledColor = material.color;
                yield return null;

                nodeOperator.enabled = true;
                yield return null;
                ReplayInteractionAction(new SetSelectNetAction(interactable, false));

                Assert.That(blinkStopped, Is.True);
                Assert.That(interactable.IsSelected, Is.False);
                Assert.That(disabledColor, Is.EqualTo(originalColor),
                            "Disabling the operator did not restore the original target color.");
                Assert.That(material.color, Is.EqualTo(originalColor),
                            "Re-enabling and deselecting the node did not restore its original color.");
            }
            finally
            {
                if (interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
            }
        }

        /// <summary>
        /// Verifies that destroying a selected node releases its local and server-side selection state.
        /// </summary>
        /// <returns>An enumerator waiting for node initialization and destruction.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroySelectedNodeReleasesSelection()
        {
            yield return VerifySelectionCleanup(true, false);
        }

        /// <summary>
        /// Verifies that destroying a selected interactable stops blinking when its operator remains active.
        /// </summary>
        /// <returns>An enumerator waiting for node initialization and interactable destruction.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroySelectedInteractableWithActiveOperator()
        {
            yield return VerifySelectionCleanup(false, false);
        }

        /// <summary>
        /// Verifies that destroying a selected interactable releases its selection after its operator is disabled.
        /// </summary>
        /// <returns>An enumerator waiting for node initialization and interactable destruction.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DestroySelectedInteractableWithDisabledOperator()
        {
            yield return VerifySelectionCleanup(false, true);
        }

        /// <summary>
        /// Creates and selects a node, then destroys it or its interactable component.
        /// Verifies that blinking stops, deselection events are raised and the server releases the selection.
        /// </summary>
        /// <param name="destroyNode">Whether to destroy the node rather than its interactable component.</param>
        /// <param name="disableOperator">Whether to disable the operator before destroying the interactable.</param>
        /// <returns>An enumerator waiting for network initialization and destruction.</returns>
        private IEnumerator VerifySelectionCleanup(bool destroyNode, bool disableOperator)
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1));
            ulong clientId = manager.LocalClientId;
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Selection Cleanup Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 1f;
            Graph graph = new("SelectionCleanupGraph");
            string id = "SelectionCleanup-" + System.Guid.NewGuid().ToString("N");
            Node node = new() { ID = id };
            graph.AddNode(node);
            elementObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            elementObject.name = id;
            elementObject.tag = Tags.Node;
            elementObject.transform.SetParent(cityObject.transform, false);
            elementObject.AddComponent<NodeRef>().Value = node;
            Renderer renderer = elementObject.GetComponent<Renderer>();
            renderer.material = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, Color.white);
            Portal.SetPortal(elementObject, new Vector2(-5f, -5f), new Vector2(5f, 5f));
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            yield return null;

            Material material = renderer.material;
            Color originalColor = material.color;
            int localSelectOutCount = 0;
            interactable.LocalSelectOut += selectedObject =>
            {
                if (ReferenceEquals(selectedObject, interactable))
                {
                    localSelectOutCount++;
                }
            };
            interactable.SetSelect(true, true);
            Assert.That(interactable.IsSelected, Is.True);
            Assert.That(InteractableObject.SelectedObjects, Does.Contain(interactable));
            HashSet<InteractableObject> selected;
            Assert.That(SetSelectNetAction.SelectedObjects.TryGetValue(clientId, out selected)
                        && selected.Contains(interactable), Is.True, "The server did not register the selection.");

            NodeOperator nodeOperator = elementObject.GetComponent<NodeOperator>();
            Assert.That(nodeOperator != null, Is.True);
            List<Tween> tweens = DOTween.TweensByTarget(material);
            Assert.That(tweens, Is.Not.Null);
            Tween blink = tweens.Find(tween => tween.IsActive() && tween.Loops() == -1);
            Assert.That(blink, Is.Not.Null);
            blink.Goto(blink.Duration(false) * 0.5f, false);
            Assert.That(material.color, Is.Not.EqualTo(originalColor));

            if (disableOperator)
            {
                nodeOperator.enabled = false;
                Assert.That(blink.IsActive(), Is.False);
                Assert.That(material.color, Is.EqualTo(originalColor));
            }

            if (destroyNode)
            {
                Destroyer.Destroy(elementObject);
            }
            else
            {
                Destroyer.Destroy(interactable);
            }
            yield return null;

            Assert.That(interactable == null, Is.True);
            Assert.That(ReferenceEquals(InteractableObject.Get(id), null), Is.True);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
            Assert.That(SetSelectNetAction.SelectedObjects.TryGetValue(clientId, out selected)
                        && selected.Contains(interactable), Is.False, "The server retained the destroyed selection.");
            Assert.That(localSelectOutCount, Is.EqualTo(1));
            Assert.That(blink.IsActive(), Is.False);

            if (destroyNode)
            {
                Assert.That(elementObject == null, Is.True);
                Assert.That(GraphElementIDMap.Find(id), Is.Null);
            }
            else
            {
                Assert.That(elementObject != null, Is.True);
                Assert.That(nodeOperator != null && nodeOperator.enabled == !disableOperator, Is.True);
                Assert.That(material.color, Is.EqualTo(originalColor));
            }
        }

        /// <summary>
        /// Verifies that chart hover changes and delayed local hover-out events do not replace or clear
        /// the current local world hover target.
        /// </summary>
        /// <returns>An enumerator waiting for the test nodes to initialize.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator ChartHoverAndLateHoverOutPreserveLocalWorldHover()
        {
            cityObject = new GameObject("Local World Hover Test City") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            city.BaseAnimationDuration = 0f;
            Graph graph = new("LocalWorldHoverTestGraph");
            FieldInfo loadedGraph =
                typeof(SEECity).GetField("loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);
            cityObject.AddComponent<CityCursor>();

            string prefix = "LocalWorldHover-" + System.Guid.NewGuid().ToString("N");
            GameObject secondObject = null;

            try
            {
                InteractableGraphElement first = CreateWorldHoverTestNode(graph, prefix + "-First", out elementObject);
                InteractableGraphElement second = CreateWorldHoverTestNode(graph, prefix + "-Second", out secondObject);
                yield return null;

                first.SetHoverFlag(HoverFlag.World, true, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(first));

                ReplayInteractionAction(new SetHoverNetAction(second, (uint)HoverFlag.World));
                second.SetHoverFlag(HoverFlag.ChartMarker, true, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(first));

                second.SetHoverFlag(HoverFlag.ChartMarker, false, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(first));
                Assert.That(second.IsHoverFlagSet(HoverFlag.World), Is.True);

                ReplayInteractionAction(new SetHoverNetAction(second, 0));
                second.SetHoverFlag(HoverFlag.World, true, true);
                first.SetHoverFlag(HoverFlag.World, false, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(second));

                second.SetHoverFlag(HoverFlag.ChartMarker, true, true);
                second.SetHoverFlag(HoverFlag.World, false, true);
                Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.Null);
                Assert.That(second.IsHoverFlagSet(HoverFlag.ChartMarker), Is.True);

                second.SetHoverFlag(HoverFlag.ChartMarker, false, true);
                Assert.That(second.IsHovered, Is.False);
            }
            finally
            {
                if (secondObject != null)
                {
                    Destroyer.Destroy(secondObject);
                }
            }
        }

        /// <summary>
        /// Verifies that creating a node ignores primary VR input without a local hover target.
        /// </summary>
        /// <returns>An enumerator waiting for scene initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator AddNodeWithoutVRWorldHover()
        {
            yield return null;
            VerifyVRSelectionWithoutWorldHover(new AddNodeAction());
        }

        /// <summary>
        /// Verifies that creating an edge ignores primary VR input without a local hover target.
        /// </summary>
        /// <returns>An enumerator waiting for scene initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator AddEdgeWithoutVRWorldHover()
        {
            yield return null;
            VerifyVRSelectionWithoutWorldHover(new AddEdgeAction().NewInstance());
        }

        /// <summary>
        /// Verifies that deleting an element ignores primary VR input without a local hover target.
        /// </summary>
        /// <returns>An enumerator waiting for scene initialization.</returns>
        [UnityTest, IsolatedBackendDirectory]
        public IEnumerator DeleteWithoutVRWorldHover()
        {
            yield return null;
            VerifyVRSelectionWithoutWorldHover(new DeleteAction());
        }

        /// <summary>
        /// Simulates primary VR input after the world hover target has been lost, without requiring VR hardware.
        /// Restores the input settings and pending selection after the synchronous action update.
        /// </summary>
        /// <param name="action">The action to execute without a local world hover target.</param>
        private static void VerifyVRSelectionWithoutWorldHover(IReversibleAction action)
        {
            Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.Null);
            PlayerInputType previousInputType = UserSetting.Instance.InputType;
            bool previousSelection = XRSEEActions.Selected;

            try
            {
                UserSetting.Instance.InputType = PlayerInputType.VRPlayer;
                XRSEEActions.Selected = true;

                Assert.That(action.Update(), Is.False);
                Assert.That(action.CurrentProgress(), Is.EqualTo(IReversibleAction.Progress.NoEffect));
                Assert.That(XRSEEActions.Selected, Is.False, "Input without a target must not remain pending.");
            }
            finally
            {
                XRSEEActions.Selected = previousSelection;
                UserSetting.Instance.InputType = previousInputType;
            }
        }

        /// <summary>
        /// Simulates receipt of a serialized interaction action without broadcasting it.
        /// </summary>
        /// <param name="action">The interaction action to replay on the receiving client.</param>
        private static void ReplayInteractionAction(AbstractNetAction action)
        {
            ActionSerializer.Deserialize(ActionSerializer.Serialize(action)).ExecuteOnClient();
        }

        /// <summary>
        /// Creates a hovered graph element, verifies its server-side registration, and destroys it.
        /// Checks that destruction clears local and server hover state without explicit hover-out.
        /// </summary>
        /// <param name="isEdge">Whether to create an edge instead of a node.</param>
        /// <param name="removeFromGraph">Whether to wait for the threshold and remove the element first.</param>
        /// <returns>An enumerator waiting for initialization, destruction, and pending hover checks.</returns>
        private IEnumerator VerifyHoverCleanup(bool isEdge, bool removeFromGraph)
        {
            NetworkManager manager = NetworkManager.Singleton;
            Assert.That(manager != null && manager.IsHost && manager.IsListening, Is.True);
            Assert.That(manager.ConnectedClients.Count, Is.EqualTo(1));
            ulong clientId = manager.LocalClientId;
            float deadline = Time.realtimeSinceStartup + 10f;
            while (Time.realtimeSinceStartup < deadline
                   && (Network.ActionNetworkInst == null || !Network.ActionNetworkInst.IsSpawned))
            {
                yield return null;
            }
            Assert.That(Network.ActionNetworkInst != null && Network.ActionNetworkInst.IsSpawned, Is.True);

            cityObject = new GameObject("Hover Integration City");
            SEECity city = cityObject.AddComponent<SEECity>();
            city.enabled = false;
            Graph graph = new("HoverIntegrationGraph");
            FieldInfo loadedGraph = typeof(SEECity).GetField(
                "loadedGraph", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(loadedGraph, Is.Not.Null);
            loadedGraph.SetValue(city, graph);
            CityCursor cursor = cityObject.AddComponent<CityCursor>();
            yield return null;
            Assert.That(cursor.Cursor != null, Is.True);

            string prefix = $"HoverIntegration-{isEdge}-{removeFromGraph}";
            Node source = new() { ID = prefix + "-Source" };
            graph.AddNode(source);
            GraphElement element = source;
            if (isEdge)
            {
                Node target = new() { ID = prefix + "-Target" };
                graph.AddNode(target);
                element = graph.AddEdge(source, target, "Dependency");
            }

            string id = element.ID;
            elementObject = new GameObject(id) { tag = isEdge ? Tags.Edge : Tags.Node };
            elementObject.transform.SetParent(cityObject.transform, false);
            if (element is Edge edge)
            {
                elementObject.AddComponent<EdgeRef>().Value = edge;
            }
            else
            {
                elementObject.AddComponent<NodeRef>().Value = source;
            }
            GraphElementIDMap.Add(elementObject);
            InteractableGraphElement interactable = elementObject.AddComponent<InteractableGraphElement>();
            if (interactable == null)
            {
                throw new AssertionException("The test graph element was not created.");
            }

            Assert.That(InteractableObject.Get(id), Is.SameAs(interactable));

            FieldInfo startField = typeof(CityCursor).GetField(
                "hoverStartTimes", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo thresholdField = typeof(CityCursor).GetField(
                "hoverThresholdReached", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(startField, Is.Not.Null);
            Assert.That(thresholdField, Is.Not.Null);
            Dictionary<InteractableObject, float> startTimes =
                (Dictionary<InteractableObject, float>)startField.GetValue(cursor);
            HashSet<InteractableObject> thresholdReached =
                (HashSet<InteractableObject>)thresholdField.GetValue(cursor);

            interactable.SetHoverFlags((uint)HoverFlag.World, true);
            Assert.That(cursor.Cursor.GetFocusses(), Does.Contain(interactable));
            Assert.That(startTimes.ContainsKey(interactable), Is.True);
            Assert.That(InteractableObject.HoveredObjects, Does.Contain(interactable));
            Assert.That(InteractableObject.HoveredObjectWithWorldFlag, Is.SameAs(interactable));
            Assert.That(SetHoverNetAction.HoveredObjects.TryGetValue(clientId, out HashSet<InteractableObject> hovered),
                        Is.True, "The server did not register the hover action.");
            Assert.That(hovered.Contains(interactable), Is.True);

            if (removeFromGraph)
            {
                deadline = Time.realtimeSinceStartup + 3f;
                while (!thresholdReached.Contains(interactable) && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }
                Assert.That(thresholdReached.Contains(interactable), Is.True);
                if (element is Edge removedEdge)
                {
                    graph.RemoveEdge(removedEdge);
                }
                else
                {
                    graph.RemoveNode(source);
                }
                Assert.That(element.ItsGraph, Is.Null);
            }
            else
            {
                Assert.That(thresholdReached.Contains(interactable), Is.False);
            }

            Assert.That(interactable.IsHovered, Is.True);
            Destroyer.Destroy(elementObject);
            yield return null;

            Assert.That(interactable == null, Is.True);
            Assert.That(ReferenceEquals(InteractableObject.Get(id), null), Is.True);
            Assert.That(GraphElementIDMap.Find(id), Is.Null);
            Assert.That(InteractableObject.HoveredObjects.Contains(interactable), Is.False);
            Assert.That(ReferenceEquals(InteractableObject.HoveredObjectWithWorldFlag, interactable), Is.False);
            Assert.That(SetHoverNetAction.HoveredObjects.TryGetValue(clientId, out hovered)
                        && hovered.Contains(interactable), Is.False, "The server retained the destroyed object.");
            Assert.That(cursor.Cursor.GetFocusses(), Is.Empty);
            Assert.That(startTimes, Is.Empty);
            Assert.That(thresholdReached, Is.Empty);

            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(cursor.Cursor.GetFocusses(), Is.Empty);
            Assert.That(startTimes, Is.Empty);
            Assert.That(thresholdReached, Is.Empty);
        }
    }
}
