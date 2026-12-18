using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using SEE.Controls.KeyActions;
using SEE.Game;
using SEE.Game.City;
using SEE.UI.PropertyDialog;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Tests which code cities the debug adapter configuration of
    /// <see cref="DebugAdapterProtocolManager"/> offers.
    /// </summary>
    /// <remarks>
    /// No frame passes in these tests, so neither the dialog nor the cities start.
    /// </remarks>
    internal class TestDebugAdapterProtocolManager
    {
        /// <summary>
        /// Name of the game object holding the debug adapter configuration.
        /// </summary>
        private const string configurationName = "Debug Adapter Configuration";

        /// <summary>
        /// Description of the property used to select the city.
        /// </summary>
        private const string cityDescription = "City used where current execution position is highlighted.";

        /// <summary>
        /// Game objects created by a test, which are destroyed after it.
        /// </summary>
        private readonly List<GameObject> createdObjects = new();

        /// <summary>
        /// Requires that the scene has no code city, so that each test controls all cities.
        /// </summary>
        [SetUp]
        public void RequireSceneWithoutCity()
        {
            Assume.That(GameObject.FindGameObjectsWithTag(Tags.CodeCity), Is.Empty);
        }

        /// <summary>
        /// Destroys the cities and configurations created by the test and enables
        /// the keyboard shortcuts disabled by the configuration.
        /// </summary>
        [TearDown]
        public void DestroyCreatedObjects()
        {
            foreach (GameObject createdObject in createdObjects.Where(createdObject => createdObject != null))
            {
                Object.DestroyImmediate(createdObject);
            }
            createdObjects.Clear();
            SEEInput.KeyboardShortcutsEnabled = true;
        }

        /// <summary>
        /// Opening and confirming the configuration in a scene without a city must work and must not offer a city.
        /// </summary>
        [Test]
        public void TestConfigurationWithoutCity()
        {
            GameObject configuration = OpenConfiguration();

            Assert.That(CityProperty(configuration), Is.Null);
            Assert.DoesNotThrow(() => configuration.GetComponent<PropertyDialog.PropertyDialog>().OnConfirm.Invoke());
        }

        /// <summary>
        /// The configuration must offer the cities currently in the scene, not those
        /// found when it was opened before.
        /// </summary>
        [Test]
        public void TestConfigurationOffersCurrentCity()
        {
            GameObject first = NewCity("First City");
            Assert.That(CityProperty(OpenConfiguration()).Value, Is.EqualTo(first.name));

            Object.DestroyImmediate(first);
            GameObject second = NewCity("Second City");

            Assert.That(CityProperty(OpenConfiguration()).Value, Is.EqualTo(second.name));
        }

        /// <summary>
        /// The configuration must keep the city selected before if it still exists.
        /// </summary>
        [Test]
        public void TestConfigurationKeepsSelectedCity()
        {
            NewCity("First City");
            GameObject second = NewCity("Second City");
            GameObject configuration = OpenConfiguration();
            CityProperty(configuration).Value = second.name;
            configuration.GetComponent<PropertyDialog.PropertyDialog>().OnConfirm.Invoke();

            Assert.That(CityProperty(OpenConfiguration()).Value, Is.EqualTo(second.name));
        }

        /// <summary>
        /// Opens the debug adapter configuration.
        /// </summary>
        /// <returns>The game object holding the configuration.</returns>
        private GameObject OpenConfiguration()
        {
            DebugAdapterProtocolManager.OpenDebugAdapterConfig();
            GameObject configuration = Object.FindObjectsByType<PropertyGroup>(FindObjectsSortMode.None)
                .Select(group => group.gameObject)
                .Single(go => go.name == configurationName && !createdObjects.Contains(go));
            createdObjects.Add(configuration);
            return configuration;
        }

        /// <summary>
        /// Returns the property used to select the city in <paramref name="configuration"/>.
        /// </summary>
        /// <param name="configuration">The game object holding the configuration.</param>
        /// <returns>The property, or null if the configuration offers no city.</returns>
        private static SelectionProperty CityProperty(GameObject configuration)
        {
            return configuration.GetComponents<SelectionProperty>().SingleOrDefault(property => property.Description == cityDescription);
        }

        /// <summary>
        /// Creates a code city named <paramref name="name"/>.
        /// </summary>
        /// <param name="name">The name of the city.</param>
        /// <returns>The game object holding the city.</returns>
        private GameObject NewCity(string name)
        {
            GameObject city = new(name) { tag = Tags.CodeCity };
            city.AddComponent<SEECity>();
            createdObjects.Add(city);
            return city;
        }
    }
}
