using NUnit.Framework;
using UnityEngine;

/// <summary>
/// User interface components and their tests.
/// </summary>
namespace SEE.UI
{
    /// <summary>Tests the visibility priority of prefab menus registered with the pause-menu guard.</summary>
    internal class TestPauseMenuGuard
    {
        /// <summary>The menu root owned by this test, or a destroyed reference after explicit cleanup.</summary>
        private GameObject root;

        /// <summary>Creates an inactive menu root for the visibility checks.</summary>
        [SetUp]
        public void SetUp()
        {
            root = new("Pause menu guard test");
            root.SetActive(false);
        }

        /// <summary>Destroys the menu root if the test has not already removed it.</summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        /// <summary>Blocks opening the pause menu only while the registered prefab is active.</summary>
        [Test]
        public void RegisteredPrefabOnlyBlocksWhileVisible()
        {
            PauseMenuGuard.Register(root);
            Assert.That(PauseMenuGuard.IsAnotherMenuOpen(), Is.False);
            root.SetActive(true);
            Assert.That(PauseMenuGuard.IsAnotherMenuOpen(), Is.True);
            root.SetActive(false);
            Assert.That(PauseMenuGuard.IsAnotherMenuOpen(), Is.False);
        }

        /// <summary>Removes a destroyed prefab from subsequent pause-menu visibility checks.</summary>
        [Test]
        public void DestroyedPrefabDoesNotLeavePauseBlocked()
        {
            PauseMenuGuard.Register(root);
            Object.DestroyImmediate(root);
            Assert.That(PauseMenuGuard.IsAnotherMenuOpen(), Is.False);
        }
    }
}
