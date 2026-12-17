using Michsky.MUIP;
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using SEE.Utils;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Construction and styling of reusable opening-menu controls.
    /// </summary>
    internal partial class OpeningMenuView
    {
        /// <summary>
        /// Creates a rectangle anchored to the top left of its parent.
        /// </summary>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="height">The height in reference pixels.</param>
        /// <returns>The newly created rectangle.</returns>
        private static RectTransform Rect(string name, Transform parent, float x, float y, float width, float height)
        {
            RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }

        /// <summary>
        /// Creates a rectangle that fills its parent.
        /// </summary>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="parent">The non-null parent transform.</param>
        /// <returns>The newly created stretched rectangle.</returns>
        private static RectTransform Stretch(string name, Transform parent)
        {
            RectTransform rect = Rect(name, parent, 0, 0, 0, 0);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        /// <summary>
        /// Creates a centered menu screen with the design reference dimensions.
        /// </summary>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="parent">The non-null parent transform.</param>
        /// <returns>The newly created screen rectangle.</returns>
        private static RectTransform Screen(string name, Transform parent)
        {
            RectTransform rect = Rect(name, parent, 0, 0, 1600, 900);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            return rect;
        }

        /// <summary>
        /// Creates a panel graphic with an optional rounded border.
        /// </summary>
        /// <param name="rect">The non-null rectangle to configure.</param>
        /// <param name="color">The background color to apply.</param>
        /// <param name="border">Whether to add a rounded outline.</param>
        /// <returns>The newly created image component.</returns>
        private UnityEngine.UI.Image Image(RectTransform rect, Color color, bool border = false)
        {
            OpeningMenuPanelGraphic image = rect.gameObject.AddComponent<OpeningMenuPanelGraphic>();
            image.color = color;
            if (border)
            {
                Outline("Border", rect);
            }

            return image;
        }

        /// <summary>Draws a white outline that passes pointer events to its parent.</summary>
        /// <param name="name">The name of the outline object.</param>
        /// <param name="parent">The control to outline.</param>
        /// <returns>The outline graphic.</returns>
        private static OpeningMenuPanelGraphic Outline(string name, Transform parent)
        {
            OpeningMenuPanelGraphic line = Stretch(name, parent).gameObject.AddComponent<OpeningMenuPanelGraphic>();
            line.BorderWidth = 2;
            line.color = Color.white;
            line.raycastTarget = false;
            return line;
        }

        /// <summary>Distinguishes keyboard focus from the active connection mode.</summary>
        /// <param name="button">The Host or Join segment to outline when focused.</param>
        private static void AddSegmentFocus(ButtonManager button)
        {
            OpeningMenuPanelGraphic outline = Outline("KeyboardFocus", button.transform);
            outline.enabled = false;
            button.GetComponent<OpeningMenuButton>().KeyboardFocus = outline;
        }

        /// <summary>
        /// Creates a non-interactive TextMesh Pro label.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="value">The initial value of the control.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="height">The height in reference pixels.</param>
        /// <param name="size">The text size in reference pixels.</param>
        /// <param name="style">The text style to apply.</param>
        /// <returns>The newly created text component.</returns>
        private TextMeshProUGUI Label(Transform parent, string value, float x, float y, float width, float height, float size = 34, FontStyles style = FontStyles.Normal)
        {
            RectTransform rect = Rect("Label", parent, x, y, width, height);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSharedMaterial = textMaterial;
            text.text = value;
            text.fontSize = size;
            text.fontStyle = style;
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>
        /// Instantiates the existing SEE action-button prefab and binds its MUIP event.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="name">The stable hierarchy name of the control.</param>
        /// <param name="label">The text displayed to the user.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="height">The height in reference pixels.</param>
        /// <param name="clicked">The action invoked by the MUIP click event, or null if bound later.</param>
        /// <param name="primary">Whether to use the primary action color.</param>
        /// <returns>The MUIP button from the instantiated SEE prefab.</returns>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        private ButtonManager Button(Transform parent, string name, string label, float x, float y, float width, float height, UnityAction clicked, bool primary = false)
        {
            RectTransform container = InstantiateControl(name, "Prefabs/UI/ActionButton", parent, x, y, width, height);
            ButtonManager button = container.GetComponentInChildren<ButtonManager>(true);
            button.autoFitContent = false;
            button.enableIcon = false;
            button.enableButtonSounds = false;
            button.gameObject.AddComponent<OpeningMenuInteractionSound>();
            button.enableText = true;
            button.useUINavigation = true;
            button.useRipple = false;
            button.checkForDoubleClick = false;
            button.textSize = 34;
            foreach (TextMeshProUGUI text in container.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.font = font;
                text.fontSharedMaterial = textMaterial;
                text.fontSize = 34;
                text.fontStyle = FontStyles.Normal;
                text.alignment = TextAlignmentOptions.Midline;
                text.margin = Vector4.zero;
            }

            if (clicked != null)
            {
                button.onClick.AddListener(clicked);
            }
            SetButtonLabel(button, label);
            button.gameObject.AddComponent<OpeningMenuButton>().Initialize(button, this, accent);
            SetButtonColor(button, primary ? accent : fieldColor);
            container.gameObject.SetActive(true);
            return button;
        }

        /// <summary>
        /// Updates the MUIP button text and all of its visual states.
        /// </summary>
        /// <param name="button">The non-null MUIP button to update.</param>
        /// <param name="text">The text to display.</param>
        private static void SetButtonLabel(ButtonManager button, string text)
        {
            button.buttonText = text.Replace("‹  Back", "<size=150%><voffset=-0.08em>‹</voffset></size><space=12>Back");
            button.UpdateUI();
        }

        /// <summary>
        /// Applies the selected background and pointer states to a SEE MUIP button.
        /// </summary>
        /// <param name="button">The non-null MUIP button to update.</param>
        /// <param name="color">The background color to apply.</param>
        /// <param name="highlightOnHover">Whether hovering should replace the normal fill.</param>
        private static void SetButtonColor(ButtonManager button, Color color, bool highlightOnHover = true)
        {
            button.GetComponent<OpeningMenuButton>().SetNormalColor(color, highlightOnHover);
        }

        /// <summary>
        /// Creates a masked single-line text field for a draft value.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="placeholder">The hint displayed while the input is empty.</param>
        /// <returns>The newly created input field.</returns>
        private TMP_InputField Input(Transform parent, string name, float x, float y, float width, string placeholder)
        {
            RectTransform rect = Rect(name, parent, x, y, width, 68);
            UnityEngine.UI.Image image = Image(rect, fieldColor, true);
            TMP_InputField input = rect.gameObject.AddComponent<TMP_InputField>();
            rect.gameObject.AddComponent<OpeningMenuInteractionSound>();
            input.targetGraphic = image;
            RectTransform viewport = Rect("TextViewport", rect, 18, 4, width - 36, 60);
            viewport.gameObject.AddComponent<RectMask2D>();
            TextMeshProUGUI text = Label(viewport, "", 0, 0, width - 36, 60, 30);
            TextMeshProUGUI hint = Label(viewport, placeholder, 0, 0, width - 36, 60, 29);
            // TMP's geometry alignment positions its caret around the top-pivot origin.
            // Middle alignment uses the actual glyph ascender/descender inside the masked viewport.
            text.alignment = TextAlignmentOptions.Left;
            text.overflowMode = TextOverflowModes.Overflow;
            text.margin = new Vector4(0, 0, 2, 0);
            hint.alignment = TextAlignmentOptions.Left;
            hint.color = muted;
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = hint;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = 512;
            input.customCaretColor = true;
            input.caretColor = Color.white;
            input.selectionColor = new Color(0, 0.55f, 0.8f, 0.6f);
            return input;
        }

        /// <summary>
        /// Instantiates the existing SEE MUIP switch and binds its value change event.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="label">The text displayed to the user.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="value">The initial value of the control.</param>
        /// <param name="changed">The non-null callback receiving subsequent user changes.</param>
        /// <returns>The MUIP switch from the instantiated SEE prefab.</returns>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        private SwitchManager Switch(Transform parent, string label, float x, float y, float width, bool value, UnityAction<bool> changed)
        {
            RectTransform container = InstantiateControl(label.Replace(" ", ""), "Prefabs/UI/Input Group - Switch", parent, x, y, width, 64);
            Transform group = container.GetChild(0);
            group.Find("Label").gameObject.SetActive(false);
            group.GetComponent<Animator>().enabled = false;
            Label(container, label, 0, 0, width - 120, 64, 32);
            SwitchManager manager = group.GetComponentInChildren<SwitchManager>(true);
            manager.saveValue = false;
            manager.enableSwitchSounds = false;
            manager.gameObject.AddComponent<OpeningMenuInteractionSound>();
            manager.invokeAtStart = false;
            manager.isOn = value;
            manager.onValueChanged.AddListener(changed);
            manager.GetComponent<Button>().navigation = new Navigation { mode = Navigation.Mode.Automatic };
            RectTransform control = (RectTransform)manager.transform;
            control.anchorMin = control.anchorMax = control.pivot = new Vector2(0, 1);
            control.anchoredPosition = new Vector2(width - 84, -12);
            control.sizeDelta = new Vector2(70, 40);
            control.localScale = Vector3.one;
            container.gameObject.SetActive(true);
            return manager;
        }

        /// <summary>
        /// Styles the existing SEE MUIP volume slider with the design's white track and blue circular thumb.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="label">The text displayed to the user.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="value">The initial value of the control.</param>
        /// <param name="changed">The non-null callback receiving subsequent user changes.</param>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        private void Volume(Transform parent, string label, float y, float value, Action<float> changed)
        {
            Label(parent, label, 100, y, 700, 64);
            RectTransform container = InstantiateControl(label.Replace(" ", "") + "Slider", "Prefabs/UI/Slider", parent, 900, y, 440, 64);
            SliderManager manager = container.GetComponentInChildren<SliderManager>(true);
            manager.enableSaving = false;
            manager.invokeOnAwake = false;
            manager.showValue = false;
            manager.showPopupValue = false;
            manager.valueText.gameObject.SetActive(false);
            Slider slider = manager.mainSlider;
            // Retain the prefab's input and MUIP events while replacing its rectangular graphics.
            foreach (Transform child in slider.transform)
            {
                child.gameObject.SetActive(false);
            }
            UnityEngine.UI.Image hitArea = slider.gameObject.AddComponent<UnityEngine.UI.Image>();
            hitArea.color = Color.clear;
            RectTransform track = Rect("Track", slider.transform, 0, 29, 440, 6);
            OpeningMenuSliderGraphic trackGraphic = track.gameObject.AddComponent<OpeningMenuSliderGraphic>();
            trackGraphic.color = Color.white;
            trackGraphic.raycastTarget = false;
            RectTransform handleArea = Rect("ThumbArea", slider.transform, 18, 14, 404, 36);
            RectTransform handle = Rect("Thumb", handleArea, 0, 0, 36, 0);
            handle.anchorMin = handle.anchorMax = new Vector2(0, 0.5f);
            handle.pivot = new Vector2(0.5f, 0.5f);
            handle.anchoredPosition = Vector2.zero;
            OpeningMenuSliderGraphic rim = handle.gameObject.AddComponent<OpeningMenuSliderGraphic>();
            rim.color = Color.white;
            rim.raycastTarget = false;
            RectTransform center = Stretch("Center", handle);
            center.offsetMin = new Vector2(5, 5);
            center.offsetMax = new Vector2(-5, -5);
            OpeningMenuSliderGraphic thumb = center.gameObject.AddComponent<OpeningMenuSliderGraphic>();
            thumb.color = accent;
            thumb.raycastTarget = false;
            slider.fillRect = null;
            slider.handleRect = handle;
            slider.targetGraphic = rim;
            slider.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.selectedColor = new Color(0.65f, 0.88f, 1);
            colors.pressedColor = new Color(0.7f, 0.9f, 1);
            slider.colors = colors;
            slider.wholeNumbers = false;
            slider.minValue = 0;
            slider.maxValue = 1;
            slider.SetValueWithoutNotify(value);
            OpeningMenuInteractionSound feedback = slider.gameObject.AddComponent<OpeningMenuInteractionSound>();
            slider.onValueChanged.AddListener(_ => feedback.Tick());
            slider.onValueChanged.AddListener(volume =>
            {
                changed(volume);
                dirty = true;
            });
            TMP_InputField numeric = Input(parent, label + "Value", 1350, y, 90, "0");
            numeric.contentType = TMP_InputField.ContentType.IntegerNumber;
            numeric.SetTextWithoutNotify(Mathf.RoundToInt(value * 100).ToString());
            slider.onValueChanged.AddListener(v => numeric.SetTextWithoutNotify(Mathf.RoundToInt(v * 100).ToString()));
            numeric.onEndEdit.AddListener(text =>
            {
                if (int.TryParse(text, out int percent))
                {
                    slider.value = Mathf.Clamp01(percent / 100f);
                }
                numeric.SetTextWithoutNotify(Mathf.RoundToInt(slider.value * 100).ToString());
            });
            container.gameObject.SetActive(true);
        }

        /// <summary>
        /// Instantiates the existing SEE MUIP dropdown and binds its selection event.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="values">The non-null, non-empty sequence of option labels.</param>
        /// <param name="selected">The initial option index, clamped to the available options.</param>
        /// <param name="changed">The non-null callback receiving subsequent user changes.</param>
        /// <returns>The MUIP dropdown from the instantiated SEE prefab.</returns>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        private CustomDropdown Dropdown(Transform parent, string name, float x, float y, float width, IEnumerable<string> values, int selected, UnityAction<int> changed)
        {
            RectTransform container = InstantiateControl(name + "Dropdown", "Prefabs/UI/Input Group - Dropdown 2", parent, x, y, width, 56);
            Transform group = container.GetChild(0);
            group.Find("Label").gameObject.SetActive(false);
            CustomDropdown dropdown = group.GetComponentInChildren<CustomDropdown>(true);
            StretchRect((RectTransform)dropdown.transform);
            dropdown.GetComponent<Button>().navigation = new Navigation { mode = Navigation.Mode.Automatic };
            dropdown.enableIcon = false;
            dropdown.enableDropdownSounds = false;
            dropdown.gameObject.AddComponent<OpeningMenuInteractionSound>();
            dropdown.invokeAtStart = false;
            dropdown.saveSelected = false;
            dropdown.initAtStart = true;
            dropdown.setHighPriority = true;
            dropdown.itemPaddingTop = dropdown.itemPaddingBottom = 6;
            dropdown.itemPaddingLeft = dropdown.itemPaddingRight = 10;
            dropdown.itemSpacing = 4;
            dropdown.animationType = CustomDropdown.AnimationType.Modular;
            dropdown.items.Clear();
            foreach (string value in values)
            {
                dropdown.items.Add(new() { itemName = value });
            }

            float itemHeight = 48;
            LayoutElement itemLayout = dropdown.itemObject.GetComponent<LayoutElement>();
            if (itemLayout != null)
            {
                itemHeight = Mathf.Max(itemHeight, itemLayout.preferredHeight);
            }
            dropdown.panelSize = Mathf.Min(264, dropdown.items.Count * (itemHeight + dropdown.itemSpacing)
                                          - dropdown.itemSpacing + dropdown.itemPaddingTop + dropdown.itemPaddingBottom);
            dropdown.enableScrollbar = dropdown.panelSize >= 264;
            dropdown.selectedItemIndex = Mathf.Clamp(selected, 0, dropdown.items.Count - 1);
            dropdown.onItemTextChanged.AddListener(text =>
            {
                Button item = text.GetComponentInParent<Button>();
                if (item != null)
                {
                    item.navigation = new Navigation { mode = Navigation.Mode.Automatic };
                    if (item.GetComponent<OpeningMenuInteractionSound>() == null)
                    {
                        item.gameObject.AddComponent<OpeningMenuInteractionSound>();
                    }
                }
                text.font = font;
                text.fontSharedMaterial = textMaterial;
                text.fontSize = 29;
                text.color = Color.white;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            });
            dropdown.onValueChanged.AddListener(changed);
            // Bind MUIP's animated popup before adding the independent disabled-state group.
            dropdown.listCG = dropdown.GetComponentInChildren<CanvasGroup>(true);
            dropdown.listRect = (RectTransform)dropdown.listCG.transform;
            CanvasGroup visual = dropdown.gameObject.AddComponent<CanvasGroup>();
            dropdown.gameObject.AddComponent<OpeningMenuDropdown>().Initialize(dropdown, visual);
            container.gameObject.SetActive(true);
            return dropdown;
        }

        /// <summary>
        /// Creates an inactive wrapper containing an existing SEE control prefab.
        /// </summary>
        /// <param name="name">The hierarchy name assigned to the created control.</param>
        /// <param name="prefabPath">The existing prefab path relative to the Resources folder.</param>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="x">The offset from the left of the parent, in reference pixels.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="height">The height in reference pixels.</param>
        /// <returns>The inactive wrapper, ready to be configured before activation.</returns>
        /// <exception cref="Exception">A required SEE prefab cannot be instantiated.</exception>
        private static RectTransform InstantiateControl(string name, string prefabPath, Transform parent, float x, float y, float width, float height)
        {
            RectTransform container = Rect(name, parent, x, y, width, height);
            container.gameObject.SetActive(false);
            GameObject instance = PrefabInstantiator.InstantiatePrefab(prefabPath, container, false);
            StretchRect((RectTransform)instance.transform);
            return container;
        }

        /// <summary>
        /// Resets a prefab rectangle to fill its wrapper without inherited scale.
        /// </summary>
        /// <param name="rect">The non-null rectangle to configure.</param>
        private static void StretchRect(RectTransform rect)
        {
            rect.localScale = Vector3.one;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        /// <summary>Scrolls just far enough to reveal the focused control inside its viewport.</summary>
        /// <param name="control">The newly selected settings control.</param>
        private static void RevealControl(RectTransform control)
        {
            ScrollRect scroll = control.GetComponentInParent<ScrollRect>();
            if (scroll == null || scroll.viewport == null || scroll.content == null || !control.IsChildOf(scroll.content))
            {
                return;
            }

            // Use only the control's own bounds, excluding children such as a dropdown's popup.
            RectTransform viewport = scroll.viewport;
            float bottom = viewport.InverseTransformPoint(control.TransformPoint(control.rect.min)).y;
            float top = viewport.InverseTransformPoint(control.TransformPoint(control.rect.max)).y;
            float offset = Mathf.Max(0, viewport.rect.yMin - bottom) + Mathf.Min(0, viewport.rect.yMax - top);
            if (!Mathf.Approximately(offset, 0))
            {
                scroll.StopMovement();
                scroll.content.anchoredPosition += Vector2.up * offset;
            }
        }

        /// <summary>
        /// Creates a vertically clamped and masked scroll view with a scrollbar.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="width">The width in reference pixels.</param>
        /// <param name="height">The height in reference pixels.</param>
        /// <param name="contentHeight">The height of the scrollable content, in reference pixels.</param>
        /// <returns>The content rectangle into which scrolling rows can be inserted.</returns>
        private RectTransform ScrollContent(RectTransform parent, float width, float height, float contentHeight)
        {
            ScrollRect scroll = parent.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 48;
            RectTransform viewport = Rect("Viewport", parent, 0, 0, width - 24, height);
            Image(viewport, new Color(0, 0, 0, 0.07f));
            viewport.gameObject.AddComponent<RectMask2D>();
            RectTransform content = Rect("Content", viewport, 0, 0, width - 24, contentHeight);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.sizeDelta = new Vector2(0, contentHeight);
            scroll.viewport = viewport;
            scroll.content = content;
            RectTransform bar = Rect("Scrollbar", parent, width - 10, 0, 5, height);
            Image(bar, new Color(1, 1, 1, 0.15f));
            Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            RectTransform sliding = Stretch("SlidingArea", bar);
            RectTransform handle = Stretch("Handle", sliding);
            scrollbar.targetGraphic = Image(handle, muted);
            scrollbar.handleRect = handle;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return content;
        }

        /// <summary>
        /// Creates a settings section heading and its divider.
        /// </summary>
        /// <param name="parent">The non-null parent transform.</param>
        /// <param name="title">The section heading.</param>
        /// <param name="y">The downward offset from the top of the parent, in reference pixels.</param>
        /// <param name="width">The width in reference pixels.</param>
        private void Section(Transform parent, string title, float y, float width)
        {
            Label(parent, title, 0, y, width, 56, 40, FontStyles.Bold);
            Image(Rect("Separator", parent, 0, y + 65, width, 2), muted);
        }
    }
}
