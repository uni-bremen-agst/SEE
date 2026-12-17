using Michsky.MUIP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// Animates the menu button's fill for pointer hover and deliberate keyboard navigation.
    /// MUIP disables the underlying Unity Button's color transition, so its ColorBlock is insufficient.
    /// </summary>
    internal sealed class OpeningMenuButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerDownHandler, IMoveHandler, ISelectHandler
    {
        /// <summary>The menu that coordinates pointer and keyboard highlighting.</summary>
        private OpeningMenuView menu;

        /// <summary>The underlying MUIP button and its interaction state.</summary>
        private ButtonManager button;

        /// <summary>
        /// The graphic whose fill is animated.
        /// </summary>
        private Image background;

        /// <summary>
        /// The fill restored when the button loses hover or keyboard focus.
        /// </summary>
        private Color normal;

        /// <summary>
        /// The fill used while the button is highlighted.
        /// </summary>
        private Color highlight;

        /// <summary>
        /// Whether the pointer is over this button.
        /// </summary>
        private bool pointerOver;

        /// <summary>
        /// Whether hover changes the fill, disabled for segmented tabs.
        /// </summary>
        private bool highlightOnHover = true;

        /// <summary>Optional focus outline for tabs whose fill represents the active mode.</summary>
        internal Image KeyboardFocus { private get; set; }

        /// <summary>
        /// Sets up the background graphic and keeps the button's existing navigation.
        /// </summary>
        /// <param name="button">The non-null MUIP button on this game object.</param>
        /// <param name="menu">The menu that owns the button.</param>
        /// <param name="highlightColor">The background color used for hover and keyboard focus.</param>
        internal void Initialize(ButtonManager button, OpeningMenuView menu, Color highlightColor)
        {
            this.button = button;
            this.menu = menu;
            background = GetComponent<Image>();
            highlight = highlightColor;
        }

        /// <summary>Shows hover and yields keyboard highlighting to the pointer.</summary>
        /// <param name="_">The pointer event.</param>
        public void OnPointerEnter(PointerEventData _)
        {
            pointerOver = true;
            menu.ShowKeyboardFocus = false;
        }

        /// <summary>Clears the pointer hover.</summary>
        /// <param name="_">The pointer event.</param>
        public void OnPointerExit(PointerEventData _) => pointerOver = false;

        /// <summary>Switches back to pointer highlighting when clicking with the pointer already over the button.</summary>
        /// <param name="_">The pointer event.</param>
        public void OnPointerDown(PointerEventData _) => menu.ShowKeyboardFocus = false;

        /// <summary>Shows keyboard focus even when directional input stays on this button.</summary>
        /// <param name="_">The navigation event.</param>
        public void OnMove(AxisEventData _) => menu.ShowKeyboardFocus = true;

        /// <summary>Shows focus when directional input selects this button from another control.</summary>
        /// <param name="eventData">The event that caused selection.</param>
        public void OnSelect(BaseEventData eventData)
        {
            if (eventData is AxisEventData)
            {
                menu.ShowKeyboardFocus = true;
            }
        }

        /// <summary>The fill for the current input mode and interaction state.</summary>
        private Color TargetColor
        {
            get
            {
                bool highlighted = menu.ShowKeyboardFocus
                    ? EventSystem.current?.currentSelectedGameObject == gameObject
                    : pointerOver;
                return highlighted && button.isInteractable && highlightOnHover ? highlight : normal;
            }
        }

        /// <summary>
        /// Changes the base fill, for example when selecting a different tab.
        /// </summary>
        /// <param name="color">The new normal background color.</param>
        /// <param name="highlightOnHover">Whether pointer focus should change the fill.</param>
        internal void SetNormalColor(Color color, bool highlightOnHover = true)
        {
            normal = color;
            this.highlightOnHover = highlightOnHover;
            background.color = TargetColor;
        }

        /// <summary>
        /// Interpolates the fill independently of gameplay time scale.
        /// </summary>
        private void Update()
        {
            if (KeyboardFocus != null)
            {
                KeyboardFocus.enabled = menu.ShowKeyboardFocus && button.isInteractable
                    && EventSystem.current?.currentSelectedGameObject == gameObject;
            }
            Color target = TargetColor;
            background.color = Color.Lerp(background.color, target, 1 - Mathf.Exp(-30 * Time.unscaledDeltaTime));
            if (Vector4.Distance(background.color, target) < 0.005f)
            {
                background.color = target;
            }
        }

        /// <summary>
        /// Clears stale hover state when navigating away from a page.
        /// </summary>
        private void OnDisable()
        {
            pointerOver = false;
            if (KeyboardFocus != null)
            {
                KeyboardFocus.enabled = false;
            }
            if (background != null)
            {
                background.color = normal;
            }
        }
    }
}
