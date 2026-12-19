using SEE.Controls.Interactables;
using SEE.Extensions;
using SEE.Game.City;
using SEE.Graphs;
using SEE.UI;

namespace SEE.Controls.Modifiers
{
    /// <summary>
    /// Adds a line such as "Merge conflict with: origin/a, origin/b" to the tooltip
    /// of a file the selected branch of a <see cref="BranchCity"/> would conflict in.
    /// It is added to and removed from the game node by the city as the markers of
    /// merge conflicts come and go.
    /// </summary>
    /// <remarks>
    /// <see cref="ShowHoverInfo"/> already shows a tooltip when a game node is
    /// hovered over, and <see cref="Tooltip"/> holds one text only. Rather than
    /// replace that tooltip, this component gives the tooltip the same text plus
    /// its own line. It does so in <see cref="LateUpdate"/>, which runs after all
    /// hover events of the frame, those of <see cref="ShowHoverInfo"/> included,
    /// so its text is the last one given, whatever the order of the handlers.
    /// The tooltip appears only once the mouse has rested for a while, and the
    /// text it shows is the last one given by then, so it does not flicker.
    ///
    /// Only the local player sees the line, as with <see cref="ShowHoverInfo"/>.
    /// </remarks>
    internal class ShowMergeConflicts : InteractableObjectModifier
    {
        /// <summary>
        /// The name of the attribute of a node that, if set, replaces the whole
        /// tooltip; the same as in <see cref="ShowHoverInfo"/>.
        /// </summary>
        private const string hoverTextAttribute = "HoverText";

        /// <summary>
        /// Backing field for <see cref="Message"/>.
        /// </summary>
        private string message;

        /// <summary>
        /// Whether the local player hovers over the game node.
        /// </summary>
        private bool hoveredLocally;

        /// <summary>
        /// Whether the tooltip is to be given the text with <see cref="Message"/>
        /// in the next <see cref="LateUpdate"/>.
        /// </summary>
        private bool tooltipPending;

        /// <summary>
        /// The line added to the tooltip. Changing it while the game node is being
        /// hovered over updates the tooltip.
        /// </summary>
        internal string Message
        {
            get => message;
            set
            {
                message = value;
                tooltipPending = hoveredLocally;
            }
        }

        /// <summary>
        /// Subscribes to the hover events of the game node.
        /// </summary>
        private void OnEnable()
        {
            if (Interactable != null)
            {
                Interactable.HoverIn += OnHoverIn;
                Interactable.HoverOut += OnHoverOut;
            }
        }

        /// <summary>
        /// Unsubscribes from the hover events of the game node.
        /// </summary>
        private void OnDisable()
        {
            if (Interactable != null)
            {
                Interactable.HoverIn -= OnHoverIn;
                Interactable.HoverOut -= OnHoverOut;
            }
            hoveredLocally = false;
            tooltipPending = false;
        }

        /// <summary>
        /// Notes that the local player started hovering, so that the tooltip is
        /// given its text in the next <see cref="LateUpdate"/>.
        /// </summary>
        /// <param name="interactableObject">The object hovered over.</param>
        /// <param name="isInitiator">Whether the local player hovers.</param>
        private void OnHoverIn(InteractableObject interactableObject, bool isInitiator)
        {
            if (isInitiator)
            {
                hoveredLocally = true;
                tooltipPending = true;
            }
        }

        /// <summary>
        /// Notes that the local player stopped hovering. Hiding the tooltip is left
        /// to <see cref="ShowHoverInfo"/>.
        /// </summary>
        /// <param name="interactableObject">The object no longer hovered over.</param>
        /// <param name="isInitiator">Whether the local player hovered.</param>
        private void OnHoverOut(InteractableObject interactableObject, bool isInitiator)
        {
            if (isInitiator)
            {
                hoveredLocally = false;
                tooltipPending = false;
            }
        }

        /// <summary>
        /// Gives the tooltip its text with <see cref="Message"/>, if it is pending.
        /// </summary>
        private void LateUpdate()
        {
            if (tooltipPending)
            {
                tooltipPending = false;
                if (hoveredLocally)
                {
                    string baseText = BaseText();
                    Tooltip.ActivateWith(string.IsNullOrEmpty(baseText) ? message : baseText + "\n" + message);
                }
            }
        }

        /// <summary>
        /// Gives the tooltip back the text of <see cref="ShowHoverInfo"/> alone,
        /// if the local player hovers over the game node. To be called before
        /// this component is destroyed.
        /// </summary>
        internal void Withdraw()
        {
            if (hoveredLocally)
            {
                string baseText = BaseText();
                if (!string.IsNullOrEmpty(baseText))
                {
                    Tooltip.ActivateWith(baseText);
                }
            }
            hoveredLocally = false;
            tooltipPending = false;
        }

        /// <summary>
        /// The text <see cref="ShowHoverInfo"/> shows for the game node.
        /// </summary>
        /// <remarks>
        /// The same rules as ShowHoverInfo.GetHoverText, which is private: the
        /// attribute <see cref="hoverTextAttribute"/> if set, otherwise what the
        /// <see cref="TooltipSettings"/> of the city ask for, otherwise the type.
        /// </remarks>
        /// <returns>The text; null if the game node has no node.</returns>
        private string BaseText()
        {
            if (!gameObject.TryGetNode(out Node node))
            {
                return null;
            }
            if (node.TryGetString(hoverTextAttribute, out string explicitText))
            {
                return explicitText;
            }
            TooltipSettings settings = gameObject.ContainingCity()?.TooltipSettings;
            if (settings != null)
            {
                string text = TooltipContentBuilder.BuildTooltip(node, settings);
                if (!string.IsNullOrEmpty(text))
                {
                    return text;
                }
            }
            return node.Type;
        }
    }
}
