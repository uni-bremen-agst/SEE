using HighlightPlus;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using InputKey = UnityEngine.InputSystem.Key;

using SEE.Controls.KeyActions;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.Drawable;
using SEE.Game.Drawable.ActionHelpers;
using SEE.Game.Drawable.Configurations;
using SEE.Game.Drawable.ValueHolders;
using SEE.UI;
using SEE.UI.Drawable;
using SEE.UI.Menu.Drawable;
using SEE.UI.Notification;
using SEE.Utils;
using SEE.Utils.Paths;

namespace SEE.Controls.ReversibleActions.Drawable
{
    /// <summary>
    /// Saves one or more drawable configurations to a file.
    /// </summary>
    public class SaveAction : DrawableAction
    {
        /// <summary>
        /// Represents if one, multiple, or all drawables have been saved in the file.
        /// </summary>
        public enum SaveState
        {
            One,
            Multiple,
            All
        }

        /// <summary>
        /// Represents which part of a selected drawable surface should be saved.
        /// </summary>
        public enum SaveContentMode
        {
            /// <summary>
            /// Saves the complete drawable surface.
            /// </summary>
            WholeDrawable,

            /// <summary>
            /// Saves only the currently selected page of one drawable surface.
            /// </summary>
            CurrentPage
        }

        /// <summary>
        /// Saves all the information needed to revert or repeat this action.
        /// </summary>
        private Memento memento;

        /// <summary>
        /// This class can store all the information needed to revert or repeat a <see cref="SaveAction"/>.
        /// </summary>
        private class Memento
        {
            /// <summary>
            /// The path of the file in which the drawable's config has been written.
            /// </summary>
            internal DataPath FilePath;

            /// <summary>
            /// The drawable surfaces that should be saved.
            /// </summary>
            internal readonly DrawableConfig[] Surfaces;

            /// <summary>
            /// The state if one or more drawables has been saved in this file.
            /// </summary>
            internal readonly SaveState SavedState;

            /// <summary>
            /// Represents which part of the drawable surface was saved.
            /// </summary>
            internal readonly SaveContentMode ContentMode;

            /// <summary>
            /// The constructor.
            /// </summary>
            /// <param name="surfaces">The drawable surface configurations to save into this file.</param>
            /// <param name="savedState">Represents whether one or more drawables are saved in this file.</param>
            /// <param name="contentMode">Represents whether complete drawables or only the current page should be saved.</param>
            internal Memento(
                DrawableConfig[] surfaces,
                SaveState savedState,
                SaveContentMode contentMode = SaveContentMode.WholeDrawable)
            {
                Surfaces = surfaces;
                SavedState = savedState;
                ContentMode = contentMode;
            }
        }

        /// <summary>
        /// Ensures that per click is only saved once.
        /// </summary>
        private bool clicked = false;

        /// <summary>
        /// List of all selected drawable for saving.
        /// </summary>
        private readonly List<GameObject> selectedSurfaces = new();

        /// <summary>
        /// The instance for the drawable file browser.
        /// </summary>
        private DrawableFileBrowser browser;

        /// <summary>
        /// Stops the <see cref="SaveAction"/>, closes an open file browser,
        /// removes all selection highlights, and destroys the save menu.
        /// </summary>
        public override void Stop()
        {
            base.Stop();

            browser?.Close();
            browser = null;

            foreach (GameObject surface in selectedSurfaces)
            {
                surface.Destroy<HighlightEffect>();
            }

            SaveMenu.Instance.Destroy();
        }

        /// <summary>
        /// Enables the save menu and adds the required actions.
        /// </summary>
        public override void Awake()
        {
            base.Awake();
            /// The button for saving the selected drawables.
            UnityAction saveButtonCall = () =>
            {
                if (browser == null || (browser != null && !browser.IsOpen()))
                {
                    if (selectedSurfaces.Count > 0)
                    {
                        browser = UICanvas.Canvas.AddOrGetComponent<DrawableFileBrowser>();
                        if (selectedSurfaces.Count == 1)
                        {
                            browser.SaveDrawableConfiguration(SaveState.One);
                            memento = new Memento(new DrawableConfig[]
                            {
                                DrawableConfigManager.GetDrawableConfig(selectedSurfaces[0])
                            }, SaveState.One);
                        }
                        else
                        {
                            browser.SaveDrawableConfiguration(SaveState.Multiple);
                            DrawableConfig[] configs = new DrawableConfig[selectedSurfaces.Count];
                            for (int i = 0; i < configs.Length; i++)
                            {
                                configs[i] = DrawableConfigManager.GetDrawableConfig(selectedSurfaces[i]);
                            }
                            memento = new Memento(configs, SaveState.Multiple);
                        }
                    }
                    else
                    {
                        ShowNotification.Warn("No drawable selected.", "Select one or more drawables to save.");
                    }
                }
            };

            /// The button for saving all drawables in the world.
            UnityAction saveAllButtonCall = () =>
            {
                if (browser == null || !browser.IsOpen())
                {
                    browser = UICanvas.Canvas.AddOrGetComponent<DrawableFileBrowser>();
                    browser.SaveDrawableConfiguration(SaveState.All);
                    List<GameObject> drawables = ValueHolder.DrawableSurfaces;
                    DrawableConfig[] configs = new DrawableConfig[drawables.Count];
                    for (int i = 0; i < configs.Length; i++)
                    {
                        configs[i] = DrawableConfigManager.GetDrawableConfig(drawables[i]);
                    }
                    memento = new Memento(configs, SaveState.All);
                }
            };

            /// The button for saving only the current page of one selected drawable.
            UnityAction saveCurrentPageButtonCall = () =>
            {
                if (browser == null || !browser.IsOpen())
                {
                    if (selectedSurfaces.Count == 1)
                    {
                        browser = UICanvas.Canvas.AddOrGetComponent<DrawableFileBrowser>();
                        browser.SaveDrawableConfiguration(SaveState.One, SaveContentMode.CurrentPage);

                        int currentPage = selectedSurfaces[0].GetComponent<DrawableHolder>().CurrentPage;
                        memento = new Memento(new DrawableConfig[]
                        {
                            DrawableConfigManager.GetSinglePageConfig(selectedSurfaces[0], currentPage)
                        }, SaveState.One, SaveContentMode.CurrentPage);
                    }
                    else
                    {
                        ShowNotification.Warn(
                            "Wrong selection.",
                            "Select exactly one drawable surface to save its current page.");
                    }
                }
            };

            SaveMenu.Instance.Enable(saveButtonCall, saveCurrentPageButtonCall, saveAllButtonCall);
        }

        /// <summary>
        /// This method manages the player's interaction with the mode <see cref="ActionStateType.Save"/>.
        /// It saves one, more or all drawables of the scene.
        /// </summary>
        /// <returns>Whether this action is finished.</returns>
        public override bool Update()
        {
            Cancel();
            bool result = false;

            if (!Raycasting.IsMouseOverGUI())
            {
                /// Provides the selecting and deselecting of drawables for saving.
                DrawableSelection();

                /// Needed for selecting multiple drawables to save.
                if (SEEInput.MouseUp(MouseButton.Left))
                {
                    clicked = false;
                }

                /// If a file to save was successfully chosen, this block will be executed.
                /// It saves the selected drawable/drawables in the chosen file.
                if (browser != null && browser.TryGetFilePath(out string filePath) && memento != null)
                {
                    Save(filePath, ref result);
                    browser = null;
                }
            }
            return result;
        }

        /// <summary>
        /// Deactivates the highlighting of the selected drawables and clears the selected
        /// drawable list.
        /// </summary>
        private void Cancel()
        {
            if (selectedSurfaces.Count > 0 && KeyBindings.IsKeyDown(InputKey.Escape)
                && (browser == null || (browser != null && !browser.IsOpen())))
            {
                ShowNotification.Info("Unselect drawables", "The marked drawables was unselected.");
                foreach (GameObject surface in selectedSurfaces)
                {
                    surface.Destroy<HighlightEffect>();
                }
                selectedSurfaces.Clear();
            }
        }

        /// <summary>
        /// This block marks the selected drawable and adds it to a list.
        /// If it has already been selected, it is removed from the list, and the marking is cleared.
        /// For execution, no open file browser should exist.
        /// </summary>
        private void DrawableSelection()
        {
            if (Selector.SelectQueryHasOrIsDrawableSurface(out RaycastHit raycastHit)
                && !clicked
                && (browser == null || (browser != null && !browser.IsOpen())))
            {
                clicked = true;
                GameObject surface = GameFinder.GetDrawableSurface(raycastHit.collider.gameObject);

                if (surface.GetComponent<HighlightEffect>() == null)
                {
                    selectedSurfaces.Add(surface);
                    Highlighter.EnableGlowOverlay(surface);
                }
                else
                {
                    Destroyer.Destroy(surface.GetComponent<HighlightEffect>());
                    selectedSurfaces.Remove(surface);
                }
            }
        }

        /// <summary>
        /// Saves the drawable configurations to a file.
        /// </summary>
        /// <param name="filePath">The chosen file path, where the saved file should be placed.</param>
        /// <param name="result">The action state result.</param>
        private void Save(string filePath, ref bool result)
        {
            memento.FilePath = new DataPath(filePath);
            GameObject[] surfaces = new GameObject[memento.Surfaces.Length];
            for (int i = 0; i < surfaces.Length; i++)
            {
                surfaces[i] = memento.Surfaces[i].GetDrawableSurface();
            }
            if (memento.ContentMode == SaveContentMode.CurrentPage)
            {
                DrawableConfigManager.SaveDrawables(memento.Surfaces, memento.FilePath);
            }
            else
            {
                DrawableConfigManager.SaveDrawables(surfaces, memento.FilePath);
            }
            result = true;
            CurrentState = IReversibleAction.Progress.Completed;

            if (memento.ContentMode == SaveContentMode.CurrentPage)
            {
                ShowNotification.Info("Saved!",
                    $"The current page has been successfully saved to the file {filePath}.");
            }
            else if (memento.SavedState == SaveState.One)
            {
                ShowNotification.Info("Saved!",
                    $"The selected drawable has been successfully saved to the file {filePath}.");
            }
            else if (memento.SavedState == SaveState.Multiple)
            {
                ShowNotification.Info("Saved!",
                    "The chosen " + surfaces.Length + $" drawables have been successfully saved to the file {filePath}.");
            } else
            {
                ShowNotification.Info("Saved!",
                    $"All drawables have been successfully saved to the file {filePath}.");
            }
        }

        /// <summary>
        /// Reverts this action, i.e., deletes the file in which the drawables configuration
        /// was saved.
        /// </summary>
        public override void Undo()
        {
            base.Undo();
            DrawableConfigManager.DeleteDrawables(memento.FilePath);
        }

        /// <summary>
        /// Repeats this action, i.e., saves this drawables again with the same filename that
        /// was given by the player
        /// initially.
        /// </summary>
        public override void Redo()
        {
            base.Redo();
            GameObject[] surfaces = new GameObject[memento.Surfaces.Length];
            for (int i = 0; i < surfaces.Length; i++)
            {
                surfaces[i] = memento.Surfaces[i].GetDrawableSurface();
            }
            if (memento.ContentMode == SaveContentMode.CurrentPage)
            {
                DrawableConfigManager.SaveDrawables(memento.Surfaces, memento.FilePath);
            }
            else
            {
                DrawableConfigManager.SaveDrawables(surfaces, memento.FilePath);
            }
        }

        /// <summary>
        /// A new instance of <see cref="SaveAction"/>.
        /// See <see cref="ReversibleAction.CreateReversibleAction"/>.
        /// </summary>
        /// <returns>New instance of <see cref="SaveAction"/>.</returns>
        public static IReversibleAction CreateReversibleAction()
        {
            return new SaveAction();
        }

        /// <summary>
        /// A new instance of <see cref="SaveAction"/>.
        /// See <see cref="ReversibleAction.NewInstance"/>.
        /// </summary>
        /// <returns>New instance of <see cref="SaveAction"/>.</returns>
        public override IReversibleAction NewInstance()
        {
            return CreateReversibleAction();
        }

        /// <summary>
        /// Returns the <see cref="ActionStateType"/> of this action.
        /// </summary>
        /// <returns><see cref="ActionStateType.Save"/>.</returns>
        public override ActionStateType GetActionStateType()
        {
            return ActionStateTypes.Save;
        }

        /// <summary>
        /// The set of IDs of all gameObjects changed by this action.
        /// <see cref="ReversibleAction.GetActionStateType"/>
        /// </summary>
        /// <returns>The filepath of the save file.</returns>
        public override HashSet<string> GetChangedObjects()
        {
            return new();
        }
    }
}
