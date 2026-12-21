using HighlightPlus;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using SEE;
using SEE.Controls;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.Graphs;
using SEE.GraphElementRefs;
using SEE.Tools.CypherQueryEngine;
using SEE.Utils;

namespace SEE.UI.Window.CypherQueryWindow
{
    /// <summary>
    /// Represents cell of the result table of a query.
    /// A CypherQueryWindowCell contains a GraphElement or values.
    /// </summary>
    public class CypherQueryWindowCell : MonoBehaviour //: PlatformDependentComponent
    {
        /// <summary>
        /// GraphElement this cell contains.
        /// May be null.
        /// </summary>
        public GraphElement Element { get; private set; }

        /// <summary>
        /// Reference from the GraphElement to a game node or edge in unity.
        /// May be null.
        /// </summary>
        public GraphElementRef Reference { get; private set; }

        /// <summary>
        /// UI element of a cell.
        /// If the cell contains a GraphElement, it can be clicked (see HighlightFromCell).
        /// If the cell contains only a value, then it is not clickable.
        /// </summary>
        private Button button;

        /// <summary>
        /// Text of the button. Shows either the value or GraphElement in string form.
        /// </summary>
        private TMP_Text buttonText;

        /// <summary>
        /// Initializes a Cell with a GraphElement or value. Used by CypherQueryRow.
        /// </summary>
        /// <param name="value">The GraphElement or value like string or integer.</param>
        /// <param name="r">Cells may Initialize with a GraphElementRef.</param>
        public void Initialize(object value, GraphElementRef r = null)
        {
            button = transform
            .Find("Button")
            .gameObject
            .MustGetComponent<Button>();

            buttonText = button.transform
            .Find("Text (TMP)")
            .gameObject
            .GetComponentInChildren<TMP_Text>();

            if (value is GraphElement element)
            {
                this.Element = element;
                this.Reference = r;
                buttonText.text = element.ToShortString();
                button.interactable = true;
                button.onClick.AddListener(HighlightFromCell);
            }
            else
            {
                buttonText.text = value?.ToString() ?? "null";
                button.interactable = false;
            }
        }

        /// <summary>
        /// Initializes a cell for the header.
        /// Always contains a string and has a different color than normal cells.
        /// </summary>
        /// <param name="text">Name of a column.</param>
        public void InitializeHeader(string text)
        {
            button = transform
            .Find("Button")
            .gameObject
            .MustGetComponent<Button>();

            buttonText = button.transform
            .Find("Text (TMP)")
            .gameObject
            .GetComponentInChildren<TMP_Text>();

            buttonText.text = text;
            button.interactable = false;

            // Hier Farbe
            var colors = button.colors;
            colors.disabledColor = new Color(0.25f, 0.25f, 0.25f);
            button.colors = colors;

            buttonText.color = Color.white;
        }

        /// <summary>
        /// Help for formatting.
        /// preferredWidth of the buttonText in the cell.
        /// </summary>
        public float PreferredWidth
        {
            get
            {
                return buttonText.preferredWidth;
            }
        }

        /// <summary>
        /// Used for formatting.
        /// Sets the Width for the cell in the UI.
        /// </summary>
        /// <param name="width">width to be set.</param>
        public void SetWidth(float width)
        {
            LayoutElement layoutElement = GetComponent<LayoutElement>();

            layoutElement.preferredWidth = width;
        }

        /// <summary>
        ///  Clicking on the cell will highlight the game object in if this cell has a reference to it.
        ///  Clicking the cell again will make the highlight yellow again.
        /// </summary>
        private void HighlightFromCell()
        {
            if (Reference != null) {
                GameObject g = Reference.gameObject;
                HighlightEffect effect = g.GetHighlightEffect();
                if (effect.outlineColor == Color.yellow) {
                    effect.outlineColor = Color.red;
                    effect.glowHQColor = Color.red;
                } else
                {
                    effect.outlineColor = Color.yellow;
                    effect.glowHQColor = Color.yellow;
                }
            }
        }
    }
}
