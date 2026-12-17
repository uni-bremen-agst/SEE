using Michsky.MUIP;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using SEE.Game.Worlds;

/// <summary>
/// User interface components for SEE.
/// </summary>
namespace SEE.UI
{
    /// <summary>
    /// The character selection page of the opening menu.
    /// </summary>
    internal partial class OpeningMenuView
    {
        /// <summary>The opening menu background player.</summary>
        private OpeningMenuBackdrop backdrop;

        /// <summary>Allows a new selection to load while an obsolete request finishes.</summary>
        private const int maxAvatarRequests = 2;

        /// <summary>Original model requests awaiting completion or preparation.</summary>
        private readonly Dictionary<string, ResourceRequest> avatarRequests = new();

        /// <summary>The original shared idle clip used when preparing individual characters.</summary>
        private AnimationClip originalIdle;

        /// <summary>Whether the shared idle clip has been requested.</summary>
        private bool idleRequested;

        /// <summary>Whether the menu controls are ready to accept input.</summary>
        internal bool IsReady { get; private set; }

        /// <summary>
        /// The screen for selecting a player name and avatar.
        /// </summary>
        private RectTransform character;

        /// <summary>
        /// The editable player name, applied only after validation.
        /// </summary>
        private TMP_InputField playerName;

        /// <summary>
        /// The selected avatar's display name.
        /// </summary>
        private TextMeshProUGUI avatarName;

        /// <summary>
        /// The selected avatar's position in the available roster.
        /// </summary>
        private TextMeshProUGUI avatarNumber;

        /// <summary>
        /// Validation or missing-preview feedback on the character page.
        /// </summary>
        private TextMeshProUGUI characterError;

        /// <summary>
        /// The renderer and pointer controls for the selected character.
        /// </summary>
        private OpeningMenuCharacterPreview characterPreview;

        /// <summary>
        /// The draft index in PlayerSpawner's authoritative prefab order.
        /// </summary>
        private int selectedAvatar;

        /// <summary>
        /// The visual indicator shown while the current resource request is pending.
        /// </summary>
        private OpeningMenuLoadingIndicator characterLoading;

        /// <summary>
        /// Identifies the visible selection, invalidating callbacks when it changes.
        /// </summary>
        private int avatarSelectionVersion;

        /// <summary>Whether the current selection is waiting for its preview to be presented.</summary>
        internal bool HasPendingAvatarSelection { get; private set; }

        /// <summary>The next avatar the preparation worker should build, or null when idle.</summary>
        private string requestedAvatarPreparation;

        /// <summary>Invalidates obsolete preparation after the current work slice yields.</summary>
        private int avatarPreparationVersion;

        /// <summary>The single preparation worker, or null when there is no queued work.</summary>
        private Coroutine avatarPreparation;

        /// <summary>
        /// Registered player prefabs that could not be displayed, avoiding repeated failed requests.
        /// </summary>
        private readonly HashSet<string> unavailableAvatars = new();

        /// <summary>
        /// Builds the character form and interactive model viewer without loading an avatar yet.
        /// </summary>
        private void BuildCharacter()
        {
            RectTransform panel = Rect("Panel", character, 0, 0, 1600, 760);
            Image(panel, panelColor);
            Label(panel, "Character", 64, 30, 600, 80, 48, FontStyles.Bold);
            Label(panel, "Your name", 64, 210, 480, 52, 30);
            playerName = Input(panel, "PlayerName", 64, 278, 480, "Enter your name");
            avatarName = Label(panel, "", 64, 475, 500, 70, 50, FontStyles.Bold);
            avatarName.name = "AvatarName";
            avatarNumber = Label(panel, "", 64, 555, 480, 42, 25);
            avatarNumber.color = muted;
            characterError = Label(panel, "", 64, 640, 500, 80, 24);
            characterError.name = "CharacterError";
            characterError.textWrappingMode = TextWrappingModes.Normal;
            characterError.color = new Color(1, 0.62f, 0.55f);
            Image(Rect("Divider", panel, 600, 170, 2, 520), new Color(1, 1, 1, 0.12f));
            RectTransform preview = Rect("Preview", panel, 650, 105, 870, 520);
            RawImage image = preview.gameObject.AddComponent<RawImage>();
            characterPreview = preview.gameObject.AddComponent<OpeningMenuCharacterPreview>();
            characterPreview.Initialize(image);
            RectTransform overlay = Rect("PreviewLoading", panel, 650, 105, 870, 520);
            characterLoading = LoadingArc("LoadingIndicator", overlay);
            characterLoading.gameObject.SetActive(false);
            ButtonManager previous = Button(panel, "PreviousButton", "‹", 910, 640, 72, 62, () => SelectAvatar(-1));
            previous.textSize = 52;
            previous.UpdateUI();
            ButtonManager next = Button(panel, "NextButton", "›", 1180, 640, 72, 62, () => SelectAvatar(1));
            next.textSize = 52;
            next.UpdateUI();
            Button(character, "<BackButton", "‹  Back", 0, 810, 185, 72, LeaveCharacter);
            selectedAvatar = PlayerSpawner.Prefabs.Count == 0 ? 0
                : (int)(userSettings.Player.AvatarIndex % (uint)PlayerSpawner.Prefabs.Count);
        }

        /// <summary>
        /// Restores the saved identity and opens the character page.
        /// </summary>
        private void ShowCharacter()
        {
            playerName.SetTextWithoutNotify(userSettings.Player.PlayerName);
            selectedAvatar = PlayerSpawner.Prefabs.Count == 0 ? 0
                : (int)(userSettings.Player.AvatarIndex % (uint)PlayerSpawner.Prefabs.Count);
            if (PlayerSpawner.Prefabs.Count == 0
                || !characterPreview.IsDisplayingAvatar(PlayerSpawner.Prefabs[selectedAvatar]))
            {
                characterPreview.ClearAvatar();
            }
            Show(character);
            RefreshAvatar();
        }

        /// <summary>
        /// Cycles in either direction, wrapping at both ends of the registered roster.
        /// </summary>
        /// <param name="direction">The signed number of entries to advance.</param>
        private void SelectAvatar(int direction)
        {
            int count = PlayerSpawner.Prefabs.Count;
            if (count > 0)
            {
                selectedAvatar = ((selectedAvatar + direction) % count + count) % count;
                RefreshAvatar();
            }
        }

        /// <summary>
        /// Updates the selected name and queues its model's preview transition.
        /// </summary>
        private void RefreshAvatar()
        {
            InvalidateAvatarSelection();
            characterError.text = string.Empty;
            if (PlayerSpawner.Prefabs.Count == 0)
            {
                avatarName.text = "No characters available";
                avatarNumber.text = string.Empty;
                characterPreview.ClearAvatar();
                ScheduleAvatarPreparation();
                return;
            }

            string name = PlayerSpawner.Prefabs[selectedAvatar];
            avatarName.text = name;
            avatarNumber.text = $"{selectedAvatar + 1} / {PlayerSpawner.Prefabs.Count}";
            HasPendingAvatarSelection = true;
            bool needsLoading = !characterPreview.HasPreparedAvatar(name);
            characterLoading.gameObject.SetActive(needsLoading);
            characterPreview.SetWaitingForAvatar(needsLoading);
            PresentSelectedAvatar(name);
            ScheduleAvatarPreparation();
        }

        /// <summary>
        /// Presents the current selection once preparation has succeeded or failed.
        /// </summary>
        /// <param name="name">The name of the avatar whose preparation may have finished.</param>
        private void PresentSelectedAvatar(string name)
        {
            if (!HasPendingAvatarSelection || !character.gameObject.activeInHierarchy
                || PlayerSpawner.Prefabs[selectedAvatar] != name)
            {
                return;
            }

            if (unavailableAvatars.Contains(name))
            {
                characterPreview.SetWaitingForAvatar(false);
                characterPreview.ClearAvatar();
                characterError.text = "The preview for this character is unavailable.";
                characterLoading.gameObject.SetActive(false);
                HasPendingAvatarSelection = false;
            }
            else if (characterPreview.HasPreparedAvatar(name))
            {
                characterPreview.SetWaitingForAvatar(false);
                int version = avatarSelectionVersion;
                characterPreview.ShowPreparedAvatar(name, () => StartCoroutine(FinishAvatarSelection(version)));
            }
        }

        /// <summary>Keeps the arc visible until the incoming model has had a chance to render.</summary>
        /// <param name="version">The selection version this presentation belongs to.</param>
        /// <returns>An enumerator that waits one frame before ending the current selection.</returns>
        private IEnumerator FinishAvatarSelection(int version)
        {
            yield return null;
            if (version == avatarSelectionVersion)
            {
                characterLoading.gameObject.SetActive(false);
                HasPendingAvatarSelection = false;
            }
        }

        /// <summary>Creates a centered loading arc that passes pointer input through.</summary>
        /// <param name="name">The hierarchy name of the indicator.</param>
        /// <param name="parent">The container to center the indicator in.</param>
        /// <returns>The centered arc component.</returns>
        private static OpeningMenuLoadingIndicator LoadingArc(string name, RectTransform parent)
        {
            RectTransform indicator = Rect(name, parent, 0, 0, 64, 64);
            indicator.anchorMin = indicator.anchorMax = indicator.pivot = new Vector2(0.5f, 0.5f);
            indicator.anchoredPosition = Vector2.zero;
            OpeningMenuLoadingIndicator arc = indicator.gameObject.AddComponent<OpeningMenuLoadingIndicator>();
            arc.color = Color.white;
            arc.raycastTarget = false;
            return arc;
        }

        /// <summary>
        /// Queues the selected preview first and the next neighbor while Character is visible.
        /// </summary>
        private void ScheduleAvatarPreparation()
        {
            if (IsInGame)
            {
                return;
            }
            string requested = null;
            int count = PlayerSpawner.Prefabs.Count;
            if (IsReady && canvas.gameObject.activeInHierarchy && count > 0
                && (home.gameObject.activeSelf || character.gameObject.activeSelf))
            {
                string selected = PlayerSpawner.Prefabs[selectedAvatar];
                if (NeedsAvatarPreparation(selected))
                {
                    requested = selected;
                }
                else if (character.gameObject.activeInHierarchy && count > 1)
                {
                    string neighbor = PlayerSpawner.Prefabs[(selectedAvatar + 1) % count];
                    if (NeedsAvatarPreparation(neighbor))
                    {
                        requested = neighbor;
                    }
                }
            }

            if (requested != requestedAvatarPreparation)
            {
                if (requestedAvatarPreparation != null
                    && avatarRequests.TryGetValue(requestedAvatarPreparation, out ResourceRequest previous)
                    && previous.isDone)
                {
                    avatarRequests.Remove(requestedAvatarPreparation);
                }
                requestedAvatarPreparation = requested;
                avatarPreparationVersion++;
            }
            if (avatarPreparation == null && requestedAvatarPreparation != null)
            {
                avatarPreparation = StartCoroutine(PrepareCharacters());
            }
        }

        /// <summary>Checks whether a preview can still be prepared.</summary>
        /// <param name="name">The registered avatar name.</param>
        /// <returns>True when the avatar can be prepared and has no cached visual.</returns>
        private bool NeedsAvatarPreparation(string name) => !unavailableAvatars.Contains(name)
            && !characterPreview.HasPreparedAvatar(name);

        /// <summary>Builds selected and neighboring previews one at a time while work is scheduled.</summary>
        /// <returns>An enumerator yielding during each avatar's preparation.</returns>
        private IEnumerator PrepareCharacters()
        {
            // Give the menu and the loading indicator a frame before requesting Unity assets.
            yield return null;
            if (!idleRequested && requestedAvatarPreparation != null)
            {
                ResourceRequest idle = OpeningMenuCharacterPreview.LoadOriginalAsset<AnimationClip>("Prefabs/Players/PlayerIdle");
                yield return idle;
                originalIdle = idle.asset as AnimationClip;
                idleRequested = true;
            }
            while (requestedAvatarPreparation != null)
            {
                string name = requestedAvatarPreparation;
                int version = avatarPreparationVersion;
                ResourceRequest request = GetAvatarRequest(name);
                if (request == null || !request.isDone)
                {
                    // Re-read the scheduled name on the next frame so an obsolete load cannot hold the worker.
                    yield return null;
                    continue;
                }
                avatarRequests.Remove(name);
                if (request.asset is GameObject prefab)
                {
#if UNITY_EDITOR
                    // Editor material references resolve textures lazily, even after the prefab request completes.
                    const string resourcesPrefix = "Assets/Resources/";
                    foreach (string dependency in UnityEditor.AssetDatabase.GetDependencies(UnityEditor.AssetDatabase.GetAssetPath(prefab)))
                    {
                        if (version != avatarPreparationVersion)
                        {
                            break;
                        }
                        if (dependency.StartsWith(resourcesPrefix, System.StringComparison.Ordinal)
                            && UnityEditor.AssetDatabase.GetMainAssetTypeAtPath(dependency) == typeof(Texture2D))
                        {
                            string resourcePath = System.IO.Path.ChangeExtension(dependency.Substring(resourcesPrefix.Length), null);
                            yield return OpeningMenuCharacterPreview.LoadOriginalAsset<Texture2D>(resourcePath);
                        }
                    }
#endif
                    if (version == avatarPreparationVersion)
                    {
                        yield return characterPreview.PrepareAvatar(name, prefab, originalIdle,
                            () => version == avatarPreparationVersion);
                    }
                }
                else
                {
                    unavailableAvatars.Add(name);
                }
                if (version == avatarPreparationVersion)
                {
                    if (characterPreview.LastPreparationFailure == name)
                    {
                        unavailableAvatars.Add(name);
                    }
                    PresentSelectedAvatar(name);
                    ScheduleAvatarPreparation();
                }
            }
            avatarPreparation = null;
        }

        /// <summary>Reuses an in-flight load or starts an original prefab request if a slot is available.</summary>
        /// <param name="name">The registered avatar prefab to load.</param>
        /// <returns>The Unity request, or null while all load slots are occupied.</returns>
        private ResourceRequest GetAvatarRequest(string name)
        {
            if (avatarRequests.TryGetValue(name, out ResourceRequest request))
            {
                return request;
            }
            if (avatarRequests.Count >= maxAvatarRequests)
            {
                return null;
            }

            request = OpeningMenuCharacterPreview.LoadOriginalAsset<GameObject>($"Materials/CC4/{name}/Prefabs/{name}");
            avatarRequests.Add(name, request);
            request.completed += _ =>
            {
                if (this != null && name != requestedAvatarPreparation
                    && avatarRequests.TryGetValue(name, out ResourceRequest previous) && previous == request)
                {
                    avatarRequests.Remove(name);
                }
            };
            return request;
        }

        /// <summary>Cancels a superseded selection and its pending preview transition.</summary>
        private void InvalidateAvatarSelection()
        {
            avatarSelectionVersion++;
            HasPendingAvatarSelection = false;
            characterPreview.CancelPendingTransition();
            characterPreview.SetWaitingForAvatar(false);
            characterLoading.gameObject.SetActive(false);
        }

        /// <summary>
        /// Cancels pending selection feedback and restores the saved selection.
        /// </summary>
        private void StopCharacterLoad()
        {
            if (IsInGame)
            {
                return;
            }
            InvalidateAvatarSelection();
            selectedAvatar = PlayerSpawner.Prefabs.Count == 0 ? 0
                : (int)(userSettings.Player.AvatarIndex % (uint)PlayerSpawner.Prefabs.Count);
        }

        /// <summary>
        /// Discards the character draft and returns home when Escape is pressed.
        /// </summary>
        internal void CancelCharacter()
        {
            SaveSettings();
            ShowHome();
        }

        /// <summary>
        /// Validates and saves the identity before returning to the home screen.
        /// </summary>
        private void LeaveCharacter()
        {
            string name = playerName.text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                characterError.text = "Enter a name with at least one visible character.";
                return;
            }

            userSettings.Player.PlayerName = name;
            if (PlayerSpawner.Prefabs.Count > 0)
            {
                userSettings.Player.AvatarIndex = (uint)selectedAvatar;
            }
            dirty = true;
            SaveSettings();
            ShowHome();
        }
    }
}
