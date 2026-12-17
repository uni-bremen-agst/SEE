using NUnit.Framework;
using SEE.Components.GameEdges;
using SEE.Factories;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.CityRendering;
using SEE.Game.Operator;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net;
using SEE.UI;
using SEE.Utils;
using System;
using System.Collections;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Controls.Interactables
{
    /// <summary>
    /// Regression tests for deselection of graph elements during the operator lifecycle.
    /// </summary>
    internal class TestGraphElementSelection : TestUI
    {
        /// <summary>
        /// The city containing the test node.
        /// </summary>
        private GameObject cityObject;

        /// <summary>
        /// The rendered node used by the tests.
        /// </summary>
        private GameObject nodeObject;

        /// <summary>
        /// The previous multi-selection setting, restored during teardown.
        /// </summary>
        private bool previousMultiSelection;

        /// <summary>
        /// Creates a rendered graph node with its actual interaction components.
        /// </summary>
        /// <returns>An enumerator waiting for city initialization.</returns>
        [UnitySetUp]
        public IEnumerator SetUpSelection()
        {
            previousMultiSelection = InteractableObject.MultiSelectionAllowed;
            InteractableObject.MultiSelectionAllowed = true;
            const string nodeType = "Class";
            cityObject = new GameObject("Selection test city") { tag = Tags.CodeCity };
            SEECity city = cityObject.AddComponent<SEECity>();
            city.NodeTypes[nodeType] = new VisualNodeAttributes();
            yield return null;

            Graph graph = new("", "Selection test graph");
            Node root = new() { ID = Guid.NewGuid().ToString(), Type = Graph.RootType, SourceName = "Root" };
            Node node = new() { ID = Guid.NewGuid().ToString(), Type = nodeType, SourceName = "Selection test" };
            graph.AddNode(root);
            graph.AddNode(node);
            root.AddChild(node);
            graph.FinalizeNodeHierarchy();

            GraphRenderer renderer = new(city, graph);
            nodeObject = renderer.DrawNode(node);
            nodeObject.transform.SetParent(cityObject.transform, false);
            Portal.SetInfinitePortal(nodeObject);
            yield return null;
        }

        /// <summary>
        /// Clears the test selection, destroys the test objects, and restores the multi-selection setting.
        /// </summary>
        /// <returns>An enumerator waiting for object destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDownSelection()
        {
            if (nodeObject != null)
            {
                InteractableObject interactable = nodeObject.GetComponent<InteractableObject>();
                if (interactable != null && interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
                Destroyer.Destroy(nodeObject);
            }
            Destroyer.Destroy(cityObject);
            InteractableObject.MultiSelectionAllowed = previousMultiSelection;
            yield return null;
        }

        /// <summary>
        /// Verifies that deselection completes and emits its event after the operator has been disabled.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator DisabledOperatorDoesNotPreventDeselection()
        {
            InteractableObject interactable = nodeObject.GetComponent<InteractableObject>();
            Assert.That(interactable, Is.Not.Null);
            interactable.SetSelect(true, false);
            Assert.That(interactable.IsSelected, Is.True);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.True);

            NodeOperator nodeOperator = nodeObject.GetComponent<NodeOperator>();
            Assert.That(nodeOperator, Is.Not.Null);
            nodeObject.SetActive(false);
            Assert.That(nodeOperator.isActiveAndEnabled, Is.False);
            Assert.That(interactable.IsSelected, Is.True);

            int deselectionCount = 0;
            interactable.SelectOut += (_, _) => deselectionCount++;
            interactable.SetSelect(false, false);

            Assert.That(interactable.IsSelected, Is.False);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
            Assert.That(deselectionCount, Is.EqualTo(1));
            yield return null;
        }

        /// <summary>
        /// Verifies that normal selection and deselection still work with an active operator.
        /// </summary>
        /// <returns>An enumerator for the Unity Test Runner.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator ActiveOperatorAllowsDeselection()
        {
            InteractableObject interactable = nodeObject.GetComponent<InteractableObject>();
            Assert.That(interactable, Is.Not.Null);
            interactable.SetSelect(true, false);
            Assert.That(interactable.IsSelected, Is.True);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.True);

            int deselectionCount = 0;
            interactable.SelectOut += (_, _) => deselectionCount++;
            interactable.SetSelect(false, false);

            Assert.That(interactable.IsSelected, Is.False);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
            Assert.That(deselectionCount, Is.EqualTo(1));
            yield return null;
        }

        /// <summary>
        /// Verifies that deselecting an inactive mesh edge clears its data flow after reactivation.
        /// </summary>
        /// <returns>An enumerator waiting for rendering and reactivation.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator DisabledEdgeDoesNotRetainSelectionFlow()
        {
            SEECity city = cityObject.GetComponent<SEECity>();
            Node source = nodeObject.GetComponent<NodeRef>().Value;
            Graph graph = source.ItsGraph;
            Node root = source.Parent;
            Node target = new() { ID = Guid.NewGuid().ToString(), Type = source.Type, SourceName = "Target" };
            graph.AddNode(target);
            root.AddChild(target);
            Edge edge = graph.AddEdge(source, target, "Call");
            graph.FinalizeNodeHierarchy();

            GraphRenderer renderer = new(city, graph);
            GameObject rootObject = renderer.DrawNode(root);
            rootObject.transform.SetParent(cityObject.transform, false);
            rootObject.transform.localScale = new Vector3(1f, 0.0001f, 1f);
            nodeObject.transform.localScale = new Vector3(0.25f, 0.25f, 0.25f);
            nodeObject.transform.SetParent(rootObject.transform);
            nodeObject.transform.position = new Vector3(-0.25f, 0.125f, 0f);

            GameObject targetObject = renderer.DrawNode(target);
            targetObject.transform.localScale = new Vector3(0.25f, 0.25f, 0.25f);
            targetObject.transform.SetParent(rootObject.transform);
            targetObject.transform.position = new Vector3(0.25f, 0.125f, 0f);
            Portal.SetInfinitePortal(rootObject);

            GameObject edgeObject = renderer.DrawEdge(edge, nodeObject, targetObject);
            edgeObject.GetComponent<SEESpline>().CreateMesh();
            city.EdgeLayoutSettings.AnimateEdgeFlow = false;
            yield return null;

            MeshRenderer meshRenderer = edgeObject.GetComponent<MeshRenderer>();
            Assert.That(meshRenderer, Is.Not.Null);
            Assert.That(meshRenderer.material.HasProperty("_EdgeFlowEnabled"), Is.True);
            Assert.That(EdgeMaterial.IsEdgeFlowEnabled(meshRenderer.material), Is.False);
            InteractableObject interactable = edgeObject.GetComponent<InteractableObject>();
            Assert.That(interactable, Is.Not.Null);

            try
            {
                interactable.SetSelect(true, false);
                Assert.That(interactable.IsSelected, Is.True);
                Assert.That(EdgeMaterial.IsEdgeFlowEnabled(meshRenderer.material), Is.True);

                edgeObject.SetActive(false);
                Assert.That(edgeObject.GetComponent<EdgeOperator>().isActiveAndEnabled, Is.False);
                interactable.SetSelect(false, false);
                edgeObject.SetActive(true);
                yield return null;

                Assert.That(interactable.IsSelected, Is.False);
                Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
                Assert.That(EdgeMaterial.IsEdgeFlowEnabled(meshRenderer.material), Is.False);
            }
            finally
            {
                if (interactable != null && interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
            }
        }

        /// <summary>
        /// Verifies that destroying a selected node releases its selection after operator deactivation.
        /// </summary>
        /// <returns>An enumerator waiting for node destruction.</returns>
        [UnityTest]
        [LoadScene]
        public IEnumerator DestroyingSelectedNodeClearsSelection()
        {
            InteractableObject interactable = nodeObject.GetComponent<InteractableObject>();
            Assert.That(interactable, Is.Not.Null);
            interactable.SetSelect(true, false);
            Assert.That(interactable.IsSelected, Is.True);
            Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.True);

            int deselectionCount = 0;
            interactable.SelectOut += (_, _) => deselectionCount++;

            GameObject networkManagerObject = null;
            try
            {
                if (NetworkManager.Singleton == null)
                {
                    networkManagerObject = new GameObject("NetworkManager");
                    networkManagerObject.AddComponent<NetworkManager>();
                }

                // OnDestroy broadcasts the deselection even when no network session is running.
                if (!Network.ActionNetworkInst.IsValueCreated)
                {
                    LogAssert.Expect(LogType.Error, new Regex("There is no game object named Server"));
                }
                else if (Network.ActionNetworkInst.Value != null)
                {
                    LogAssert.Expect(LogType.Error,
                        "Rpc methods can only be invoked after starting the NetworkManager!");
                }

                Destroyer.Destroy(nodeObject);
                yield return null;

                Assert.That(nodeObject == null, Is.True);
                Assert.That(InteractableObject.SelectedObjects.Contains(interactable), Is.False);
                Assert.That(deselectionCount, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.Destroy(networkManagerObject);
            }
        }
    }
}
