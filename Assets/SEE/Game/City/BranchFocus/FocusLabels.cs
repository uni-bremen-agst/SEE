using SEE.Extensions;
using SEE.UI;
using SEE.Utils;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Shows the names of files and authors in the focus view. They are texts on the screen, so that
    /// they have the same size at every distance.
    /// </summary>
    internal sealed class FocusLabels
    {
        /// <summary>
        /// The size of the font relative to the height of the screen.
        /// </summary>
        private const float relativeFontSize = 18f / 1080;

        /// <summary>
        /// The least size of the font in pixels.
        /// </summary>
        private const float minimalFontSize = 13;

        /// <summary>
        /// The time in which a name appears, in seconds.
        /// </summary>
        private const float fadeTime = 0.2f;

        /// <summary>
        /// The color of the background of the names.
        /// </summary>
        private static readonly Color backgroundColor = new(0.03f, 0.06f, 0.14f, 0.8f);

        /// <summary>
        /// A name together with what shows it.
        /// </summary>
        private sealed class Item
        {
            /// <summary>
            /// Where the name is placed.
            /// </summary>
            internal readonly LabelPlacement.Label Label = new();

            /// <summary>
            /// What it belongs to; may have been destroyed.
            /// </summary>
            internal GameObject Target;

            /// <summary>
            /// The name.
            /// </summary>
            internal string Name;

            /// <summary>
            /// The color of the text.
            /// </summary>
            internal Color Color;

            /// <summary>
            /// The place of the name in the world; null if it was not needed yet.
            /// </summary>
            internal Vector3? Position;

            /// <summary>
            /// The transform of the game object of the name; null as long as it was never shown.
            /// There can be many files, only few of which are named at a time.
            /// </summary>
            internal RectTransform Transform;

            /// <summary>
            /// The text.
            /// </summary>
            internal TextMeshProUGUI Text;

            /// <summary>
            /// Makes the name transparent.
            /// </summary>
            internal CanvasGroup Group;
        }

        /// <summary>
        /// The canvas of the names only. If they were on the canvas of SEE, all of its elements
        /// would be drawn anew whenever a name moves.
        /// </summary>
        private readonly GameObject canvas;

        /// <summary>
        /// The names; of every kind, the most important first. The first one is for what the
        /// mouse points at.
        /// </summary>
        private readonly List<Item> items = new();

        /// <summary>
        /// What <see cref="LabelPlacement"/> needs of <see cref="items"/>.
        /// </summary>
        private readonly List<LabelPlacement.Label> labels = new();

        /// <summary>
        /// Places the names.
        /// </summary>
        private readonly LabelPlacement placement = new();

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="parent">The canvas of SEE.</param>
        internal FocusLabels(Transform parent)
        {
            canvas = new GameObject("FocusLabels") { layer = parent.gameObject.layer };
            canvas.transform.SetParent(parent, false);
            canvas.AddComponent<Canvas>();
            RectTransform rectTransform = (RectTransform)canvas.transform;
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.sizeDelta = Vector2.zero;
            // Behind the windows and menus.
            rectTransform.SetAsFirstSibling();
            Clear();
        }

        /// <summary>
        /// Removes all names.
        /// </summary>
        internal void Clear()
        {
            foreach (Item item in items)
            {
                if (item.Transform != null)
                {
                    Destroyer.Destroy(item.Transform.gameObject);
                }
            }
            items.Clear();
            labels.Clear();
            Item hovered = new() { Name = "", Color = Color.white };
            hovered.Label.Kind = LabelPlacement.Kind.Hovered;
            Create(hovered);
            items.Add(hovered);
            labels.Add(hovered.Label);
        }

        /// <summary>
        /// Adds a name that is less important than those of the same kind added before.
        /// </summary>
        /// <param name="target">What it belongs to.</param>
        /// <param name="text">The name.</param>
        /// <param name="color">The color of the text.</param>
        /// <param name="kind">What the target is.</param>
        internal void Add(GameObject target, string text, Color color, LabelPlacement.Kind kind)
        {
            Item item = new() { Target = target, Name = text, Color = color };
            item.Label.Kind = kind;
            Measure(item);
            items.Add(item);
            labels.Add(item.Label);
        }

        /// <summary>
        /// Creates what shows a name.
        /// </summary>
        /// <param name="item">The name.</param>
        private void Create(Item item)
        {
            GameObject gameObject = new("FocusLabel") { layer = canvas.layer };
            gameObject.transform.SetParent(canvas.transform, false);
            Image background = gameObject.AddComponent<Image>();
            background.color = backgroundColor;
            background.raycastTarget = false;
            item.Transform = (RectTransform)gameObject.transform;
            item.Group = gameObject.AddComponent<CanvasGroup>();
            item.Group.alpha = 0;

            GameObject textObject = new("Text") { layer = canvas.layer };
            textObject.transform.SetParent(gameObject.transform, false);
            item.Text = textObject.AddComponent<TextMeshProUGUI>();
            item.Text.raycastTarget = false;
            item.Text.richText = false;
            item.Text.color = item.Color;
            item.Text.textWrappingMode = TextWrappingModes.NoWrap;
            item.Text.alignment = TextAlignmentOptions.Center;
            RectTransform textTransform = item.Text.rectTransform;
            textTransform.anchorMin = Vector2.zero;
            textTransform.anchorMax = Vector2.one;
            textTransform.sizeDelta = Vector2.zero;
            ShowText(item);
        }

        /// <summary>
        /// Shows the name of what the mouse points at before all others.
        /// </summary>
        /// <param name="target">The building; null if there is none.</param>
        /// <param name="text">Its name.</param>
        internal void Hover(GameObject target, string text)
        {
            Item item = items[0];
            if (item.Target == target)
            {
                return;
            }
            item.Target = target;
            if (target != null)
            {
                item.Name = text;
                Measure(item);
                ShowText(item);
            }
        }

        /// <summary>
        /// Moves the names to their targets.
        /// </summary>
        /// <param name="camera">The camera, which must not move any more in this frame.</param>
        /// <param name="covered">The parts of the screen covered by windows, in pixels.</param>
        /// <param name="alpha">How opaque the names are altogether, from 0 to 1.</param>
        /// <param name="time">The time since the last call, in seconds.</param>
        /// <param name="isSettled">Whether the camera only moves if the user wants it to.</param>
        internal void Update(Camera camera, IReadOnlyList<Rect> covered, float alpha, float time, bool isSettled)
        {
            placement.IsSettled = isSettled;
            GameObject hovered = items[0].Target;
            foreach (Item item in items)
            {
                LabelPlacement.Label label = item.Label;
                if (label.Kind == LabelPlacement.Kind.Other && !label.IsShown && !placement.WantsMore)
                {
                    continue;
                }
                label.IsReplaced = item != items[0] && hovered != null && item.Target == hovered;
                label.IsVisible = item.Target != null && item.Target.activeInHierarchy;
                if (label.IsVisible)
                {
                    bool isAuthor = label.Kind == LabelPlacement.Kind.Author;
                    // Buildings hardly ever move. Of the many that are only waiting to be named, the
                    // place is not worked out anew all the time.
                    if (item.Position == null || label.IsShown || label.Kind != LabelPlacement.Kind.Other)
                    {
                        item.Position = isAuthor ? item.Target.transform.position : item.Target.GetRoofCenter();
                    }
                    Vector3 position = item.Position.Value;
                    Vector3 onScreen = camera.WorldToScreenPoint(position);
                    label.IsVisible = onScreen.z > camera.nearClipPlane;
                    label.Anchor = onScreen;
                    if (isAuthor)
                    {
                        Vector3 top = position + 0.5f * item.Target.transform.lossyScale.y * camera.transform.up;
                        label.Radius = camera.WorldToScreenPoint(top).y - onScreen.y;
                    }
                }
            }
            placement.Update(labels, covered, new Rect(0, 0, camera.pixelWidth, camera.pixelHeight), time);

            bool hasCreated = false;
            foreach (Item item in items)
            {
                bool isShown = item.Label.IsShown && !item.Label.IsReplaced;
                if (item.Transform == null)
                {
                    // At most one in a frame, because that takes some time.
                    if (!isShown || hasCreated)
                    {
                        continue;
                    }
                    Create(item);
                    hasCreated = true;
                }
                // A name that cannot stay disappears at once: something else is there already.
                float target = isShown ? alpha : 0;
                float shown = target == 0 ? 0 : Mathf.MoveTowards(item.Group.alpha, target, time / fadeTime);
                if (shown != item.Group.alpha)
                {
                    item.Group.alpha = shown;
                }
                if (isShown)
                {
                    // The canvas is an overlay on the screen, whose units are pixels. Whole
                    // pixels keep the text sharp.
                    Vector2 center = item.Label.Center;
                    item.Transform.position = new Vector3(Mathf.Round(center.x), Mathf.Round(center.y), 0);
                }
            }
        }

        /// <summary>
        /// Destroys everything shown.
        /// </summary>
        internal void Dispose()
        {
            if (canvas != null)
            {
                Destroyer.Destroy(canvas);
            }
        }

        /// <summary>
        /// The size of a unit of the canvas in pixels.
        /// </summary>
        private float Scale => Mathf.Max(canvas.transform.lossyScale.x, 1e-3f);

        /// <summary>
        /// The size of the font in units of the canvas.
        /// </summary>
        private float FontSize => Mathf.Max(relativeFontSize * Screen.height, minimalFontSize) / Scale;

        /// <summary>
        /// Works out how much space a name needs, whether there is something showing it or not.
        /// </summary>
        /// <param name="item">The name.</param>
        private void Measure(Item item)
        {
            // The first one always has a text to measure with.
            TextMeshProUGUI ruler = items[0].Text;
            ruler.fontSize = FontSize;
            Vector2 size = ruler.GetPreferredValues(item.Name) + 0.4f * FontSize * new Vector2(2, 1);
            item.Label.Size = Scale * size;
        }

        /// <summary>
        /// Shows the current name of <paramref name="item"/> in its size.
        /// </summary>
        /// <param name="item">The name, which must have been measured.</param>
        private void ShowText(Item item)
        {
            item.Text.fontSize = FontSize;
            item.Text.text = item.Name;
            item.Transform.sizeDelta = item.Label.Size / Scale;
        }
    }
}
