using Cysharp.Threading.Tasks;
using SEE.Game;
using SEE.Game.City;
using SEE.Gizmos;
using SEE.Extensions;
using SEE.Net.Actions.City;
using SEE.UI.Notification;
using SEE.UI.PropertyDialog.CitySelection;
using SEE.Utils;
using UnityEngine;
using Unity.Netcode;
using SEE.Controls.KeyActions;

namespace SEE.Cities
{
    /// <summary>
    /// Component for selecting a city to be added to the table.
    /// </summary>
    /// <remarks>This component will be attached to a code-city game object.
    /// A code-city game object is a <see cref="GameObject"/> an instance
    /// of a concrete subclass of <see cref="AbstractSEECity"/> is
    /// attached to. It is part of the UniversalTable.prefab.</remarks>
    public class CitySelectionManager : MonoBehaviour
    {
        /// <summary>
        /// The progress states for selecting and adding a city to a table.
        /// </summary>
        private enum ProgressState
        {
            Start,
            ChooseCity,
        }

        /// <summary>
        /// The current progress state.
        /// </summary>
        private ProgressState progressState = ProgressState.Start;

        /// <summary>
        /// The dialog for selecting a city type.
        /// </summary>
        private readonly CitySelectionProperty citySelectionProperty = new();

        /// <summary>
        /// Adds the game object to which the <see cref="AbstractSEECity"/> component
        /// will be attached and this table to the tuple list <see cref="CitiesHolder.Cities"/>.
        /// Is required to create the component across the network.
        /// Skips registration on a dedicated server and cancels the wait when this component is destroyed.
        /// </summary>
        private void Awake()
        {
            WaitForLocalPlayerInstantiation().Forget();
            return;

            /// <summary>
            /// Waits for the local player or a dedicated server session and registers the city only on a client.
            /// </summary>
            /// <returns>A task that completes after registration or detection of a dedicated server.</returns>
            /// <exception cref="System.OperationCanceledException">Thrown when this component is destroyed.</exception>
            async UniTask WaitForLocalPlayerInstantiation()
            {
                await UniTask.WaitUntil(() =>
                {
                    NetworkManager manager = NetworkManager.Singleton;
                    return LocalPlayer.Instance != null || (manager != null && manager.IsServer && !manager.IsClient);
                }, cancellationToken: destroyCancellationToken);
                if (LocalPlayer.Instance != null && LocalPlayer.TryGetCitiesHolder(out CitiesHolder citiesHolder)
                    && !citiesHolder.Cities.ContainsKey(transform.parent.name))
                {
                    citiesHolder.Cities.Add(transform.parent.name, gameObject);
                }
            }
        }

        /// <summary>
        /// Provides the selection and addition of a city when a local player is available.
        /// Updates the city components independently of local player input.
        /// </summary>
        private void Update()
        {
            if (gameObject.IsCodeCityDrawn())
            {
                CityComponentsSettings();
            }
            if (LocalPlayer.Instance == null)
            {
                return;
            }
            switch (progressState)
            {
                case ProgressState.Start:
                    if (SEEInput.Select()
                        && Raycasting.RaycastAnything(out RaycastHit raycastHit)
                        && raycastHit.collider.gameObject == gameObject)
                    {
                        citySelectionProperty.Open();
                        progressState = ProgressState.ChooseCity;
                    }
                    break;

                case ProgressState.ChooseCity:
                    if (citySelectionProperty.TryGetCity(out CityTypes? cityType, out string cityName))
                    {
                        switch (cityType)
                        {
                            case CityTypes.ReflexionCity:
                                CityAdder.CreateReflexionCityAsync(gameObject, cityName).Forget();
                                new AddReflexionCityNetAction(transform.parent.name, cityName).Execute();
                                break;
                            case CityTypes.CodeCity:
                            case CityTypes.DiffCity:
                            case CityTypes.EvolutionCity:
                            case CityTypes.BranchCity:
                            case CityTypes.DynamicCity:
                                ShowNotification.Warn("Not available", "This type of city cannot be added yet.");
                                break;
                            default:
                                ShowNotification.Warn("City type is not supported",
                                    "The selected city type is not supported and cannot be added yet.");
                                break;
                        }
                        progressState = ProgressState.Start;
                    }
                    if (citySelectionProperty.WasCanceled())
                    {
                        progressState = ProgressState.Start;
                    }
                    break;

                default:
                    ShowNotification.Warn("Unexpected progress state",
                        "An unexpected progress state occurred during execution.");
                    progressState = ProgressState.Start;
                    break;
            }
        }

        /// <summary>
        /// Activation and deactivation of the additionally required components of the
        /// city game object.
        /// </summary>
        private void CityComponentsSettings()
        {
            gameObject.GetComponent<CityCursor>().enabled = true;
            enabled = false;
        }
    }
}
