using NUnit.Framework;
using SEE.Controls.KeyActions;
using SEE.Game.City;
using SEE.Utils;
using SEE.VCS;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace SEE.UI.Window.BranchWindow
{
    /// <summary>
    /// PlayMode tests for <see cref="BranchWindow"/>: the keyboard shortcuts while the
    /// user types, and the readability and scrolling of the list.
    /// </summary>
    internal class TestBranchWindow : TestUI
    {
        /// <summary>
        /// The branch chosen in the city under test.
        /// </summary>
        private const string chosen = "origin/chosen";

        /// <summary>
        /// The game object with the city and the window.
        /// </summary>
        private GameObject cityObject;

        /// <summary>
        /// The event system, if there was none before the test.
        /// </summary>
        private GameObject eventSystemObject;

        /// <summary>
        /// The search field of the window.
        /// </summary>
        private TMP_InputField searchField;

        /// <summary>
        /// Opens the window for a city with a chosen branch that conflicts with three
        /// others in one file and with one in another, whose name is very long.
        /// </summary>
        /// <returns>Enumerator to wait until the window is laid out.</returns>
        [UnitySetUp]
        public IEnumerator OpenWindow()
        {
            if (EventSystem.current == null)
            {
                eventSystemObject = new GameObject("Event system", typeof(EventSystem), typeof(InputSystemUIInputModule));
            }
            SEEInput.KeyboardShortcutsEnabled = true;

            string[] others = { "origin/a", "origin/b", "origin/c" };
            string longFile = "src/" + new string('x', 300) + ".cs";
            List<BranchConflictReport.PairOutcome> pairs = others.Select(other => Pair(other, "src/Network.cs")).ToList();
            pairs.Add(Pair("origin/d", longFile));
            BranchConflictReport report = new(6, new[] { "origin/master", chosen, "origin/a", "origin/b", "origin/c", "origin/d" },
                                              "origin/master", 30, pairs, TimeSpan.Zero);

            cityObject = new GameObject("City");
            BranchCity city = cityObject.AddComponent<BranchCity>();
            city.EnableTrialMerge = true;
            // Set directly, as the properties would start to work on a repository.
            SetField(city, "trialMergeReport", report);
            SetField(city, "selectedBranch", chosen);

            BranchWindow window = cityObject.AddComponent<BranchWindow>();
            window.City = city;
            window.Title = BranchWindow.TitleFor(city);
            yield return null;
            yield return null;
            searchField = window.Window.GetComponentInChildren<TMP_InputField>();
        }

        /// <summary>
        /// Destroys what the test has created.
        /// </summary>
        /// <returns>Enumerator to wait until it is destroyed.</returns>
        [UnityTearDown]
        public IEnumerator DestroyWindow()
        {
            Destroyer.Destroy(cityObject);
            Destroyer.Destroy(eventSystemObject);
            yield return null;
            SEEInput.KeyboardShortcutsEnabled = true;
        }

        /// <summary>
        /// The shortcuts are off whenever the search field has the focus, in particular
        /// if it is clicked again after Escape or Enter, and on again afterwards.
        /// </summary>
        /// <param name="key">The key that ends the typing.</param>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        public IEnumerator ShortcutsAreOffWheneverTheFieldHasTheFocus([Values("escape", "return")] string key)
        {
            for (int i = 0; i < 3; i++)
            {
                yield return Click();
                Assert.That(searchField.isFocused, Is.True, $"Focus after click {i + 1}");
                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.False, $"Shortcuts after click {i + 1}");

                // As the field does it itself when it reads the key from the system.
                KeyDown(key);
                yield return null;
                yield return null;
                yield return null;
                Assert.That(searchField.isFocused, Is.False);
                Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.True, $"Shortcuts after {key} {i + 1}");
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
            }
        }

        /// <summary>
        /// The shortcuts are on again if the window is closed while the user types.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        public IEnumerator ShortcutsAreOnAfterClosing()
        {
            yield return Click();
            Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.False);
            Destroyer.Destroy(cityObject.GetComponent<BranchWindow>());
            yield return null;
            Assert.That(SEEInput.KeyboardShortcutsEnabled, Is.True);
        }

        /// <summary>
        /// All items have the same font size, only a long text is cut off, and the
        /// branches on the other side are listed below a file if there are several.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        public IEnumerator ItemsAreReadable()
        {
            yield return null;
            List<TextMeshProUGUI> texts = Items().Select(item => item.Find("Foreground/Text").GetComponent<TextMeshProUGUI>())
                                                 .ToList();
            Assert.That(texts.Select(text => text.fontSize).Distinct().Count(), Is.EqualTo(1));
            Assert.That(texts.Single(text => text.text.Contains("xxx")).isTextTruncated, Is.True);

            int file = texts.FindIndex(text => text.text.StartsWith("Network.cs"));
            Assert.That(texts[file].text, Does.EndWith("with 3 branches"));
            Assert.That(texts[file].isTextTruncated, Is.False);
            Assert.That(texts.Skip(file + 1).Take(3).Select(text => text.text),
                        Is.EquivalentTo(new[] { "origin/a", "origin/b", "origin/c" }));
        }

        /// <summary>
        /// A notch of the mouse wheel scrolls the list by about three to five items.
        /// </summary>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        public IEnumerator WheelScrollsByItems()
        {
            yield return null;
            ScrollRect scrollRect = searchField.GetComponentInParent<ScrollRect>();
            List<Transform> items = Items().ToList();
            float itemHeight = items[0].localPosition.y - items[1].localPosition.y;
            // Room to scroll, however large the screen is.
            scrollRect.viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 2 * itemHeight);
            float before = scrollRect.content.anchoredPosition.y;

            InputSystemUIInputModule module = EventSystem.current.GetComponent<InputSystemUIInputModule>();
            float notch = module == null ? 6 : module.scrollDeltaPerTick;
            scrollRect.OnScroll(new PointerEventData(EventSystem.current) { scrollDelta = new Vector2(0, -notch) });

            float scrolled = (scrollRect.content.anchoredPosition.y - before) / itemHeight;
            Assert.That(scrolled, Is.InRange(3, 5));
        }

        /// <summary>
        /// The items of the list.
        /// </summary>
        /// <returns>The items from top to bottom.</returns>
        private IEnumerable<Transform> Items()
        {
            return searchField.GetComponentInParent<ScrollRect>().content.Cast<Transform>();
        }

        /// <summary>
        /// Clicks the search field as the input module does.
        /// </summary>
        /// <returns>Enumerator to wait until the click has taken effect.</returns>
        private IEnumerator Click()
        {
            PointerEventData eventData = new(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(searchField.gameObject, eventData, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(searchField.gameObject, eventData, ExecuteEvents.pointerClickHandler);
            yield return null;
            yield return null;
        }

        /// <summary>
        /// Has the search field handle <paramref name="key"/> and lose the focus, if the
        /// key ends the typing.
        /// </summary>
        /// <param name="key">The key.</param>
        private void KeyDown(string key)
        {
            searchField.ProcessEvent(Event.KeyboardEvent(key));
            searchField.DeactivateInputField();
        }

        /// <summary>
        /// The outcome of merging <see cref="chosen"/> with <paramref name="other"/>.
        /// </summary>
        /// <param name="other">The other branch.</param>
        /// <param name="path">The file in conflict.</param>
        /// <returns>The outcome.</returns>
        private static BranchConflictReport.PairOutcome Pair(string other, string path)
        {
            return new BranchConflictReport.PairOutcome(chosen, "1111", other, "2222", TrialMergeMatrix.SkipReason.None,
                                                        new[] { path }, hasConflictsOutsideScope: false, fromCache: false);
        }

        /// <summary>
        /// Sets a private field of <paramref name="city"/>.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <param name="name">The name of the field.</param>
        /// <param name="value">The value.</param>
        private static void SetField(BranchCity city, string name, object value)
        {
            typeof(BranchCity).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(city, value);
        }
    }
}
