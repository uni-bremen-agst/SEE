using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Serialization;

namespace SEE.UI.Window
{
    /// <summary>
    /// Manages an ordered collection of windows and their active selection.
    /// Windows are registered and removed through the public API, while
    /// their visual representation is synchronized during subsequent updates.
    /// The platform-specific implementation arranges the windows and
    /// manages their visibility and interaction.
    /// </summary>
    public partial class WindowSpace : PlatformDependentComponent
    {
        /// <summary>
        /// Returns a <b>read-only wrapper</b> around the list of active windows.
        /// </summary>
        public IList<BaseWindow> Windows => windows.AsReadOnly();

        /// <summary>
        /// Path to the code space prefab, in which all windows will be contained.
        /// </summary>
        private const string windowSpacePrefab = "Prefabs/UI/WindowSpace";

        /// <summary>
        /// Name of the game object containing the windows.
        /// Can only be changed before <see cref="Start"/> has been called.
        /// </summary>
        [FormerlySerializedAs("CodeSpaceName")]
        public string WindowSpaceName = "WindowSpace";

        /// <summary>
        /// Invoked immediately after a window is registered with this
        /// window space. Its visual representation may not yet exist,
        /// because window initialization is processed during updates.
        /// </summary>
        public UnityEvent<BaseWindow> OnWindowAdded = new();

        /// <summary>
        /// Whether to allow the user to close the tabs containing the windows.
        /// Changing this value will only have an effect when doing so before <see cref="Start"/> has been called.
        /// </summary>
        public bool CanClose = true;

        /// <summary>
        /// A list of all nominal active windows. May be empty.
        /// </summary>
        [ManagedUI(toggleEnabled: true, destroy: false)]
        private readonly List<BaseWindow> windows = new();

        /// <summary>
        /// A list of all actual active windows. May be empty.
        /// </summary>
        private readonly List<BaseWindow> currentWindows = new();

        /// <summary>
        /// The game object on the UI canvas. This object will contain all UI windows.
        /// </summary>
        [ManagedUI(toggleEnabled: true, destroy: false)]
        private GameObject space;

        /// <summary>
        /// Adds a new window to the list of active windows.
        /// </summary>
        /// <param name="window">The active window which should be added to the list.</param>
        /// <exception cref="ArgumentException">If the given <paramref name="window"/> is already open.</exception>
        /// <exception cref="ArgumentNullException">If the given <paramref name="window"/> is null.</exception>
        public void AddWindow(BaseWindow window)
        {
            if (window == null)
            {
                throw new ArgumentNullException(nameof(window));
            }
            else if (windows.Contains(window))
            {
                throw new ArgumentException("Given window is already open.");
            }
            else if (windows.Find(x => x.Title == window.Title))
            {
                Debug.LogError("Warning: Multiple windows with the same title are in the same space. "
                               + "This will lead to issues when syncing across the network.\n");
            }

            windows.Add(window);
            OnWindowAdded.Invoke(window);
            // Actual UI generation happens in Update()
        }

        /// <summary>
        /// Closes a previously opened window.
        /// </summary>
        /// <param name="window">The window which should be closed.</param>
        /// <exception cref="ArgumentNullException">If the given <paramref name="window"/> is null.</exception>
        /// <returns>True if the window was closed, false otherwise.</returns>
        public bool CloseWindow(BaseWindow window)
        {
            if (ReferenceEquals(window, null))
            {
                throw new ArgumentNullException(nameof(window));
            }
            return windows.Remove(window);
        }

        /// <summary>
        /// The actual active window.
        /// </summary>
        private BaseWindow currentActiveWindow;

        /// <summary>
        /// Gets or sets the nominally active window.
        /// Changes to this property are synchronized with the corresponding
        /// visual tab during a subsequent update.
        /// </summary>
        public BaseWindow ActiveWindow { get; set; }

        /// <summary>
        /// This event will be invoked whenever the active window is changed.
        /// This includes changing the active window to nothing (i.e. closing all of them.)
        /// </summary>
        [FormerlySerializedAs("OnActiveCodeWindowChanged")]
        public UnityEvent OnActiveWindowChanged = new();

        #region Value Object
        /// <summary>
        /// Re-creates a <see cref="WindowSpace"/> from the given
        /// <paramref name="valueObject"/> and attaches it to
        /// <paramref name="attachTo"/>.
        /// </summary>
        /// <param name="valueObject">
        /// The serialized window-space values to restore.
        /// </param>
        /// <param name="attachTo">
        /// The GameObject to which the new window space is attached. The restored
        /// windows whose individually specified GameObjects do not exist are
        /// attached to it, too.
        /// </param>
        /// <returns>The restored window space.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown if <paramref name="attachTo"/> is null.
        /// </exception>
        /// <remarks>
        /// Windows of an unknown kind are skipped. If the active window is
        /// one of these, the restored window space has no active window.
        /// </remarks>
        public static WindowSpace FromValueObject(WindowSpaceValues valueObject, GameObject attachTo)
        {
            if (attachTo == null)
            {
                throw new ArgumentNullException(nameof(attachTo));
            }

            WindowSpace space = attachTo.AddComponent<WindowSpace>();

            space.windows.AddRange(valueObject.Windows.Select(x => BaseWindow.FromValueObject(x, attachTo)));
            space.ActiveWindow = space.FindActiveWindow(valueObject);

            return space;
        }

        /// <summary>
        /// Returns the window of this space that is the active one according to
        /// the given <paramref name="valueObject"/>.
        /// </summary>
        /// <param name="valueObject">The serialized window-space values.</param>
        /// <returns>The active window or null if there is none or if this space does not contain it.</returns>
        internal BaseWindow FindActiveWindow(WindowSpaceValues valueObject)
        {
            return valueObject.HasActiveWindow
                ? windows.FirstOrDefault(window => window.Title == valueObject.ActiveWindowTitle)
                : null;
        }

        /// <summary>
        /// Creates a serializable representation of this window space,
        /// including its registered windows and optional active window.
        /// </summary>
        /// <returns>
        /// The serialized values representing the current window space.
        /// An empty window space is represented without an active window.
        /// </returns>
        public WindowSpaceValues ToValueObject()
        {
            return new WindowSpaceValues(Windows, ActiveWindow);
        }

        /// <summary>
        /// Represents the values of a window space necessary to re-create its content.
        /// Used for serialization when sending a <see cref="WindowSpace"/> over the network.
        /// Windows that cannot be shared are not contained.
        /// </summary>
        [Serializable]
        public struct WindowSpaceValues
        {
            /// <summary>
            /// Whether this window space contains an active window.
            /// An empty window space has no active window. The same is true
            /// if the active window cannot be shared.
            /// </summary>
            [field: SerializeField]
            public bool HasActiveWindow { get; private set; }

            /// <summary>
            /// Title of the active window in this space.
            /// Only valid if <see cref="HasActiveWindow"/> is true.
            /// </summary>
            [field: SerializeField]
            public string ActiveWindowTitle { get; private set; }

            /// <summary>
            /// The windows in this space in the form in which they are sent over the network.
            /// </summary>
            [SerializeField]
            private List<SharedWindow> sharedWindows;

            /// <summary>
            /// A list of value objects for each window in this space.
            /// Received windows of an unknown kind are left out.
            /// </summary>
            /// <remarks>The value objects are deserialized anew each time this property is read.</remarks>
            public List<WindowValues> Windows
                => sharedWindows.Select(window => window.ToWindowValues()).Where(values => values != null).ToList();

            /// <summary>
            /// Creates a new <see cref="WindowSpaceValues"/> object from the
            /// given parameters.
            /// Creates a value object for every window in the space that can be shared.
            /// </summary>
            /// <param name="windows">
            /// The windows belonging to this space.
            /// </param>
            /// <param name="activeWindow">
            /// The currently active window, or null if no window is active.
            /// </param>
            internal WindowSpaceValues(IEnumerable<BaseWindow> windows, BaseWindow activeWindow)
            {
                HasActiveWindow = false;
                ActiveWindowTitle = null;
                sharedWindows = new List<SharedWindow>();
                foreach (BaseWindow window in windows)
                {
                    if (SharedWindow.From(window) is { } sharedWindow)
                    {
                        sharedWindows.Add(sharedWindow);
                        if (window == activeWindow)
                        {
                            HasActiveWindow = true;
                            ActiveWindowTitle = window.Title;
                        }
                    }
                }
            }
        }

        #endregion
    }
}
