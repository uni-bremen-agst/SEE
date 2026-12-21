using System.Collections.Generic;
using SEE.Controls.Interactables;
using UnityEngine.Assertions;

namespace SEE.Net.Actions
{
    /// <summary>
    /// !!! IMPORTANT !!!
    ///   See <see cref="AbstractNetAction"/> before modifying this class!
    /// </summary>
    public class SetSelectNetAction : AbstractNetAction
    {
        /// <summary>
        /// Every selected object of the end point of every client. This is only used by
        /// the server.
        /// </summary>
        internal static readonly Dictionary<ulong, HashSet<InteractableObject>> SelectedObjects
            = new Dictionary<ulong, HashSet<InteractableObject>>();

        /// <summary>
        /// The id of the interactable.
        /// </summary>
        public string ID;

        /// <summary>
        /// Whether the interactable should be selected.
        /// </summary>
        public bool Select;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="interactable">The interactable to be (de)selected.</param>
        /// <param name="select">Whether the interactable should be selected.</param>
        public SetSelectNetAction(InteractableObject interactable, bool select)
        {
            Assert.IsNotNull(interactable);

            ID = interactable.name;
            Select = select;
        }

        /// <summary>
        /// Registers selections for the requesting client or removes the deselected object
        /// from all client registrations, matching the shared selection state.
        /// </summary>
        public override void ExecuteOnServer()
        {
            InteractableObject interactable = InteractableObject.Get(ID);
            if (!interactable)
            {
                return;
            }

            if (Select)
            {
                ulong requester = Requester;
                if (!SelectedObjects.TryGetValue(requester, out HashSet<InteractableObject> interactables))
                {
                    interactables = new HashSet<InteractableObject>();
                    SelectedObjects.Add(requester, interactables);
                }
                interactables.Add(interactable);
            }
            else
            {
                // A shared deselection applies to the object regardless of who selected it.
                foreach (ulong clientId in new List<ulong>(SelectedObjects.Keys))
                {
                    HashSet<InteractableObject> interactables = SelectedObjects[clientId];
                    if (interactables.Remove(interactable) && interactables.Count == 0)
                    {
                        SelectedObjects.Remove(clientId);
                    }
                }
            }
        }

        /// <summary>
        /// Applies the shared selection state if the object exists and its selection state differs.
        /// Repeated selection actions, including synchronization replays, have no effect.
        /// </summary>
        public override void ExecuteOnClient()
        {
            InteractableObject interactable = InteractableObject.Get(ID);
            if (interactable && interactable.IsSelected != Select)
            {
                interactable.SetSelect(Select, false);
            }
        }
    }
}
