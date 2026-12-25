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
        /// After another branch was chosen, its item is at the top of the list, also if the summary
        /// arrives later, while nothing else scrolls the list.
        /// </summary>
        /// <param name="isFocused">Whether the focus view is shown.</param>
        /// <returns>Enumerator to wait for frames.</returns>
        [UnityTest]
        public IEnumerator ListIsScrolledToTheBranchChosen([Values] bool isFocused)
        {
            const string last = "origin/z-last";
            BranchCity city = cityObject.GetComponent<BranchCity>();
            List<string> branches = Enumerable.Range(0, 40).Select(i => $"origin/m{i:D2}").ToList();
            branches.Insert(0, "origin/master");
            branches.Add(last);
            // The last one has the fewest conflicts and is therefore at the end of the list.
            List<BranchConflictReport.PairOutcome> pairs = new();
            for (int i = 1; i <= 40; i += 2)
            {
                pairs.Add(new BranchConflictReport.PairOutcome(branches[i], "1", branches[i + 1], "2", TrialMergeMatrix.SkipReason.None,
                                                               new[] { "a.cs", "b.cs" }, hasConflictsOutsideScope: false, fromCache: false));
            }
            pairs.Add(new BranchConflictReport.PairOutcome(branches[1], "1", last, "2", TrialMergeMatrix.SkipReason.None,
                                                           new[] { "a.cs" }, hasConflictsOutsideScope: false, fromCache: false));
            SetField(city, "trialMergeReport", new BranchConflictReport(branches.Count, branches.ToArray(), "origin/master", 30, pairs, TimeSpan.Zero));
            SetField(city, "selectedBranch", branches[1]);
            Game.City.BranchFocus.BranchFocus focus = null;
            FieldInfo active = typeof(Game.City.BranchFocus.BranchFocus).GetField("active", BindingFlags.NonPublic | BindingFlags.Static);
            if (isFocused)
            {
                // Only what the window asks for; there is no city to be shown here.
                focus = cityObject.AddComponent<Game.City.BranchFocus.BranchFocus>();
                focus.enabled = false;
                focus.GetType().GetField("city", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(focus, city);
                active.SetValue(null, focus);
            }
            try
            {
                yield return Rebuild();
                ScrollRect scrollRect = searchField.GetComponentInParent<ScrollRect>();
                scrollRect.viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 300);

                // The user has scrolled to the end of the list and clicks the last branch.
                scrollRect.verticalNormalizedPosition = 0;
                yield return null;
                SetField(city, "selectedBranch", last);
                yield return Rebuild();
                yield return Rebuild();
                string[] authors = Enumerable.Range(0, 8).Select(i => $"Author {i} <{i}@example.org>").ToArray();
                SetField(city, "branchSummary", new BranchSummary(last, "1", "origin/master", "2", isDefault: false, aheadBy: 1, behindBy: 0,
                                                                  new[] { "a.cs" }, fileCount: 1, linesAdded: 7, linesDeleted: 2, authors,
                                                                  new Dictionary<string, IReadOnlyList<string>> { ["a.cs"] = authors },
                                                                  fromCache: false, TimeSpan.Zero));
                yield return Rebuild();
                if (isFocused)
                {
                    // Eight authors below it make the list long enough.
                    Assert.That(TopOf("z-last"), Is.EqualTo(0).Within(1));
                }
                else
                {
                    Assert.That(TopOf("z-last"), Is.InRange(-1, 200));
                }

                // One in the middle.
                SetField(city, "selectedBranch", "origin/m20");
                yield return Rebuild();
                Assert.That(TopOf("m20"), Is.EqualTo(0).Within(1));

                // Neither other changes nor the user scrolling meanwhile bring it back.
                scrollRect.content.anchoredPosition += new Vector2(0, -400);
                yield return null;
                float before = scrollRect.content.anchoredPosition.y;
                yield return Rebuild();
                yield return Rebuild();
                Assert.That(scrollRect.content.anchoredPosition.y, Is.EqualTo(before).Within(1));
            }
            finally
            {
                if (isFocused)
                {
                    active.SetValue(null, null);
                }
            }

            IEnumerator Rebuild()
            {
                cityObject.SendMessage("MarkOutdated");
                yield return null;
                yield return null;
            }

            // How far the item of a branch is below the upper edge of the visible part.
            float TopOf(string branch)
            {
                ScrollRect scrollRect = searchField.GetComponentInParent<ScrollRect>();
                RectTransform item = (RectTransform)Items().Single(item => item.GetComponentsInChildren<TextMeshProUGUI>()
                                                                               .Any(text => text.text.StartsWith(branch) || text.text.EndsWith($" - origin/{branch}")));
                Vector3[] corners = new Vector3[4];
                item.GetWorldCorners(corners);
                return scrollRect.viewport.rect.yMax - scrollRect.viewport.InverseTransformPoint(corners[1]).y;
            }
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
