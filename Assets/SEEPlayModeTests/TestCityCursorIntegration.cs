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
