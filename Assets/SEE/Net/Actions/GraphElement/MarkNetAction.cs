using SEE.SceneManipulation;

namespace SEE.Net.Actions.GraphElement
{
    /// <summary>
    /// Propagates the marking or unmarking of a game node to all clients.
    /// </summary>
    /// <remarks>The visual marking itself is done by <see cref="GameNodeMarker"/>.</remarks>
    public class MarkNetAction : NodeNetAction
    {
        /// <summary>
        /// True if the game node is to be marked; false if its mark is to be removed.
        /// The requested state is transferred rather than a toggle so that clients
        /// stay consistent even if they receive the same action twice.
        /// </summary>
        public bool Mark;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="gameNodeID">The unique name of the game node to be marked or unmarked.</param>
        /// <param name="mark">True if the game node is to be marked; false if its mark is to be removed.</param>
        public MarkNetAction(string gameNodeID, bool mark) : base(gameNodeID)
        {
            Mark = mark;
        }

        /// <summary>
        /// Marks or unmarks the game node on the client.
        /// </summary>
        /// <exception cref="System.Exception">Thrown if there is no game node with the
        /// given ID on the client.</exception>
        public override void ExecuteOnClient()
        {
            GameNodeMarker.SetMarked(Find(GraphElementID), Mark);
        }
    }
}
