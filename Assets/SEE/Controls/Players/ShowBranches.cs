using SEE.Controls.KeyActions;
using SEE.Game;
using SEE.Game.City;
using SEE.UI.Notification;
using SEE.UI.Window;
using SEE.UI.Window.BranchWindow;
using SEE.VCS;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SEE.Controls.Players
{
    /// <summary>
    /// Opens and closes the windows in which the local player chooses the branches of
    /// the <see cref="BranchCity"/>s, one window for each.
    /// </summary>
    /// <remarks>
    /// Created automatically when SEE starts, as the Ask SEE box is, so that neither a
    /// scene nor the prefab of the player has to be edited.
    /// </remarks>
    public class ShowBranches : MonoBehaviour
    {
        /// <summary>
        /// The only instance; null before SEE has started.
        /// </summary>
        private static ShowBranches instance;

        /// <summary>
        /// Creates the only instance.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void CreateInstance()
        {
            if (instance == null)
            {
                GameObject holder = new(nameof(ShowBranches));
                DontDestroyOnLoad(holder);
                instance = holder.AddComponent<ShowBranches>();
            }
        }

        /// <summary>
        /// Opens or closes the windows on the key of <see cref="KeyAction.ToggleBranchWindow"/>:
        /// the one bearing # on a German keyboard and \ on an American one.
        /// </summary>
        private void Update()
        {
            // There is no window manager until the player has entered the world.
            if (SEEInput.ToggleBranchWindow() && WindowSpaceManager.Instance != null
                && WindowSpaceManager.WindowSpaceOfLocalPlayer != null)
            {
                Toggle();
            }
        }

        /// <summary>
        /// Closes all branch windows if there are any; opens one for each city otherwise.
        /// </summary>
        private static void Toggle()
        {
            WindowSpace space = WindowSpaceManager.WindowSpaceOfLocalPlayer;
            List<BranchWindow> open = space.Windows.OfType<BranchWindow>().ToList();
            if (open.Count > 0)
            {
                foreach (BranchWindow window in open)
                {
                    space.CloseWindow(window);
                }
                return;
            }

            List<BranchCity> cities = FindObjectsByType<BranchCity>(FindObjectsSortMode.None)
                                          .OrderBy(city => city.name).ToList();
            if (cities.Count == 0)
            {
                ShowNotification.Info("Branches", BranchPanelTexts.NoCity, log: false);
                return;
            }
            // From the last to the first, so that the first is the one in front.
            cities.Reverse();
            foreach (BranchCity city in cities)
            {
                Open(city);
            }
        }

        /// <summary>
        /// Opens the branch window of <paramref name="city"/>, or brings it to the front if
        /// it is open already.
        /// </summary>
        /// <param name="city">The city.</param>
        internal static void Open(BranchCity city)
        {
            BranchWindow window = WindowSpaceManager.WindowSpaceOfLocalPlayer.Windows.OfType<BranchWindow>()
                                                    .FirstOrDefault(candidate => candidate.City == city);
            if (window == null)
            {
                window = city.gameObject.AddComponent<BranchWindow>();
                window.City = city;
                window.Title = BranchWindow.TitleFor(city);
            }
            GameWindowManager.ActivateWindow(window);
        }
    }
}
