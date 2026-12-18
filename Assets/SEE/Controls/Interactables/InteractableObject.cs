using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Assertions;
using SEE.Audio;
using SEE.Game;
using SEE.Game.Avatars;
using SEE.Net.Actions;
using SEE.UserSettings;
using SEE.Utils;

namespace SEE.Controls.Interactables
{
    /// <summary>
    /// <see cref="InteractableObject"/> components can be attached to
    /// different kinds of objects such as game nodes or edges but also
    /// markers or scroll views in metric charts. A <see cref="HoverFlag"/>
    /// indicates to which kind of game object the hovering event relates to.
    /// A <see cref="HoverFlag"/> is used as a single bit that occurs in
    /// hovering flags.
    /// </summary>
    public enum HoverFlag
    {
        /// <summary>
        /// Nothing is being hovered over.
        /// </summary>
        None = 0x0,
        /// <summary>
        /// An object in the city world is being hovered over (game nodes or edges
        /// and the like).
        /// </summary>
        World = 0x1,
        /// <summary>
        /// A marker in a chart is being hovered over.
        /// </summary>
        ChartMarker = 0x2,
        /// <summary>
        /// Multiple markers in a chart are being hovered over (within a
        /// rectangular bound).
        /// </summary>
        ChartMultiSelect = 0x4,
        /// <summary>
        /// The scroll view of a metric chart is being hovered over.
        /// </summary>
        ChartScrollViewToggle = 0x8,
    }

    /// <summary>
    /// User-interactable objects reacting to hovering, selecting, grabbing.
    /// <see cref="InteractableObject"/> components can be attached to
    /// different kinds of objects such as game nodes or edges but also
    /// markers or scroll views in metric charts.
    /// </summary>
    public abstract class InteractableObject : InteractableObjectBase
    {
        /// <inheritdoc />
        public override int InteractableLayer => Layers.InteractableGraphObjects;

        /// <inheritdoc />
        public override int NonInteractableLayer => Layers.NonInteractableGraphObjects;

        /// <inheritdoc />
        public override Color? HitColor => hitColor;

        /// <summary>
        /// Backing field for the <see cref="HitColor"/> property.
        /// </summary>
        protected Color hitColor = LaserPointer.HitColor;

        // Tutorial on grabbing objects:
        // https://www.youtube.com/watch?v=MKOc8J877tI&t=15s

        // These are the messages the hand sends to objects that it is interacting with:
        //
        // OnHandHoverBegin:       Sent when the hand first starts hovering over the object
        // HandHoverUpdate:        Sent every frame that the hand is hovering over the object
        // OnHandHoverEnd:         Sent when the hand stops hovering over the object
        // OnAttachedToHand:       Sent when the object gets attached to the hand
        // HandAttachedUpdate:     Sent every frame while the object is attached to the hand
        // OnDetachedFromHand:     Sent when the object gets detached from the hand
        // OnHandFocusLost:        Sent when an attached object loses focus because something else has been attached to the hand
        // OnHandFocusAcquired:    Sent when an attached object gains focus because the previous focus object has been detached from the hand
        //
        // See https://valvesoftware.github.io/steamvr_unity_plugin/articles/Interaction-System.html

        /// <summary>
        /// The interactable objects.
        /// </summary>
        private static readonly Dictionary<string, InteractableObject> idToInteractableObjectDict = new();

        /// <summary>
        /// The name under which this component is registered for interaction lookup.
        /// </summary>
        private string registeredId;

        /// <summary>
        /// Whether destruction of this component or its GameObject has been requested through Destroyer.
        /// </summary>
        private bool destructionScheduled;

        /// <summary>
        /// The hovered objects.
        /// </summary>
        public static readonly HashSet<InteractableObject> HoveredObjects = new();

        /// <summary>
        /// The object currently hovered over in the world by the local player.
        /// Only local world hover changes or destruction of that object may change this reference.
        /// </summary>
        public static InteractableObject HoveredObjectWithWorldFlag { get; private set; }

        /// <summary>
        /// Whether the local player is hovering over this object in the world.
        /// This state is independent of hover flags received from other players.
        /// </summary>
        private bool isLocallyWorldHovered;

        /// <summary>
        /// The selected objects.
        /// </summary>
        public static readonly HashSet<InteractableObject> SelectedObjects = new();

        /// <summary>
        /// The grabbed objects.
        /// </summary>
        public static readonly HashSet<InteractableObject> GrabbedObjects = new();

        /// <summary>
        /// If multiple objects should be selectable at the same time.
        /// </summary>
        public static bool MultiSelectionAllowed = true;

        /// <summary>
        /// A bit vector for hovering flags. Each flag is a bit as defined in <see cref="HoverFlag"/>.
        /// If the bit is set, this <see cref="InteractableObject"/> is to be considered hovered over for interaction
        /// events in the respective scope of interactable objects.
        ///
        /// For instance, if this <see cref="InteractableObject"/> is attached to a game object representing
        /// a graph element in a code city, then <see cref="HoverFlag.World"/> would be set and whenever
        /// a hovering event occurs relating to <see cref="HoverFlag.World"/> objects, the graph element
        /// will be considered being hovered over.
        ///
        /// If instead this <see cref="InteractableObject"/> is attached to a marker in a metric chart, then
        /// <see cref="HoverFlag.ChartMarker"/> will be set. If a hovering event occurs relating
        /// to <see cref="HoverFlag.World"/> objects, the marker will not be considered being hovered over.
        /// </summary>
        private uint HoverFlags { get; set; } = 0;

        /// <summary>
        /// Whether the object is currently hovered over by e.g. the mouse or the VR
        /// controller (no matter what kind of element it is, e.g. city object,
        /// metric marker, etc.).
        /// </summary>
        public bool IsHovered => HoverFlags != 0;

        /// <summary>
        /// Whether the given hover flag is set.
        /// </summary>
        /// <param name="flag">The flag to check.</param>
        /// <returns>True if the given flag is set, false
        /// otherwise.</returns>
        public bool IsHoverFlagSet(HoverFlag flag) => (HoverFlags & (uint)flag) != 0;

        /// <summary>
        /// Whether the object is currently selected by e.g. the mouse or the VR
        /// controller.
        /// </summary>
        public bool IsSelected { get; private set; }

        /// <summary>
        /// Whether the object is currently grabbed by e.g. the mouse or the VR
        /// controller.
        /// </summary>
        public bool IsGrabbed { get; private set; }

        /// <summary>
        /// Marks this component as scheduled for destruction, allowing a replacement with the same ID.
        /// The current registration remains available until interaction cleanup or replacement.
        /// </summary>
        internal void MarkForDestruction()
        {
            destructionScheduled = true;
        }

        /// <summary>
        /// Initializes the interaction state and registers this component by its GameObject name.
        /// A live component with the same name is only replaced if its destruction has been scheduled.
        /// </summary>
        protected virtual void Awake()
        {
            hitColor = Color.green;
            string id = gameObject.name;
            if (idToInteractableObjectDict.TryGetValue(id, out InteractableObject registered) && registered != null)
            {
                if (!registered.destructionScheduled)
                {
                    Debug.LogWarning($"An interactable with ID '{id}' is already registered.\n");
                    return;
                }

                // Release the predecessor's interactions while its ID still resolves to that component.
                try
                {
                    registered.ReleaseInteractionsAndRegistration();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }

            idToInteractableObjectDict[id] = this;
            registeredId = id;
        }

        /// <summary>
        /// Releases active interactions and removes this component's registration on destruction.
        /// </summary>
        protected virtual void OnDestroy()
        {
            ReleaseInteractionsAndRegistration();
        }

        /// <summary>
        /// Releases active interactions before removing this component from the interaction lookup.
        /// Releases local world hovering even if a remote action has already cleared the shared hover flags.
        /// Only removes the registration owned by this component, even if interaction cleanup fails.
        /// May be called before deferred destruction to transfer the registration to a replacement.
        /// </summary>
        private void ReleaseInteractionsAndRegistration()
        {
            try
            {
                if (IsHovered || isLocallyWorldHovered)
                {
                    SetHoverFlags(0, true);
                }

                if (IsSelected)
                {
                    SetSelect(false, true);
                }

                if (IsGrabbed)
                {
                    SetGrab(false, true);
                }
            }
            finally
            {
                if (ReferenceEquals(HoveredObjectWithWorldFlag, this))
                {
                    HoveredObjectWithWorldFlag = null;
                }
                isLocallyWorldHovered = false;

                if (registeredId != null
                    && idToInteractableObjectDict.TryGetValue(registeredId, out InteractableObject registered)
                    && ReferenceEquals(registered, this))
                {
                    idToInteractableObjectDict.Remove(registeredId);
                }
                registeredId = null;
            }
        }

        /// <summary>
        /// Returns the interactable object of given <paramref name="id"/>
        /// or null, if it does not exist.
        /// </summary>
        /// <param name="id">The id of the interactable object.</param>
        /// <returns>The interactable with the given <paramref name="id"/>;
        /// null if none exists.</returns>
        public static InteractableObject Get(string id)
        {
            idToInteractableObjectDict.TryGetValue(id, out InteractableObject result);
            return result;
        }

        #region Interaction

        /// <summary>
        /// Whether the object is currently interactable (at the given hit point).
        /// <para>
        /// If the object is grabbed, it is not interactable.
        /// </para><para>
        /// See <see cref="InteractableAuxiliaryObject.IsInteractable(Vector3?)"/> for inherited base functionality.
        /// </para>
        /// </summary>
        /// <param name="point">The hit point on the object.</param>
        new public bool IsInteractable(Vector3? point = null)
        {
            if (IsGrabbed)
            {
                // A grabbed object is never interactable.
                return false;
            }
            return base.IsInteractable(point);
        }

        /// <summary>
        /// Sets <see cref="HoverFlags"/> and updates <see cref="HoveredObjects"/>.
        /// Raises <see cref="HoverIn"/> and <see cref="AnyHoverIn"/> if the resulting flags are nonzero,
        /// or <see cref="HoverOut"/> and <see cref="AnyHoverOut"/> otherwise.
        /// Local changes additionally raise <see cref="LocalHoverIn"/> and <see cref="LocalAnyHoverIn"/>,
        /// or <see cref="LocalHoverOut"/> and <see cref="LocalAnyHoverOut"/>, respectively.
        /// Local changes update the local world hover target and send a <see cref="SetHoverNetAction"/>.
        /// Remote changes do not modify the local world hover target.
        /// </summary>
        /// <param name="hoverFlags">The new hover flags.</param>
        /// <param name="isInitiator">Whether the change was initiated by the local player.</param>
        public void SetHoverFlags(uint hoverFlags, bool isInitiator)
        {
            ApplyHoverFlags(hoverFlags, isInitiator, isInitiator);
        }

        /// <summary>
        /// Applies hover flags and notifies local and remote interaction listeners.
        /// Tracks local world hovering separately so that changes initiated by other players cannot
        /// invalidate the local world hover target or suppress a local hover transition.
        /// </summary>
        /// <param name="hoverFlags">The new hover flags.</param>
        /// <param name="isInitiator">Whether the change was initiated by the local player.</param>
        /// <param name="updateLocalWorldHover">
        /// Whether the change explicitly sets or clears the local world hover state.
        /// </param>
        private void ApplyHoverFlags(uint hoverFlags, bool isInitiator, bool updateLocalWorldHover)
        {
            bool worldHovered = (hoverFlags & (uint)HoverFlag.World) != 0;
            bool localWorldHoverChanged = updateLocalWorldHover
                && (isLocallyWorldHovered != worldHovered
                    || worldHovered && !ReferenceEquals(HoveredObjectWithWorldFlag, this));
#if UNITY_EDITOR
            if (hoverFlags == HoverFlags && !localWorldHoverChanged)
            {
                string message = "Flags to be set are identical to the active flags. Active flags:";
                HoverFlag[] flags = (HoverFlag[])Enum.GetValues(typeof(HoverFlag));
                foreach (HoverFlag flag in flags)
                {
                    message += $"\n\t{flag}: {(IsHoverFlagSet(flag) ? "Yes" : "No")}";
                }

                Debug.LogWarning(message);
                return;
            }
#endif
            HoverFlags = hoverFlags;
            if (localWorldHoverChanged)
            {
                isLocallyWorldHovered = worldHovered;
                if (worldHovered)
                {
                    HoveredObjectWithWorldFlag = this;
                }
                else if (ReferenceEquals(HoveredObjectWithWorldFlag, this))
                {
                    HoveredObjectWithWorldFlag = null;
                }
            }

            if (IsHovered)
            {
                HoverIn?.Invoke(this, isInitiator);
                AnyHoverIn?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    LocalHoverIn?.Invoke(this);
                    LocalAnyHoverIn?.Invoke(this);
                    AudioManagerImpl.EnqueueSoundEffect(IAudioManager.SoundEffect.HoverSound, gameObject);
                }
                HoveredObjects.Add(this);
            }
            else
            {
                HoverOut?.Invoke(this, isInitiator);
                AnyHoverOut?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    LocalHoverOut?.Invoke(this);
                    LocalAnyHoverOut?.Invoke(this);
                }
                HoveredObjects.Remove(this);
            }

            if (isInitiator)
            {
                // A remote world hover must not become a local registration through a chart hover action.
                uint localFlags = isLocallyWorldHovered
                    ? hoverFlags | (uint)HoverFlag.World
                    : hoverFlags & ~(uint)HoverFlag.World;
                new SetHoverNetAction(this, localFlags).Execute();
            }
        }

        /// <summary>
        /// Sets or clears a single hover flag while preserving the other flags.
        /// Only a local change to <see cref="HoverFlag.World"/> may change the local world hover target.
        /// </summary>
        /// <param name="hoverFlag">The flag to be set or unset.</param>
        /// <param name="setFlag">Whether the flag should be set.</param>
        /// <param name="isInitiator">Whether the change was initiated by the local player.</param>
        public void SetHoverFlag(HoverFlag hoverFlag, bool setFlag, bool isInitiator)
        {
            uint hoverFlags = HoverFlags;
            if (isInitiator && isLocallyWorldHovered)
            {
                hoverFlags |= (uint)HoverFlag.World;
            }

            if (setFlag)
            {
                hoverFlags |= (uint)hoverFlag;
            }
            else
            {
                hoverFlags &= ~(uint)hoverFlag;
            }

            bool updateLocalWorldHover = isInitiator && (hoverFlag & HoverFlag.World) != 0;
            ApplyHoverFlags(hoverFlags, isInitiator, updateLocalWorldHover);
        }

        /// <summary>
        /// Unhovers all objects, including the local world hover target if a remote action
        /// has already removed it from <see cref="HoveredObjects"/>.
        /// </summary>
        /// <param name="isInitiator">Whether the change was initiated by the local player.</param>
        public static void UnhoverAll(bool isInitiator)
        {
            while (HoveredObjects.Count != 0)
            {
                HoveredObjects.ElementAt(HoveredObjects.Count - 1).SetHoverFlags(0, isInitiator);
            }

            if (isInitiator && HoveredObjectWithWorldFlag != null)
            {
                HoveredObjectWithWorldFlag.SetHoverFlags(0, true);
            }
        }

        /// <summary>
        /// Marks the game object this <see cref="InteractableObject"/> is attached to for selection
        /// and triggers the necessary events accordingly.
        ///
        /// As a side effect, this <see cref="InteractableObject"/> will be added or removed,
        /// respectively, to <see cref="SelectedObjects"/> depending upon <paramref name="select"/>.
        /// </summary>
        /// <param name="select">Whether this object should be selected.</param>
        /// <param name="isInitiator">Whether this client is initiating the selection action.</param>
        public void SetSelect(bool select, bool isInitiator)
        {
            Assert.IsTrue(IsSelected != select);

            if (select && !MultiSelectionAllowed && SelectedObjects.Count > 0)
            {
                return;
            }

            IsSelected = select;

            if (select)
            {
                // Update all selected object list
                SelectedObjects.Add(this);

                Highlight();

                // Invoke events
                SelectIn?.Invoke(this, isInitiator);
                AnySelectIn?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    // The local player has selected this object and needs to be informed about it.
                    // Non-local player are not concerned here.
                    LocalSelectIn?.Invoke(this);
                    LocalAnySelectIn?.Invoke(this);
                }
            }
            else
            {
                // Update all selected object list
                SelectedObjects.Remove(this);

                Unhighlight();

                // Invoke events
                SelectOut?.Invoke(this, isInitiator);
                AnySelectOut?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    // The local player has deselected this object and needs to be informed about it.
                    // Non-local player are not concerned here.
                    LocalSelectOut?.Invoke(this);
                    LocalAnySelectOut?.Invoke(this);
                }
            }

            if (isInitiator)
            {
                new SetSelectNetAction(this, select).Execute();
            }
        }

        /// <summary>
        /// Visually emphasizes this object for selection.
        /// </summary>
        protected abstract void Highlight();

        /// <summary>
        /// Stops the visual emphasis of this object for selection.
        /// </summary>
        protected abstract void Unhighlight();

        /// <summary>
        /// Deselects all currently selected interactable objects and invokes the
        /// <see cref="ReplaceSelect"/> event.
        /// </summary>
        /// <param name="isInitiator">Whether this client is initiating the action.</param>
        public static void UnselectAll(bool isInitiator) => UnselectAllInternal(isInitiator, true);

        /// <summary>
        /// Deselects all currently selected interactable objects and invokes the
        /// <see cref="ReplaceSelect"/> event, if <paramref name="invokeReplaceEvent"/> is true.
        /// </summary>
        /// <param name="isInitiator">Whether this client is initiating the action.</param>
        /// <param name="invokeReplaceEvent">Whether the replace event should be invoked.</param>
        private static void UnselectAllInternal(bool isInitiator, bool invokeReplaceEvent)
        {
            List<InteractableObject> replaced = SelectedObjects.ToList();
            List<InteractableObject> by = new();
            if (replaced.Count > 0 || by.Count > 0)
            {
                // Note: This is no endless loop because SetSelect will remove this
                // InteractableObject from SelectedObjects.
                while (SelectedObjects.Count != 0)
                {
                    SelectedObjects.ElementAt(SelectedObjects.Count - 1).SetSelect(false, isInitiator);
                }

                if (invokeReplaceEvent)
                {
                    ReplaceSelect?.Invoke(replaced, by, isInitiator);
                }
            }
        }

        /// <summary>
        /// Replaces current selection by <paramref name="interactableObject"/> and invokes the
        /// replace event.
        /// </summary>
        /// <param name="interactableObject">The new selected object.</param>
        /// <param name="isInitiator">Whether this client is initiating the action.</param>
        public static void ReplaceSelection(InteractableObject interactableObject, bool isInitiator)
        {
            List<InteractableObject> replaced = SelectedObjects.ToList();
            List<InteractableObject> by = new(1);
            if (interactableObject)
            {
                by.Add(interactableObject);
            }

            if (replaced.Count > 0 || by.Count > 0)
            {
                UnselectAllInternal(isInitiator, false);
                if (interactableObject)
                {
                    interactableObject.SetSelect(true, isInitiator);
                }

                ReplaceSelect?.Invoke(replaced, by, isInitiator);
            }
        }

        /// <summary>
        /// Visually emphasizes this object for grabbing.
        /// </summary>
        /// <param name="grab">Whether this object should be grabbed.</param>
        /// <param name="isInitiator">Whether this client is initiating the grabbing action.</param>
        public void SetGrab(bool grab, bool isInitiator)
        {
            //Assert.IsTrue(IsGrabbed != grab);

            IsGrabbed = grab;

            if (grab)
            {
                GrabIn?.Invoke(this, isInitiator);
                AnyGrabIn?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    // The local player has grabbed this object and needs to be informed about it.
                    // Non-local player are not concerned here.
                    LocalGrabIn?.Invoke(this);
                    LocalAnyGrabIn?.Invoke(this);
                }

                GrabbedObjects.Add(this);
            }
            else
            {
                GrabOut?.Invoke(this, isInitiator);
                AnyGrabOut?.Invoke(this, isInitiator);
                if (isInitiator)
                {
                    // The local player has finished grabbing this object and needs to be informed about it.
                    // Non-local player are not concerned here.
                    LocalGrabOut?.Invoke(this);
                    LocalAnyGrabOut?.Invoke(this);
                }

                GrabbedObjects.Remove(this);
            }

            if (isInitiator)
            {
                new SetGrabNetAction(this, grab).Execute();
            }
        }

        /// <summary>
        /// Ungrabs all objects.
        /// </summary>
        /// <param name="isInitiator">Whether this client is initiating the grabbing action.</param>
        public static void UngrabAll(bool isInitiator)
        {
            while (GrabbedObjects.Count != 0)
            {
                GrabbedObjects.ElementAt(GrabbedObjects.Count - 1).SetGrab(false, isInitiator);
            }
        }

        #endregion

        #region Events

        ///------------------------------------------------------------------
        /// Actions can register on selection, hovering, and grabbing events.
        /// Then they will be invoked if those events occur.
        ///------------------------------------------------------------------
        ///
        /// ----------------------------
        /// Hovering event system
        /// ----------------------------
        /// <summary>
        /// A delegate to be called when a hovering event has happened (hover over
        /// or hover off the game object) in circumstances where a distinction between
        /// remote or local players must be made.
        /// </summary>
        /// <param name="interactableObject">The object being hovered over (or no longer being hovered over).</param>
        /// <param name="isInitiator">True if a local player initiated this call.</param>
        public delegate void MultiPlayerHoverAction(InteractableObject interactableObject, bool isInitiator);

        /// <summary>
        /// A delegate to be called when a hovering event has happened (hover over
        /// or hover off the game object). This delegate is intended to be used in
        /// circumstances where no distinction between remote or local players needs
        /// to be made.
        /// </summary>
        /// <param name="interactableObject">The object being hovered over (or no longer being hovered over).</param>
        public delegate void LocalPlayerHoverAction(InteractableObject interactableObject);

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is
        /// being hovered over. Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerHoverAction HoverIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is
        /// no longer hovered over. Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerHoverAction HoverOut;

        /// <summary>
        /// Event to be triggered when any <see cref="InteractableObject"/> is being hovered over.
        /// It can be used for actions of a player. Rather than requiring a player to register
        /// for all existing instances of <see cref="InteractableObject"/> it is interested in,
        /// the player just registers on this event here and gets notified whenever any
        /// <see cref="InteractableObject"/> is hovered over. The player must make the distinction
        /// whether it is interested in this <see cref="InteractableObject"/> at all.
        /// Intended for multiplayer actions.
        ///
        /// Note: This event is declared static so that it is independent of a particular
        /// <see cref="InteractableObject"/>.
        /// </summary>
        public static event MultiPlayerHoverAction AnyHoverIn;

        /// <summary>
        /// Event to be triggered when any <see cref="InteractableObject"/> is no longer being hovered over.
        /// It can be used for actions of a player. Rather than requiring a player to register
        /// for all existing instances of <see cref="InteractableObject"/> it is interested in,
        /// the player just registers on this event here and gets notified whenever any
        /// <see cref="InteractableObject"/> is no longer being hovered over. The player must make the distinction
        /// whether it is interested in this <see cref="InteractableObject"/> at all.
        /// Intended for multiplayer actions.
        ///
        /// Note: This event is declared static so that it is independent of a particular
        /// <see cref="InteractableObject"/>.
        /// </summary>
        public static event MultiPlayerHoverAction AnyHoverOut;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is
        /// being hovered over. Intended for actions to be executed only locally.
        /// </summary>
        public event LocalPlayerHoverAction LocalHoverIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is
        /// no longer hovered over. Intended for actions to be executed only locally.
        /// </summary>
        public event LocalPlayerHoverAction LocalHoverOut;

        /// <summary>
        /// Event to be triggered when any <see cref="InteractableObject"/> is being hovered over.
        /// It can be used for actions of a player. Rather than requiring a player to register
        /// for all existing instances of <see cref="InteractableObject"/> it is interested in,
        /// the player just registers on this event here and gets notified whenever any
        /// <see cref="InteractableObject"/> is hovered over. The player must make the distinction
        /// whether it is interested in this <see cref="InteractableObject"/> at all.
        /// Intended for actions to be executed only locally.
        ///
        /// Note: This event is declared static so that it is independent of a particular
        /// <see cref="InteractableObject"/>.
        /// </summary>
        public static event LocalPlayerHoverAction LocalAnyHoverIn;

        /// <summary>
        /// Event to be triggered when any <see cref="InteractableObject"/> is no longer being hovered over.
        /// It can be used for actions of a player. Rather than requiring a player to register
        /// for all existing instances of <see cref="InteractableObject"/> it is interested in,
        /// the player just registers on this event here and gets notified whenever any
        /// <see cref="InteractableObject"/> is no longer being hovered over. The player must make the distinction
        /// whether it is interested in this <see cref="InteractableObject"/> at all.
        /// Intended for actions to be executed only locally.
        ///
        /// Note: This event is declared static so that it is independent of a particular
        /// <see cref="InteractableObject"/>.
        /// </summary>
        public static event LocalPlayerHoverAction LocalAnyHoverOut;

        /// ----------------------------
        /// Selection event system
        /// ----------------------------
        /// <summary>
        /// A delegate to be called when a selection event has happened (selecting
        /// or deselecting the game object). Intended for multiplayer actions.
        /// </summary>
        /// <param name="interactableObject">The object being selected.</param>
        /// <param name="isInitiator">True if a local user initiated this call.</param>
        public delegate void MultiPlayerSelectAction(InteractableObject interactableObject, bool isInitiator);

        public delegate void MulitPlayerReplaceSelectAction(List<InteractableObject> replaced,
            List<InteractableObject> by, bool isInitiator);

        /// <summary>
        /// A delegate to be called when a selection event has happened (selecting
        /// or deselecting the game object). Intended for actions of a local player only.
        /// </summary>
        /// <param name="interactableObject">The object being selected.</param>
        public delegate void LocalPlayerSelectAction(InteractableObject interactableObject);

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is being selected.
        /// Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerSelectAction SelectIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is no longer selected.
        /// Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerSelectAction SelectOut;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is being selected.
        /// Intended for multiplayer actions.
        /// </summary>
        public static event MultiPlayerSelectAction AnySelectIn;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is no longer selected.
        /// Intended for multiplayer actions.
        /// </summary>
        public static event MultiPlayerSelectAction AnySelectOut;

        public static event MulitPlayerReplaceSelectAction ReplaceSelect;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is being selected.
        /// Intended for actions of only the local player.
        /// </summary>
        public event LocalPlayerSelectAction LocalSelectIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is not longer selected.
        /// Intended for actions of only the local player.
        /// </summary>
        public event LocalPlayerSelectAction LocalSelectOut;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is being selected.
        /// Intended for actions of only the local player.
        /// </summary>
        public static event LocalPlayerSelectAction LocalAnySelectIn;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is no longer selected.
        /// Intended for actions of only the local player.
        /// </summary>
        public static event LocalPlayerSelectAction LocalAnySelectOut;

        /// ----------------------------
        /// Grabbing event system
        /// ----------------------------
        /// <summary>
        /// A delegate to be called when a grab event has happened (grabbing
        /// or releasing the game object). Intended for multiplayer actions.
        /// </summary>
        /// <param name="interactableObject">The object being grabbed (or no longer grabbed).</param>
        /// <param name="isInitiator">True if a local user initiated this call.</param>
        public delegate void MultiPlayerGrabAction(InteractableObject interactableObject, bool isInitiator);

        /// <summary>
        /// A delegate to be called when a grab event has happened (grabbing
        /// or releasing the game object). Intended for actions of the local player only.
        /// </summary>
        /// <param name="interactableObject">The object being grabbed (or no longer grabbed).</param>
        public delegate void LocalPlayerGrabAction(InteractableObject interactableObject);

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is being grabbed.
        /// Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerGrabAction GrabIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is no longer grabbed.
        /// Intended for multiplayer actions.
        /// </summary>
        public event MultiPlayerGrabAction GrabOut;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is being grabbed.
        /// Intended for multiplayer actions.
        /// </summary>
        public static event MultiPlayerGrabAction AnyGrabIn;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is no longer grabbed.
        /// Intended for multiplayer actions.
        /// </summary>
        public static event MultiPlayerGrabAction AnyGrabOut;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is being grabbed.
        /// Intended for actions of the local player only.
        /// </summary>
        public event LocalPlayerGrabAction LocalGrabIn;

        /// <summary>
        /// Event to be triggered when this particular <see cref="InteractableObject"/> is being grabbed.
        /// Intended for actions of the local player only.
        /// </summary>
        public event LocalPlayerGrabAction LocalGrabOut;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is being grabbed.
        /// Intended for actions of the local player only.
        /// </summary>
        public static event LocalPlayerGrabAction LocalAnyGrabIn;

        /// <summary>
        /// Event to be triggered when any instance of <see cref="InteractableObject"/> is no longer grabbed.
        /// Intended for actions of the local player only.
        /// </summary>
        public static event LocalPlayerGrabAction LocalAnyGrabOut;

        //----------------------------------------------------------------
        // Mouse actions
        //----------------------------------------------------------------

        /// <summary>
        /// The mouse cursor entered a GUIElement or Collider.
        /// </summary>
        private void OnMouseEnter()
        {
            if (UserSetting.IsDesktop
                && !Raycasting.IsMouseOverGUI() && IsInteractable())
            {
                SetHoverFlag(HoverFlag.World, true, true);
            }
        }

        /// <summary>
        /// Updates local world hovering while the mouse cursor remains above a collider.
        /// Clears the local world hover when a GUI element blocks interaction or the object becomes non-interactable.
        /// </summary>
        private void OnMouseOver()
        {
            if (UserSetting.IsDesktop)
            {
                bool isMouseOverGUI = Raycasting.IsMouseOverGUI();
                bool isInteractable = IsInteractable();
                if (isLocallyWorldHovered && (isMouseOverGUI || !isInteractable))
                {
                    SetHoverFlag(HoverFlag.World, false, true);
                }
                else if (!isLocallyWorldHovered && !isMouseOverGUI && isInteractable)
                {
                    SetHoverFlag(HoverFlag.World, true, true);
                }
            }
        }

        /// <summary>
        /// Ends local world hovering when the desktop mouse cursor leaves the collider.
        /// </summary>
        private void OnMouseExit()
        {
            if (UserSetting.IsDesktop && isLocallyWorldHovered)
            {
                SetHoverFlag(HoverFlag.World, false, true);
            }
        }
        #endregion
    }
}
