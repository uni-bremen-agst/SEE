using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Michsky.MUIP;
using SEE.Extensions;
using SEE.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SEE.UI.Menu
{
    /// <summary>
    /// Represents the result of a <see cref="ConfirmDialog"/>.
    /// </summary>
    public enum ConfirmResult
    {
        /// <summary>
        /// The user confirmed the dialog.
        /// </summary>
        Confirmed,

        /// <summary>
        /// The user explicitly declined the dialog.
        /// </summary>
        Declined,

        /// <summary>
        /// The user closed the dialog using its close button.
        /// </summary>
        Closed
    }

    /// <summary>
    /// Configuration for the confirm dialog.
    /// </summary>
    /// <param name="Description">The description of the dialog, can be up to three lines long.</param>
    /// <param name="Title">The title of the dialog displayed in the top bar. Should be kept short.</param>
    /// <param name="YesText">The text of the confirm button.</param>
    /// <param name="NoText">The text of the cancel button.</param>
    /// <param name="YesIcon">The icon of the confirm button, given as a FontAwesome character (see <see cref="Icons"/>).</param>
    /// <param name="NoIcon">The icon of the cancel button, given as a FontAwesome character (see <see cref="Icons"/>).</param>
    /// <param name="YesColor">The color of the confirm button. Note that the text will be white, so choose a dark color.</param>
    /// <param name="ShowCloseButton">Whether the dialog's close button should be shown.</param>
    /// <param name="Size">The size of the dialog, for descriptions longer than three lines; null
    /// keeps the size of the prefab. With a size, the description is shown completely: if it does
    /// not fit, it can be scrolled.</param>
    /// <param name="YesDelaySeconds">How long the confirm button ignores clicks after the dialog has
    /// faded in, in seconds; 0 (the default) for not at all. For dialogs that ask for consent: a
    /// click meant for something else at the same place (e.g. the confirm button of another
    /// dialog that was just closed) must not land on the confirm button of a dialog that appeared
    /// meanwhile.</param>
    public record ConfirmConfiguration(
        string Description,
        string Title = "Are you sure?",
        string YesText = "Confirm",
        string NoText = "Cancel",
        char YesIcon = Icons.Checkmark,
        char NoIcon = 'X',
        Color? YesColor = null,
        Color? NoColor = null,
        bool ShowCloseButton = true,
        Vector2? Size = null,
        float YesDelaySeconds = 0)
    {
        /// <summary>
        /// A pre-made configuration for a delete dialog.
        /// </summary>
        /// <param name="description">The description of the dialog, can be up to three lines long.</param>
        /// <returns>A configuration for a delete dialog.</returns>
        public static ConfirmConfiguration Delete(string description)
        {
            return new ConfirmConfiguration(description, Title: "Really delete?",
                                            YesText: "Delete", YesIcon: Icons.Trash, YesColor: Color.red.Darker());
        }

        /// <summary>
        /// Returns a configuration with explicit yes and no choices.
        /// </summary>
        /// <param name="description">The description shown in the dialog.</param>
        /// <param name="showCloseButton">Whether the dialog's close button should be shown.</param>
        /// <returns>A yes/no confirmation configuration.</returns>
        public static ConfirmConfiguration YesNo(string description, bool showCloseButton = true)
        {
            return new ConfirmConfiguration(description,
                                            YesText: "Yes", YesIcon: Icons.Checkmark, YesColor: Color.green.Darker(),
                                            NoText: "No", NoIcon: 'X', NoColor: Color.red.Darker(),
                                            ShowCloseButton: showCloseButton);
        }
    }

    /// <summary>
    /// A simple configurable confirmation dialog with a "confirm" and a "cancel" button.
    /// </summary>
    public class ConfirmDialog : PlatformDependentComponent
    {
        /// <summary>
        /// The duration of the fade animation in seconds.
        /// </summary>
        private const float animationDuration = 1.0f;

        /// <summary>
        /// Prefab for the dialog.
        /// </summary>
        private const string dialogMenuPrefab = UIPrefabFolder + "ConfirmDialog";

        /// <summary>
        /// The default color of the confirm button.
        /// </summary>
        private static readonly Color defaultYesColor = Color.green.Darker();  // Slightly darker green.

        /// <summary>
        /// The default color of the cancel button.
        /// </summary>
        private static readonly Color defaultNoColor = new Color32(74, 78, 152, 255); // The default blue.

        /// <summary>
        /// Whether the dialog should be destroyed after it is closed (and faded out).
        /// </summary>
        private bool oneTime;

        /// <summary>
        /// The dialog menu game object.
        /// </summary>
        [ManagedUI]
        private GameObject Dialog { get; set; }

        /// <summary>
        /// The canvas group of the dialog, used for fading in and out.
        /// </summary>
        private CanvasGroup CanvasGroup { get; set; }

        /// <summary>
        /// The title of the dialog.
        /// </summary>
        private TextMeshProUGUI Title { get; set; }

        /// <summary>
        /// The description of the dialog.
        /// Can be up to three lines long.
        /// </summary>
        private TextMeshProUGUI Description { get; set; }

        /// <summary>
        /// The negative/"cancel" button of the dialog.
        /// </summary>
        private ButtonManager NoButton { get; set; }

        /// <summary>
        /// The positive/"confirm" button of the dialog.
        /// </summary>
        private ButtonManager YesButton { get; set; }

        /// <summary>
        /// The button for closing the dialog without making an explicit choice.
        /// </summary>
        private ButtonManager CloseButton { get; set; }

        /// <summary>
        /// The image component of the <see cref="YesButton"/> controlling its color.
        /// </summary>
        private Image YesButtonImage { get; set; }

        /// <summary>
        /// The image component of the <see cref="NoButton"/> controlling its color.
        /// </summary>
        private Image NoButtonImage { get; set; }

        /// <summary>
        /// The TextMeshPro component for the icon of the <see cref="NoButton"/>.
        /// </summary>
        private TextMeshProUGUI NoIcon { get; set; }

        /// <summary>
        /// The TextMeshPro component for the icon of the <see cref="YesButton"/>.
        /// </summary>
        private TextMeshProUGUI YesIcon { get; set; }

        /// <summary>
        /// An event that is invoked when the user makes a choice in the dialog (including closing it).
        /// </summary>
        private UnityEvent<ConfirmResult> OnChoiceMade { get; } = new();

        /// <summary>
        /// The game object under which the dialogs are instantiated.
        /// </summary>
        private static Lazy<GameObject> dialogGameObject;

        /// <summary>
        /// Property of <see cref="dialogGameObject"/>.
        /// This is required because the static variable is not cleared with each
        /// execution of SEE, and therefore, there may be an attempt to access a
        /// <see cref="GameObject"/> that no longer exists.
        /// </summary>
        private static Lazy<GameObject> DialogGameObject
        {
            get
            {
                if (dialogGameObject == null || dialogGameObject.Value == null)
                {
                    dialogGameObject = new(() => new("ConfirmDialogs"));
                }
                return dialogGameObject;
            }
        }

        /// <summary>
        /// The ongoing fade animation of the dialog, if any.
        /// </summary>
        private Tweener existingFade;

        /// <summary>
        /// The scroll view around <see cref="Description"/>, or null if the dialog has the
        /// prefab's size (see <see cref="ConfirmConfiguration.Size"/>).
        /// </summary>
        private ScrollRect scrollView;

        /// <summary>
        /// The time (<see cref="Time.realtimeSinceStartup"/>) from which the confirm button reacts to
        /// clicks; see <see cref="ConfirmConfiguration.YesDelaySeconds"/>.
        /// </summary>
        private float yesUsableFrom;

        /// <summary>
        /// The time from which the confirm button of a dialog shown at <paramref name="shownAt"/>
        /// reacts: after it has faded in and then <paramref name="delaySeconds"/> more; at once
        /// without a delay.
        /// </summary>
        /// <param name="shownAt">When the dialog started to fade in (<see cref="Time.realtimeSinceStartup"/>).</param>
        /// <param name="delaySeconds">See <see cref="ConfirmConfiguration.YesDelaySeconds"/>.</param>
        /// <returns>The time from which a click on the confirm button counts.</returns>
        internal static float YesUsableFrom(float shownAt, float delaySeconds) =>
            delaySeconds > 0 ? shownAt + animationDuration + delaySeconds : float.NegativeInfinity;

        /// <summary>
        /// Initializes the dialog.
        /// </summary>
        protected override void StartDesktop()
        {
            Dialog = PrefabInstantiator.InstantiatePrefab(dialogMenuPrefab, Canvas.transform, false);
            CanvasGroup = Dialog.MustGetComponent<CanvasGroup>();
            NoButton = Dialog.transform.Find("Content/Buttons/Cancel").gameObject.MustGetComponent<ButtonManager>();
            NoIcon = NoButton.transform.Find("Texts/Icon").gameObject.MustGetComponent<TextMeshProUGUI>();
            YesButton = Dialog.transform.Find("Content/Buttons/Confirm").gameObject.MustGetComponent<ButtonManager>();
            YesIcon = YesButton.transform.Find("Texts/Icon").gameObject.MustGetComponent<TextMeshProUGUI>();
            YesButtonImage = YesButton.gameObject.MustGetComponent<Image>();
            NoButtonImage = NoButton.gameObject.MustGetComponent<Image>();
            Title = Dialog.transform.Find("Dragger/Text").gameObject.MustGetComponent<TextMeshProUGUI>();
            Description = Dialog.transform.Find("Content/Description").gameObject.MustGetComponent<TextMeshProUGUI>();
            CloseButton = Dialog.transform.Find("Dragger/CancelDragger").gameObject.MustGetComponent<ButtonManager>();

            YesButton.onClick.AddListener(() =>
            {
                // The button is not interactable before, but a click must not count even if it gets through.
                if (Time.realtimeSinceStartup >= yesUsableFrom)
                {
                    OnChoiceMade.Invoke(ConfirmResult.Confirmed);
                }
            });
            NoButton.onClick.AddListener(() => OnChoiceMade.Invoke(ConfirmResult.Declined));
            CloseButton.onClick.AddListener(() => OnChoiceMade.Invoke(ConfirmResult.Closed));
            OnChoiceMade.AddListener(_ => CloseMenu());
        }

        /// <summary>
        /// Sets up the dialog with the given <paramref name="configuration"/> and fades it in.
        /// </summary>
        /// <param name="configuration">The configuration for the dialog.</param>
        private void ShowMenu(ConfirmConfiguration configuration)
        {
            // Show texts as they are: TextMeshPro would otherwise turn a backslash followed by
            // n or t (e.g. in the path C:\SEE\Adapters\netcoredbg) into a line break or tab.
            // Real line breaks in the texts are not affected.
            Title.parseCtrlCharacters = false;
            Description.parseCtrlCharacters = false;
            if (configuration.Size.HasValue)
            {
                ApplySize(configuration.Size.Value);
            }
            Title.text = configuration.Title;
            Description.text = configuration.Description;
            if (scrollView != null)
            {
                // Starts at the beginning of the text.
                FitDescriptionHeight();
                scrollView.verticalNormalizedPosition = 1;
            }
            YesButton.buttonText = configuration.YesText;
            YesButton.UpdateUI();
            NoButton.buttonText = configuration.NoText;
            NoButton.UpdateUI();
            YesIcon.text = configuration.YesIcon.ToString();
            YesButtonImage.color = configuration.YesColor ?? defaultYesColor;
            NoButtonImage.color = configuration.NoColor ?? defaultNoColor;
            NoIcon.text = configuration.NoIcon.ToString();
            CloseButton.gameObject.SetActive(configuration.ShowCloseButton);

            Dialog.SetActive(true);
            Dialog.transform.SetAsLastSibling();
            existingFade?.Kill();
            existingFade = CanvasGroup.DOFade(1f, animationDuration);
            yesUsableFrom = YesUsableFrom(Time.realtimeSinceStartup, configuration.YesDelaySeconds);
            if (configuration.YesDelaySeconds > 0)
            {
                YesButton.Interactable(false);
                EnableYesButtonAsync().Forget();
            }
        }

        /// <summary>Makes the confirm button interactable from <see cref="yesUsableFrom"/> on.</summary>
        private async UniTaskVoid EnableYesButtonAsync()
        {
            bool cancelled = await UniTask.WaitUntil(() => Time.realtimeSinceStartup >= yesUsableFrom,
                                                     cancellationToken: this.GetCancellationTokenOnDestroy())
                                          .SuppressCancellationThrow();
            if (!cancelled && YesButton != null)
            {
                YesButton.Interactable(true);
            }
        }

        /// <summary>
        /// Makes the dialog <paramref name="size"/> large (at most 90 % of the canvas) and lets the
        /// description fill the space between the title bar and the buttons, in a scroll view, so
        /// that a long text is shown completely and at a readable size.
        /// </summary>
        /// <remarks>
        /// The prefab gives the description a fixed height that fits three short lines; without
        /// this, a long text is shrunk to the minimal font size and still overflows the dialog.
        /// </remarks>
        /// <param name="size">The wanted size in canvas units.</param>
        private void ApplySize(Vector2 size)
        {
            if (Canvas.transform is RectTransform canvas && canvas.rect.width > 0 && canvas.rect.height > 0)
            {
                size = Vector2.Min(size, canvas.rect.size * 0.9f);
            }
            ((RectTransform)Dialog.transform).sizeDelta = size;
            float titleBar = ((RectTransform)Title.transform.parent).rect.height;
            float buttons = ((RectTransform)YesButton.transform.parent).rect.height;
            const float padding = 16;
            MakeDescriptionScrollable(Mathf.Max(80, size.y - titleBar - buttons - padding));
        }

        /// <summary>
        /// Puts <see cref="Description"/> into a scroll view of the given height, with a vertical
        /// scroll bar that is shown only if the text is longer, and a fixed, readable font size.
        /// </summary>
        /// <param name="height">The height of the visible part in canvas units.</param>
        private void MakeDescriptionScrollable(float height)
        {
            if (scrollView != null)
            {
                // Shown again with another size.
                ((RectTransform)scrollView.transform).sizeDelta = new Vector2(scrollView.viewport.sizeDelta.x, height);
                return;
            }
            const float barWidth = 14;
            RectTransform description = Description.rectTransform;
            Transform content = description.parent;

            // The viewport takes the description's place in the content's layout group, which
            // controls the width of its children but not their height.
            GameObject viewport = new("DescriptionViewport", typeof(RectTransform), typeof(RectMask2D),
                                      typeof(Image), typeof(ScrollRect));
            RectTransform viewportRect = (RectTransform)viewport.transform;
            viewportRect.SetParent(content, false);
            viewportRect.SetSiblingIndex(description.GetSiblingIndex());
            viewportRect.sizeDelta = new Vector2(description.sizeDelta.x, height);
            // Invisible, but receives the scroll wheel also where there is no text.
            viewport.GetComponent<Image>().color = Color.clear;

            description.SetParent(viewportRect, false);
            description.anchorMin = new Vector2(0, 1);
            description.anchorMax = new Vector2(1, 1);
            description.pivot = new Vector2(0.5f, 1);
            description.anchoredPosition = Vector2.zero;
            description.sizeDelta = new Vector2(-barWidth - 6, 0);
            Description.enableAutoSizing = false;
            Description.fontSize = 22;
            Description.alignment = TextAlignmentOptions.TopLeft;
            Description.overflowMode = TextOverflowModes.Overflow;
            // The height of the text is set by FitDescriptionHeight.

            GameObject bar = new("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            RectTransform barRect = (RectTransform)bar.transform;
            barRect.SetParent(viewportRect, false);
            barRect.anchorMin = new Vector2(1, 0);
            barRect.anchorMax = new Vector2(1, 1);
            barRect.pivot = new Vector2(1, 0.5f);
            barRect.sizeDelta = new Vector2(barWidth, 0);
            bar.GetComponent<Image>().color = new Color(1, 1, 1, 0.1f);
            GameObject handle = new("Handle", typeof(RectTransform), typeof(Image));
            RectTransform handleRect = (RectTransform)handle.transform;
            handleRect.SetParent(barRect, false);
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.sizeDelta = Vector2.zero;
            Image handleImage = handle.GetComponent<Image>();
            handleImage.color = new Color(1, 1, 1, 0.6f);
            Scrollbar scrollbar = bar.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;

            ScrollRect scrollRect = viewport.GetComponent<ScrollRect>();
            scrollRect.content = description;
            scrollRect.viewport = viewportRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            // The mouse wheel is handled in UpdateDesktop, so it must not scroll here as well.
            scrollRect.scrollSensitivity = 0;
            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            scrollView = scrollRect;
        }

        /// <summary>
        /// How many lines of the description one step of the mouse wheel scrolls.
        /// </summary>
        private const int linesPerWheelStep = 3;

        /// <summary>
        /// Keeps the height of the scrollable description equal to the height of its text and
        /// scrolls it with the mouse wheel, by <see cref="linesPerWheelStep"/> lines per step, while
        /// the mouse is over it.
        /// </summary>
        protected override void UpdateDesktop()
        {
            if (scrollView == null || !Dialog.activeInHierarchy)
            {
                return;
            }
            FitDescriptionHeight();
            float wheel = Input.mouseScrollDelta.y;
            RectTransform viewport = scrollView.viewport;
            float overflow = Description.rectTransform.rect.height - viewport.rect.height;
            if (wheel == 0 || overflow <= 0
                || !RectTransformUtility.RectangleContainsScreenPoint(viewport, Input.mousePosition, CanvasCamera()))
            {
                return;
            }
            // Only the direction counts: the size of the wheel delta differs between mice and
            // settings (in Play mode, one step moved the text by a tenth of a line). Wheel up
            // (positive) moves towards the beginning of the text (position 1).
            float step = Mathf.Sign(wheel) * linesPerWheelStep * LineHeight();
            scrollView.verticalNormalizedPosition
                = Mathf.Clamp01(scrollView.verticalNormalizedPosition + step / overflow);
        }

        /// <summary>
        /// The height of one line of the description in canvas units.
        /// </summary>
        /// <returns>The height of the first line, or an estimate from the font size if the
        /// text has not been laid out yet.</returns>
        private float LineHeight()
        {
            TMP_TextInfo info = Description.textInfo;
            if (info != null && info.lineCount > 0 && info.lineInfo[0].lineHeight > 0)
            {
                return info.lineInfo[0].lineHeight;
            }
            return Description.fontSize * 1.2f;
        }

        /// <summary>
        /// Sets the height of the scrollable description to the height of its text, so that the
        /// scroll view knows how far it can scroll and shows its scroll bar.
        /// </summary>
        /// <remarks>
        /// This is done directly instead of with a <see cref="ContentSizeFitter"/>, so that it does
        /// not depend on when Unity rebuilds the layout; the dialog may still be inactive when its
        /// text is set. If the description were lower than its text, the text would still be
        /// drawn, but the scroll view would have nothing to scroll and would hide its scroll bar.
        /// </remarks>
        private void FitDescriptionHeight()
        {
            RectTransform description = Description.rectTransform;
            float height = Description.preferredHeight;
            if (!Mathf.Approximately(description.rect.height, height))
            {
                description.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            }
        }

        /// <summary>
        /// The camera of the canvas the dialog is on, or null if the canvas is drawn over the
        /// screen without a camera.
        /// </summary>
        /// <returns>The camera for converting screen points into the canvas.</returns>
        private Camera CanvasCamera()
        {
            UnityEngine.Canvas canvas = Dialog.GetComponentInParent<UnityEngine.Canvas>();
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }

        /// <summary>
        /// Closes the dialog by fading it out.
        /// </summary>
        private void CloseMenu()
        {
            existingFade?.Kill();
            existingFade = CanvasGroup.DOFade(0f, animationDuration).OnComplete(DisableMenu);
        }

        /// <summary>
        /// Disables/destroys the dialog after it has been faded out.
        /// </summary>
        private void DisableMenu()
        {
            if (oneTime)
            {
                Destroyer.Destroy(this);
            }
            else
            {
                Dialog.SetActive(false);
            }
        }

        /// <summary>
        /// Shows a confirmation dialog with the given <paramref name="configuration"/>
        /// and waits for the user to make a choice.
        /// </summary>
        /// <param name="configuration">The configuration for the dialog.</param>
        /// <returns>Whether the user confirmed the dialog.</returns>
        public static async UniTask<bool> ConfirmAsync(ConfirmConfiguration configuration)
        {
            return await ConfirmWithResultAsync(configuration) == ConfirmResult.Confirmed;
        }

        /// <summary>
        /// Shows a confirmation dialog with the given <paramref name="configuration"/>
        /// and waits for the user to make a choice.
        /// </summary>
        /// <param name="configuration">The configuration for the dialog.</param>
        /// <returns>The user's choice.</returns>
        public static UniTask<ConfirmResult> ConfirmWithResultAsync(ConfirmConfiguration configuration)
        {
            return ConfirmWithResultAsync(configuration, CancellationToken.None);
        }

        /// <summary>
        /// Shows a confirmation dialog with the given <paramref name="configuration"/>
        /// and waits for the user to make a choice, or until <paramref name="cancellationToken"/>
        /// is cancelled; then the dialog is closed as if its close button had been pressed.
        /// </summary>
        /// <param name="configuration">The configuration for the dialog.</param>
        /// <param name="cancellationToken">Closes the dialog without a choice. It must be
        /// cancelled on the main thread (e.g. with <c>CancelAfterSlim</c>).</param>
        /// <returns>The user's choice, or <see cref="ConfirmResult.Closed"/> if cancelled.</returns>
        public static async UniTask<ConfirmResult> ConfirmWithResultAsync(ConfirmConfiguration configuration,
                                                                          CancellationToken cancellationToken)
        {
            ConfirmDialog dialog = DialogGameObject.Value.AddComponent<ConfirmDialog>();
            dialog.oneTime = true;
            try
            {
                // May need to wait for initialization.
                await UniTask.WaitUntil(() => dialog.Dialog != null, cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Destroyer.Destroy(dialog);
                return ConfirmResult.Closed;
            }
            dialog.ShowMenu(configuration);
            try
            {
                return await dialog.OnChoiceMade.OnInvokeAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                dialog.CloseMenu();
                return ConfirmResult.Closed;
            }
        }
    }
}
