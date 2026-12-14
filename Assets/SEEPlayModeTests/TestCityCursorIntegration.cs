using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using SEE.Controls.Interactables;
using SEE.Game;
using SEE.Game.City;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.Net.Actions;
using SEE.Utils;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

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
