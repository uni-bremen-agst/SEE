using System;
using SEE.Extensions;
using SEE.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using SEE.GraphElementRefs;

namespace SEE.UI.Window
{
    /// <summary>
    /// Represents a movable window.
    /// </summary>
    public abstract class BaseWindow : PlatformDependentComponent
    {
        /// <summary>
        /// The title (e.g. filename) for the window.
        /// </summary>
        private string title;

        /// <summary>
        /// The title (e.g. filename) for the window.
        /// </summary>
        public string Title
        {
            get => title;
            set
            {
                title = value;
                if (HasStarted)
                {
                    Window.name = Title;
                    Window.transform.Find("Dragger/Title").gameObject.MustGetComponent<TextMeshProUGUI>().text = Title;
                }
            }
        }

        /// <summary>
        /// Whether this window was re-created from the window of another player. Such a window
        /// is controlled by that player and must not be used as a window of the local player.
        /// </summary>
        public bool IsRemote { get; private set; }

        /// <summary>
        /// Resolution of the window.
        /// </summary>
        protected Vector2 Resolution = new(900, 500);

        /// <summary>
        /// GameObject containing the actual UI for the window.
        /// </summary>
        [ManagedUI(toggleEnabled: true, destroy: false)]
        public GameObject Window { get; protected set; }

        /// <summary>
        /// Path to the window canvas prefab.
        /// </summary>
        private const string windowPrefab = "Prefabs/UI/BaseWindow";

        protected override void StartDesktop()
        {
            if (Title == null)
            {
                Debug.LogError("Title must be defined when setting up Window!\n");
                return;
            }

            Window = PrefabInstantiator.InstantiatePrefab(windowPrefab, Canvas.transform, false);
            Window.name = Title;

            // Position code window in center of screen
            Window.transform.localPosition = Vector3.zero;

            // Set resolution to preferred values
            if (Window.TryGetComponentOrLog(out RectTransform rect))
            {
                rect.sizeDelta = Resolution;
            }

            // Set title
            Window.transform.Find("Dragger/Title").gameObject.GetComponent<TextMeshProUGUI>().text = Title;

            /// Disables the window dragger IDE buttons.
            /// Note: If a sub class needs the IDE buttons, call <see cref="ActivateWindowDraggerButtons">
            DisableWindowDraggerButtons();
        }

        /// <summary>
        /// Disables the window dragger buttons.
        /// </summary>
        private void DisableWindowDraggerButtons()
        {
            Button[] buttons = Window.transform.Find("Dragger").GetComponentsInChildren<Button>();
            foreach (Button button in buttons)
            {
                button.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Activates the window dragger buttons.
        /// </summary>
        protected void ActivateWindowDraggerButtons()
        {
            Button[] buttons = Window.transform.Find("Dragger").GetComponentsInChildren<Button>(true);
            foreach (Button button in buttons)
            {
                button.gameObject.SetActive(true);
            }
        }

        protected override void StartVR()
        {
            StartDesktop();
        }

        /// <summary>
        /// Rebuilds any parts of the window which are dependent on its size.
        /// This method will be called whenever the layout of the window changes in any way, for example, if its
        /// size is changed.
        /// </summary>
        public abstract void RebuildLayout();

        /// <summary>
        /// Sets up this newly created window from the values given in the <paramref name="valueObject"/>.
        ///
        /// Note that the <see cref="Title"/> and AttachedTo attributes needn't be handled, only newly added
        /// fields compared to <see cref="WindowValues"/> are relevant here.
        ///
        /// </summary>
        /// <param name="valueObject">The window value object whose values shall be used.</param>
        /// <exception cref="NotSupportedException">If this type of window cannot be shared.</exception>
        /// <remarks>
        /// <see cref="Start"/> has not been called at this point.
        /// Must be overridden by windows that can be shared (see <see cref="ToValueObject"/>).
        /// </remarks>
        protected virtual void InitializeFromValueObject(WindowValues valueObject)
        {
            throw new NotSupportedException($"{GetType()} cannot be shared.");
        }

        /// <summary>
        /// Updates this window from the values given in the <paramref name="valueObject"/>, which is a value object
        /// received over the network from another player.
        ///
        /// Note that this method will be called often, hence, do not simply use every new value if that negatively
        /// impedes performance! See below for an example.
        ///
        /// </summary>
        /// <param name="valueObject">The window value object whose updated values shall be used.</param>
        /// <exception cref="NotSupportedException">If this type of window cannot be shared.</exception>
        /// <remarks>Must be overridden by windows that can be shared (see <see cref="ToValueObject"/>).</remarks>
        /// <example>
        /// For example, the code windows only take into account the visible line here, which changes when another
        /// player scrolls through the code window and which must always be updated.
        /// It does not take into account things like the title or the path to the source code file, as these cannot
        /// change and would use unnecessary resource to update to (e.g., having to re-read the file).
        /// </example>
        public virtual void UpdateFromNetworkValueObject(WindowValues valueObject)
        {
            throw new NotSupportedException($"{GetType()} cannot be shared.");
        }

        /// <summary>
        /// Recreates the window of another player from the given <paramref name="valueObject"/>,
        /// which determines the type of the window. The window is attached to the graph element
        /// specified in <paramref name="valueObject"/>.
        /// </summary>
        /// <param name="valueObject">The value object from which the window should be constructed.</param>
        /// <param name="fallback">The game object the window is attached to if the graph element
        /// specified in <paramref name="valueObject"/> does not exist for the local player.</param>
        /// <returns>The newly re-constructed window.</returns>
        /// <exception cref="UnsupportedTypeException">If <paramref name="valueObject"/> does not
        /// describe a window that can be shared.</exception>
        public static BaseWindow FromValueObject(WindowValues valueObject, GameObject fallback)
        {
            GameObject attachTo = string.IsNullOrEmpty(valueObject.AttachedTo)
                ? null : GraphElementIDMap.Find(valueObject.AttachedTo);
            if (attachTo == null)
            {
                attachTo = fallback;
            }

            BaseWindow window = SharedWindow.AddWindow(valueObject, attachTo);
            window.IsRemote = true;
            window.Title = valueObject.Title;
            window.InitializeFromValueObject(valueObject);
            return window;
        }

        /// <summary>
        /// Generates and returns a value object for this window, or null if this window
        /// cannot be shared with other players, which is the default.
        /// </summary>
        /// <returns>The newly created window value object, matching this class, or null.</returns>
        /// <remarks>The type of the value object must be registered in <see cref="SharedWindow"/>.</remarks>
        public virtual WindowValues ToValueObject() => null;
    }

    /// <summary>
    /// Represents the values of a window needed to re-create its content.
    /// Used for serialization when sending a window over the network.
    /// There is one subclass for each type of window that can be shared (see <see cref="SharedWindow"/>).
    /// </summary>
    [Serializable]
    public abstract class WindowValues
    {
        /// <summary>
        /// Title of the window.
        /// </summary>
        [field: SerializeField]
        public string Title { get; private set; }

        [field: SerializeField]
        /// <summary>
        /// Name of the game object this window was attached to.
        /// </summary>
        public string AttachedTo { get; private set; }

        /// <summary>
        /// Creates a new WindowValues object from the given parameters.
        /// </summary>
        /// <param name="title">The title of the window.</param>
        /// <param name="attachedTo">Name of the game object the code window is attached to.</param>
        internal WindowValues(string title, string attachedTo = null)
        {
            AttachedTo = attachedTo;
            Title = title;
        }
    }
}
