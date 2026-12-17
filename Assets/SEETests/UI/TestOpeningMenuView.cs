using Michsky.MUIP;
using NUnit.Framework;
using System.Reflection;
using TMPro;
using UnityEngine;
using SEE.UserSettings;

/// <summary>
/// User interface components and their tests.
/// </summary>
namespace SEE.UI
{
    /// <summary>Tests connection-draft and input-mode isolation in the shared opening-menu view.</summary>
    internal class TestOpeningMenuView
    {
        /// <summary>The inactive root that owns the view and controls created by each test.</summary>
        private GameObject root;

        /// <summary>The reflection flags used to access the view's non-public instance members.</summary>
        private const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>Creates an inactive root so the test can configure controls without running their updates.</summary>
        [SetUp]
        public void SetUp()
        {
            root = new("Opening menu view test");
            root.SetActive(false);
        }

        /// <summary>Destroys the view and all controls owned by the test.</summary>
        [TearDown]
        public void TearDown() => Object.DestroyImmediate(root);

        /// <summary>Stores an in-game input choice without requiring or modifying active user settings.</summary>
        [Test]
        public void InGameInputSelectionDoesNotNeedOrModifyActiveSettings()
        {
            OpeningMenuView view = root.AddComponent<OpeningMenuView>();
            typeof(OpeningMenuView).GetProperty(nameof(OpeningMenuView.Mode), privateInstance)
                .SetValue(view, OpeningMenuMode.InGame);
            typeof(OpeningMenuView).GetProperty(nameof(OpeningMenuView.SelectedInputType), privateInstance)
                .SetValue(view, PlayerInputType.VRPlayer);
            Assert.That(view.SelectedInputType, Is.EqualTo(PlayerInputType.VRPlayer));
        }

        /// <summary>Reads a valid connection draft without requiring an active network or user-settings instance.</summary>
        [Test]
        public void ReadingConnectionDraftDoesNotRequireActiveNetworkOrSettings()
        {
            OpeningMenuView view = root.AddComponent<OpeningMenuView>();
            SetField(view, "serverIP", Input("192.0.2.10"));
            SetField(view, "port", Input("7777"));
            SetField(view, "password", Input("test-password"));
            SetField(view, "backend", Input(""));
            SetField(view, "telemetryURL", Input(""));
            SetField(view, "telemetryEnabled", root.AddComponent<SwitchManager>());
            SetField(view, "telemetryMode", root.AddComponent<CustomDropdown>());

            Assert.That(view.TryReadConnection(out OpeningMenuConnection draft), Is.True);
            Assert.That(draft.ServerAddress, Is.EqualTo("192.0.2.10"));
            Assert.That(draft.Port, Is.EqualTo("7777"));
            Assert.That(draft.RoomPassword, Is.EqualTo("test-password"));
        }

        /// <summary>Creates a text input under the test root without invoking value-change callbacks.</summary>
        /// <param name="value">The initial text of the new input field.</param>
        /// <returns>The input field owned by the non-null test root.</returns>
        private TMP_InputField Input(string value)
        {
            GameObject field = new("Input", typeof(RectTransform));
            field.transform.SetParent(root.transform, false);
            TMP_InputField input = field.AddComponent<TMP_InputField>();
            input.SetTextWithoutNotify(value);
            return input;
        }

        /// <summary>Assigns a known private view field while arranging a test.</summary>
        /// <param name="view">The non-null view that owns the field.</param>
        /// <param name="name">The name of an existing private instance field on the view.</param>
        /// <param name="value">The value to assign, compatible with the field's declared type.</param>
        private static void SetField(OpeningMenuView view, string name, object value)
            => typeof(OpeningMenuView).GetField(name, privateInstance).SetValue(view, value);
    }
}
