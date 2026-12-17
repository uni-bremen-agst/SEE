using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>A menu whose visibility takes priority over opening the pause menu.</summary>
    internal interface IMenuVisibility
    {
        /// <summary>Whether the menu currently takes priority over opening the pause menu.</summary>
        bool IsVisible { get; }
    }

    /// <summary>Tracks prefab menus which do not have a MonoBehaviour menu controller.</summary>
    internal static class PauseMenuGuard
    {
        /// <summary>Prefab-menu roots whose active state determines their priority over the pause menu.</summary>
        private static readonly HashSet<GameObject> registeredMenus = new();

        /// <summary>Registers a prefab-menu root for visibility checks when the pause menu is requested.</summary>
        /// <param name="menu">The menu root to track; null and destroyed entries are discarded during the next check.</param>
        internal static void Register(GameObject menu) => registeredMenus.Add(menu);

        /// <summary>Checks only on a pause request, rather than searching the scene every frame.</summary>
        /// <returns>True if a registered prefab or active menu controller reports a visible menu.</returns>
        internal static bool IsAnotherMenuOpen()
        {
            registeredMenus.RemoveWhere(menu => menu == null);
            return registeredMenus.Any(menu => menu.activeInHierarchy)
                || Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)
                    .OfType<IMenuVisibility>().Any(menu => menu.IsVisible);
        }
    }
}
