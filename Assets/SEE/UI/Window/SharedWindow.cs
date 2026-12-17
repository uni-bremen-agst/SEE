using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SEE.UI.Window
{
    /// <summary>
    /// The value object of a window in the form in which it is sent over the network.
    ///
    /// <see cref="JsonUtility"/> serializes only the fields of the declared type, that is, the fields
    /// of subclasses of <see cref="WindowValues"/> would be lost. For this reason, the values are serialized
    /// separately here, along with the kind of window they belong to.
    /// </summary>
    /// <remarks>To make a new type of window shareable, let it override the value-object methods
    /// of <see cref="BaseWindow"/> and add it to <see cref="windowTypes"/>.</remarks>
    [Serializable]
    internal class SharedWindow
    {
        /// <summary>
        /// Maps the type of value object onto the type of window it describes, for all windows that can be shared.
        /// </summary>
        /// <remarks>The content of a <see cref="SharedWindow"/> comes from the network. Only the types listed
        /// here are ever instantiated, no matter what the sender claims.</remarks>
        private static readonly IReadOnlyDictionary<Type, Type> windowTypes = new Dictionary<Type, Type>
        {
            { typeof(CodeWindow.CodeWindow.CodeWindowValues), typeof(CodeWindow.CodeWindow) },
        };

        /// <summary>
        /// The kind of window, that is, the simple name of one of the window types in <see cref="windowTypes"/>.
        /// </summary>
        [SerializeField]
        private string kind;

        /// <summary>
        /// The value object of the window, serialized as JSON.
        /// </summary>
        [SerializeField]
        private string values;

        /// <summary>
        /// Creates the form of the given <paramref name="window"/> that can be sent over the network.
        /// </summary>
        /// <param name="window">The window to be shared. Must not be null.</param>
        /// <returns>The shared window or null if <paramref name="window"/> cannot be shared.</returns>
        internal static SharedWindow From(BaseWindow window)
        {
            WindowValues windowValues = window.ToValueObject();
            if (windowValues == null)
            {
                return null;
            }
            if (!windowTypes.TryGetValue(windowValues.GetType(), out Type windowType))
            {
                Debug.LogError($"Window '{window.Title}' cannot be shared because {windowValues.GetType()} is "
                               + $"not registered in {nameof(SharedWindow)}.\n");
                return null;
            }
            return new SharedWindow
            {
                kind = windowType.Name,
                values = JsonUtility.ToJson(windowValues)
            };
        }

        /// <summary>
        /// Returns the value object of this shared window.
        /// </summary>
        /// <returns>The value object or null if the kind of window is unknown.</returns>
        internal WindowValues ToWindowValues()
        {
            Type valuesType = windowTypes.FirstOrDefault(entry => entry.Value.Name == kind).Key;
            if (valuesType == null)
            {
                Debug.LogWarning($"Ignoring a received window of unknown kind '{kind}'.\n");
                return null;
            }
            return (WindowValues)JsonUtility.FromJson(values, valuesType);
        }

        /// <summary>
        /// Adds a window of the type described by <paramref name="windowValues"/> to <paramref name="attachTo"/>.
        /// The window is not yet initialized.
        /// </summary>
        /// <param name="windowValues">The value object describing the window.</param>
        /// <param name="attachTo">The game object the window is added to.</param>
        /// <returns>The new window.</returns>
        /// <exception cref="UnsupportedTypeException">If <paramref name="windowValues"/> does not
        /// describe a window that can be shared.</exception>
        internal static BaseWindow AddWindow(WindowValues windowValues, GameObject attachTo)
        {
            if (!windowTypes.TryGetValue(windowValues.GetType(), out Type windowType))
            {
                throw new UnsupportedTypeException(typeof(WindowValues), windowValues.GetType());
            }
            return (BaseWindow)attachTo.AddComponent(windowType);
        }
    }
}
