using NUnit.Framework;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.CityRendering;
using SEE.Game.Operator;
using SEE.Graphs;
using SEE.UI;
using SEE.Utils;
using System;
using System.Collections;
using UnityEngine;
using UnityEngine.TestTools;

namespace SEE.Controls.Interactables
{
    /// <summary>
    /// Regression tests for deselection of graph nodes during the operator lifecycle.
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
    }
}
