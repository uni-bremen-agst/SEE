using SEE.Game.Drawable.Line;
using SEE.Controls.ReversibleActions.Drawable;
using SEE.Game.Drawable.ValueHolders;
using UnityEngine;
using SEE.Controls.ReversibleActions.Drawable.DrawShapes;

namespace SEE.Net.Actions.Drawable
{
    /// <summary>
    /// This class is responsible for drawing (<see cref="DrawFreehandAction"/>
    /// or <see cref="DrawShapesAction"/>) a line on the given drawable on all clients.
    /// </summary>
    public class DrawingFinishNetAction : DrawableNetAction
    {
        /// <summary>
        /// The line that should be drawn as <see cref="Line"/> object.
        /// </summary>
        public string LineID;

        /// <summary>
        /// Whether the loop option should be activated.
        /// </summary>
        public bool Loop;

        /// <summary>
        /// The fill-out color if the line should be filled out.
        /// </summary>
        public Color FillOutColor;

        /// <summary>
        /// Whether the fill out should be set or not.
        /// </summary>
        public bool FillOutStatus;

        /// <summary>
        /// The constructor of this action. All it does is to assign the value you pass to its fields.
        /// </summary>
        /// <param name="drawableID">The ID of the drawable on which the line should be drawn.</param>
        /// <param name="parentDrawableID">The ID of the drawable parent.</param>
        /// <param name="lineID">The name of the line.</param>
        /// <param name="loop">Whether the line should activate the loop functionality.</param>
        /// <param name="fillOutColor">The fill out color of the line; null if the line should not filled out.</param>
        public DrawingFinishNetAction(string drawableID, string parentDrawableID, string lineID, bool loop, Color? fillOutColor)
            : base(drawableID, parentDrawableID)
        {
            LineID = lineID;
            Loop = loop;
            if (fillOutColor != null)
            {
                FillOutStatus = true;
                FillOutColor = fillOutColor.Value;
            }
            else
            {
                FillOutStatus = false;
                FillOutColor = Color.clear;
            }
        }

        /// <summary>
        /// Completes the line on each receiving client and on the server.
        /// Freehand lines receive the same pivot adjustment as on the drawing client.
        /// </summary>
        /// <exception cref="System.Exception">Thrown if the drawable or line cannot be found.</exception>
        public override void ExecuteOnClient()
        {
            base.ExecuteOnClient();
            if (!string.IsNullOrWhiteSpace(LineID))
            {
                GameObject line = FindChild(LineID);
                Color? fillOutColor = FillOutStatus ? FillOutColor : (Color?)null;
                if (line.TryGetComponent(out LineValueHolder holder) && holder.FreehandLine)
                {
                    line.GetComponent<LineRenderer>().loop = Loop;
                    GameLineGeometry.SetPivot(line, fillOutColor);
                }
                else
                {
                    GameLineDrawer.FinishDrawing(line, Loop, fillOutColor);
                }
            }
            else
            {
                throw new System.Exception($"There is no line to draw.");
            }
        }
    }
}
