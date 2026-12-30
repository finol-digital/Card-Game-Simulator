/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Cgs.CardGameView.Multiplayer;
using Cgs.GameContent;
using Cgs.Localization;
using Cgs.Play;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Viewer
{
    public enum CardViewerMode
    {
        Minimal = 0,
        Expanded = 1,
        Maximal = 2
    }

    [NoAutoStaticsCleanup]
    public class CardViewer : MonoBehaviour, ICardDisplay, ICardPresentationDisplay, IPointerDownHandler, ISelectHandler, IDeselectHandler
    {
        private const string SetLabel = "Set";
        private const string IdLabel = "Id";
        private const string Delimiter = ": ";
        private const string LabelStart = "<b><color=#FFD27F>";
        private const string LabelEnd = "</color></b>";

        // Unity's other tag, quad, is left out because it stands alone, so it cannot be unbalanced
        private static readonly Regex MarkupTag =
            new("<(/?)(b|i|size|color|material)\\b[^<>]*>", RegexOptions.IgnoreCase);
        private const float PageAxisPressDeadZone = 0.5f;
        private const float PropertyListScrollStep = 0.8f;

        /// <summary>The viewer, created on first use on a screen that does not include one.</summary>
        public static CardViewer Instance
        {
            get
            {
                var existing = Existing;
                if (existing != null || Create == null)
                    return existing;

                _instance = Create();
                Created?.Invoke(_instance);
                return _instance;
            }
        }

        /// <summary>The viewer if it exists, without creating it.</summary>
        public static CardViewer Existing
        {
            get
            {
                if (_instance != null)
                    return _instance;

                var cardViewerGameObject = GameObject.FindWithTag(Tags.CardViewer);
                _instance = cardViewerGameObject != null ? cardViewerGameObject.GetOrAddComponent<CardViewer>() : null;
                return _instance;
            }
        }

        /// <summary>Whether the viewer is shown, without creating it.</summary>
        public static bool IsShown => Existing != null && Existing.IsVisible;

        public static bool HasSelectedCard => (IsShown || IsZoomed) && Existing.SelectedCardModel != null;

        /// <summary>Whether the viewer was shown as of its last update, without creating it.</summary>
        public static bool WasShown => Existing != null && Existing.WasVisible;

        /// <summary>Whether the viewer is zoomed in, without creating it.</summary>
        public static bool IsZoomed => Existing != null && Existing.Zoom;

        /// <summary>Creates the viewer the first time it is needed, on a screen that does not include one.</summary>
        internal static System.Func<CardViewer> Create { get; set; }

        /// <summary>Sets up a viewer that <see cref="Create"/> made, once it is the instance.</summary>
        internal static System.Action<CardViewer> Created { get; set; }

        private static CardViewer _instance;

        internal static bool HasShortcutFocus => _instance != null &&
                                                 (_instance.IsVisible || _instance.WasVisible || _instance.Zoom);

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            Create = null;
            Created = null;
        }

        public CardViewerMode Mode
        {
            get => _mode;
            set
            {
                _mode = value == CardViewerMode.Maximal && maximal == null ? CardViewerMode.Expanded : value;
                Redisplay();
            }
        }

        private CardViewerMode _mode;

        [SerializeField] CanvasGroup preview;
        [SerializeField] bool alwaysShowHoverInViewer;

        [SerializeField] CanvasGroup minimal;
        [SerializeField] CanvasGroup expanded;
        [SerializeField] CardActionPanel cardActionPanel;
        [SerializeField] CanvasGroup maximal;

        [SerializeField] ScrollRect maximalScrollRect;

        [SerializeField] RectTransform zoomPanel;

        [SerializeField] List<Text> previewNameText;
        [SerializeField] List<Text> previewIdText;
        [SerializeField] Button expandButton;
        [SerializeField] Button imageButton;
        [SerializeField] List<AspectRatioFitter> cardAspectRatioFitters;
        [SerializeField] List<Image> cardImages;
        [SerializeField] List<Text> nameTexts;
        [SerializeField] List<Text> uniqueIdTexts;
        [SerializeField] Text idText;
        [SerializeField] Text setText;
        [SerializeField] Text propertyTextTemplate;
        [SerializeField] List<Dropdown> propertySelectors;
        [SerializeField] List<Text> propertyValueTexts;
        [SerializeField] Text propertyListText;
        [SerializeField] RectTransform buttonsPanel;
        [SerializeField] Button previousButton;
        [SerializeField] Button nextButton;

        public RectTransform ZoomPanel => zoomPanel;

        public RectTransform ButtonsPanel => buttonsPanel;

        public Button PreviousButton => previousButton;

        public Button NextButton => nextButton;

        private bool CanSelectCards => buttonsPanel != null && buttonsPanel.gameObject.activeSelf;

        private List<Text> PropertyTexts { get; } = new();
        private List<Dropdown.OptionData> PropertyOptions { get; } = new();
        private List<string> PropertyPaths { get; } = new();
        private List<string> PropertyLabels { get; } = new();

        private int PrimaryPropertyIndex
        {
            get
            {
                var primaryPropertyIndex = 0;
                for (var i = 0; i < PropertyOptions.Count; i++)
                    if (i < PropertyPaths.Count && PropertyPaths[i].Equals(CardGameManager.Current.CardPrimaryProperty))
                        primaryPropertyIndex = i;
                return primaryPropertyIndex;
            }
        }

        private string SelectedPropertyName
        {
            get
            {
                var selectedName = SetLabel;
                switch (SelectedPropertyIndex)
                {
                    case 1:
                        selectedName = IdLabel;
                        break;
                    case > 1 when SelectedPropertyIndex < PropertyOptions.Count:
                        selectedName = PropertyPaths[SelectedPropertyIndex];
                        break;
                }

                return selectedName;
            }
        }

        [UsedImplicitly]
        public int SelectedPropertyIndex
        {
            get => _selectedPropertyIndex;
            set
            {
                _selectedPropertyIndex = value;
                if (_selectedPropertyIndex < 0)
                    _selectedPropertyIndex = PropertyOptions.Count - 1;
                if (_selectedPropertyIndex >= PropertyOptions.Count)
                    _selectedPropertyIndex = 0;
                foreach (var propertySelector in propertySelectors)
                    propertySelector.value = _selectedPropertyIndex;
                ResetPropertyValueText();
            }
        }

        private int _selectedPropertyIndex;
        private UnityCard _propertyListCard;

        public bool CanPreviewOnHover => alwaysShowHoverInViewer || Menu.Settings.PreviewOnMouseOver;

        public CardModel PreviewCardModel
        {
            get => _previewCardModel;
            set
            {
                ClearPreviewSource();
                _previewCardModel = value;
                _previewImage = value != null ? value.GetComponent<Image>() : null;
                ShowPreview(value != null ? value.Value : null);
            }
        }

        public CardStack PreviewCardStack
        {
            get => _previewCardStack;
            set
            {
                ClearPreviewSource();
                var card = value != null ? value.FaceupTopCard : null;
                if (card != null)
                {
                    _previewCardStack = value;
                    _previewImage = value.TopCardImage;
                }
                ShowPreview(card);
            }
        }

        private void ClearPreviewSource()
        {
            _previewCard?.UnregisterDisplay(this);
            _previewCard = null;
            _previewCardModel = null;
            _previewCardStack = null;
            _previewImage = null;
        }

        private void ShowPreview(UnityCard card)
        {
            HidePreviewPresentation();

            if (card == null)
                return;

            UpdateHoverOverlay();
            _previewCard = card;
            card.RegisterDisplay(this);
            preview.alpha = 1;
            foreach (var previewName in previewNameText)
                GameContentText.Set(previewName, card.Game, display => display.CardName(card));
            foreach (var previewId in previewIdText)
                LocalizedUiText.SetLiteral(previewId, card.Id);
        }

        private bool HasPreviewSource => _previewCardModel != null || _previewCardStack != null;

        private bool IsPreviewSourceShowable
        {
            get
            {
                if (_previewCardModel != null)
                    return _previewCardModel.isActiveAndEnabled && !_previewCardModel.IsFacedown;
                return _previewCardStack != null && _previewCardStack.isActiveAndEnabled
                                                 && _previewCardStack.FaceupTopCard != null;
            }
        }

        private CardModel _previewCardModel;
        private CardStack _previewCardStack;
        private UnityCard _previewCard;
        private Image _previewImage;
        private CardHoverPreview _hoverPreview;

        public CardModel SelectedCardModel
        {
            get => _selectedCardModel;
            set
            {
                PreviewCardModel = null;

                if (_selectedCardModel != null)
                {
                    _selectedCardModel.HighlightMode = HighlightMode.Off;
                    _selectedCardModel.Value.UnregisterDisplay(this);
                }

                _selectedCardModel = value;

                if (_selectedCardModel != null)
                    _selectedCardModel.Value.RegisterDisplay(this);
                else if (!EventSystem.current.alreadySelecting)
                    EventSystem.current.SetSelectedGameObject(null);

                IsVisible = _selectedCardModel != null;
                ZoomTime = 0;

                ResetTexts();
            }
        }

        private CardModel _selectedCardModel;

        public bool Zoom
        {
            get => zoomPanel.gameObject.activeSelf;
            set
            {
                if (ZoomTime > 0.5f || value)
                    zoomPanel.gameObject.SetActive(value);
            }
        }

        public float ZoomTime { get; private set; }

        public bool IsActionable { get; set; }

        public bool IsVisible
        {
            get => _isVisible;
            set
            {
                _isVisible = value;
                if (!_isVisible && zoomPanel != null)
                    zoomPanel.gameObject.SetActive(false);
                if (SelectedCardModel != null)
                    SelectedCardModel.HighlightMode = _isVisible ? HighlightMode.Selected : HighlightMode.Off;
                Redisplay();
            }
        }

        private bool _isVisible;
        public bool WasVisible { get; private set; }

        private bool IsBlocked => !(IsVisible || Zoom) || SelectedCardModel == null ||
                                  CardGameManager.Instance.ModalCanvas != null;

        private InputAction _pageAction;

        private Vector2 _cardActionPanelPosition;

        protected void OnEnable()
        {
            GameContentPresentation.Changed += RefreshPropertyLabels;
            CardGameManager.Instance.OnSceneActions.Add(ResetInfo);

            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
            InputSystem.actions.FindAction(Tags.ViewerZoom).performed += InputZoom;
            InputSystem.actions.FindAction(Tags.ViewerLess).performed += InputLess;
            InputSystem.actions.FindAction(Tags.ViewerMore).performed += InputMore;
            InputSystem.actions.FindAction(Tags.ViewerSelectPrevious).performed += InputSelectPrevious;
            InputSystem.actions.FindAction(Tags.ViewerSelectNext).performed += InputSelectNext;
            RefreshPropertyLabels(null);
        }

        protected void Start()
        {
            _pageAction = InputSystem.actions.FindAction(Tags.PlayerPage);
            ResetInfo();
        }

        protected void Update()
        {
            if (Zoom)
                ZoomTime += Time.deltaTime;
            else
                ZoomTime = 0;
            WasVisible = IsVisible;

            if (_selectedCardModel == null && IsVisible)
                IsVisible = false;

            if (IsBlocked)
                return;

            if (Mode != CardViewerMode.Minimal && SelectedCardModel.IsFacedown)
                Mode = CardViewerMode.Minimal;
            expandButton.interactable = !SelectedCardModel.IsFacedown;
            if (imageButton.gameObject.activeSelf == SelectedCardModel.IsFacedown)
                imageButton.gameObject.SetActive(!SelectedCardModel.IsFacedown);
            nameTexts[0].color = SelectedCardModel.IsFacedown ? Color.clear : Color.white;

            if (EventSystem.current.currentSelectedGameObject == null && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject);

            var pageVector = _pageAction?.ReadValue<Vector2>() ?? Vector2.zero;
            if (Mode == CardViewerMode.Maximal)
            {
                if (Mathf.Abs(pageVector.y) > PageAxisPressDeadZone)
                {
                    maximalScrollRect.verticalNormalizedPosition = pageVector.y < 0
                        ? Mathf.Clamp01(maximalScrollRect.verticalNormalizedPosition - 0.1f)
                        : Mathf.Clamp01(maximalScrollRect.verticalNormalizedPosition + 0.1f);
                }
            }
            else if (SelectedCardModel != null && !SelectedCardModel.IsStatic && PlayController.Instance != null)
            {
                var parentCardZone = SelectedCardModel.ParentCardZone;
                if (parentCardZone == null)
                    return;

                var pagePressed = _pageAction?.WasPressedThisFrame() ?? false;
                switch (parentCardZone.Type)
                {
                    case CardZoneType.Vertical:
                        if (pagePressed && Mathf.Abs(pageVector.y) > PageAxisPressDeadZone)
                        {
                            switch (pageVector.y)
                            {
                                case > 0:
                                    SelectedCardModel.transform.SetSiblingIndex(Mathf.Min(
                                        SelectedCardModel.transform.GetSiblingIndex() + 1,
                                        SelectedCardModel.transform.parent.childCount - 1));
                                    break;
                                case < 0:
                                    SelectedCardModel.transform.SetSiblingIndex(
                                        Mathf.Max(SelectedCardModel.transform.GetSiblingIndex() - 1, 0));
                                    break;
                            }
                        }

                        break;
                    case CardZoneType.Horizontal:
                        if (pagePressed && Mathf.Abs(pageVector.x) > PageAxisPressDeadZone)
                        {
                            switch (pageVector.x)
                            {
                                case > 0:
                                    SelectedCardModel.transform.SetSiblingIndex(Mathf.Min(
                                        SelectedCardModel.transform.GetSiblingIndex() + 1,
                                        SelectedCardModel.transform.parent.childCount - 1));
                                    break;
                                case < 0:
                                    SelectedCardModel.transform.SetSiblingIndex(
                                        Mathf.Max(SelectedCardModel.transform.GetSiblingIndex() - 1, 0));
                                    break;
                            }
                        }

                        break;
                    default:
                    case CardZoneType.Area:
                        if (pageVector != Vector2.zero)
                        {
                            var delta = PlayController.PlayableMoveSpeed * Time.deltaTime;
                            SelectedCardModel.Position += pageVector * delta;
                        }

                        break;
                }
            }
        }

        private void InputSubmit(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!Zoom && Mode == CardViewerMode.Maximal)
                Mode = CardViewerMode.Expanded;
            else
                SelectedCardModel.DefaultAction?.Invoke(SelectedCardModel);
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!Zoom && Mode == CardViewerMode.Maximal)
                Mode = CardViewerMode.Expanded;
            SelectedCardModel = null;
        }

        private void ResetInfo()
        {
            foreach (var cardAspectRatioFitter in cardAspectRatioFitters)
                cardAspectRatioFitter.aspectRatio = CardGameManager.Current.CardAspectRatio;
            foreach (var text in uniqueIdTexts)
                text.transform.parent.parent.gameObject.SetActive(!CardGameManager.Current.CardNameIsUnique);

            PropertyOptions.Clear();
            PropertyOptions.Add(new Dropdown.OptionData() { text = SetLabel });
            PropertyOptions.Add(new Dropdown.OptionData() { text = IdLabel });
            PropertyPaths.Clear();
            PropertyLabels.Clear();
            PropertyPaths.Add(SetLabel);
            PropertyPaths.Add(IdLabel);
            PropertyLabels.Add(SetLabel);
            PropertyLabels.Add(IdLabel);
            foreach (var propertyDef in CardGameManager.Current.CardProperties)
                AddProperty(propertyDef);
            RefreshPropertyLabels(null);

            foreach (var propertySelector in propertySelectors)
            {
                propertySelector.options = PropertyOptions;
                propertySelector.GetComponent<LocalizedDropdown>()?.RefreshBindings();
                propertySelector.value = PrimaryPropertyIndex;
                propertySelector.onValueChanged.Invoke(propertySelector.value);
            }

            if (SelectedCardModel == null)
                SetImageSprite(null);
        }

        private void AddProperty(PropertyDef propertyDef, string parentPrefix = "")
        {
            if (propertyDef == null || parentPrefix == null)
            {
                Debug.LogWarning("AddProperty::NullProperty");
                return;
            }

            if (propertyDef.Type is PropertyType.Object or PropertyType.ObjectList)
            {
                foreach (var childProperty in propertyDef.Properties)
                    AddProperty(childProperty, parentPrefix + propertyDef.Name + PropertyDef.ObjectDelimiter);
            }
            else
            {
                var displayName = !string.IsNullOrEmpty(propertyDef.Display) ? propertyDef.Display : propertyDef.Name;
                PropertyOptions.Add(new Dropdown.OptionData() { text = displayName });
                PropertyPaths.Add(parentPrefix + propertyDef.Name);
                PropertyLabels.Add(displayName);
            }
        }

        private void RefreshPropertyLabels(UnityCardGame changedGame)
        {
            var game = CardGameManager.Current;
            if (game == null || (changedGame != null && changedGame != game) || PropertyPaths.Count < 2)
                return;
            var display = GameContentPresentation.Context(game);
            for (var index = 2; index < PropertyPaths.Count; index++)
                PropertyOptions[index].text = display.PropertyLabel(PropertyPaths[index], PropertyLabels[index]);
            foreach (var selector in propertySelectors.Where(selector => selector != null))
                selector.RefreshShownValue();
        }

        private void InputSelectPrevious(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (CanSelectCards)
                SelectPreviousCard();
            else
                DecrementProperty();
        }

        [UsedImplicitly]
        public void SelectPreviousCard()
        {
            previousButton.onClick.Invoke();
        }

        [UsedImplicitly]
        public void DecrementProperty()
        {
            SelectedPropertyIndex--;
        }

        private void InputSelectNext(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (CanSelectCards)
                SelectNextCard();
            else
                IncrementProperty();
        }

        [UsedImplicitly]
        public void SelectNextCard()
        {
            nextButton.onClick.Invoke();
        }

        [UsedImplicitly]
        public void IncrementProperty()
        {
            SelectedPropertyIndex++;
        }

        // The preview and zoom show the card image as it is, without rotating it to the game's card orientation
        private UnityCard _imageCard;
        public void SetImageCard(UnityCard card)
        {
            _imageCard = card;
            SetImageSprite(card?.ImageSprite);
        }

        public bool UsesOrientedImage => false;

        public void SetImageSprite(Sprite imageSprite)
        {
            foreach (var cardImage in cardImages.Where(cardImage => cardImage != null))
                if (_imageCard != null)
                    GameContentImage.Set(cardImage, _imageCard.Game,
                        imageSprite != null ? imageSprite : CardGameManager.Current.CardBackImageSprite,
                        false, "cardImages", _imageCard.Id);
                else
                    GameContentImage.Set(cardImage, CardGameManager.Current, CardGameManager.Current.CardBackImageSprite,
                        false, "cardBackImageUrl");
            ResetTexts();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            EventSystem.current.SetSelectedGameObject(gameObject, eventData);
        }

        public void OnSelect(BaseEventData eventData)
        {
            if (!Zoom)
                IsVisible = true;
        }

        public void OnDeselect(BaseEventData eventData)
        {
            if (!Zoom)
                IsVisible = false;
        }

        private void InputZoom(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (SelectedCardModel != null && imageButton.gameObject.activeSelf)
                Zoom = !Zoom;
        }

        public void ZoomOn(CardModel cardModel)
        {
            var isVisible = IsVisible;
            if (!EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject);
            SelectedCardModel = cardModel;
            IsVisible = isVisible;
            Zoom = true;
        }

        private void InputLess(InputAction.CallbackContext callbackContext)
        {
            // Gamepad does not have enough buttons for all card actions, so prefer rotation over less/more
            var block = callbackContext.control.device is Gamepad && SelectedCardModel != null &&
                        SelectedCardModel.ParentCardZone != null && SelectedCardModel.ParentCardZone.AllowsRotation;
            if (IsBlocked || block)
                return;

            if (propertyListText != null)
            {
                ScrollPropertyList(PropertyListScrollStep);
                return;
            }

            Mode = Mode switch
            {
                CardViewerMode.Maximal => CardViewerMode.Expanded,
                CardViewerMode.Expanded => CardViewerMode.Minimal,
                _ => Mode
            };
        }

        private void InputMore(InputAction.CallbackContext callbackContext)
        {
            // Gamepad does not have enough buttons for all card actions, so prefer rotation over less/more
            var block = callbackContext.control.device is Gamepad && SelectedCardModel != null &&
                        SelectedCardModel.ParentCardZone != null && SelectedCardModel.ParentCardZone.AllowsRotation;
            if (IsBlocked || block)
                return;

            if (propertyListText != null)
            {
                ScrollPropertyList(-PropertyListScrollStep);
                return;
            }

            Mode = Mode switch
            {
                CardViewerMode.Minimal => CardViewerMode.Expanded,
                CardViewerMode.Expanded => CardViewerMode.Maximal,
                _ => Mode
            };
        }

        private void ScrollPropertyList(float viewports)
        {
            var scrollRect = propertyListText.GetComponentInParent<ScrollRect>(true);
            if (scrollRect == null)
                return;

            var viewportHeight = scrollRect.viewport.rect.height;
            var hiddenHeight = scrollRect.content.rect.height - viewportHeight;
            if (hiddenHeight <= 0)
                return;

            scrollRect.StopMovement();
            scrollRect.verticalNormalizedPosition =
                Mathf.Clamp01(scrollRect.verticalNormalizedPosition + viewports * viewportHeight / hiddenHeight);
        }

        [UsedImplicitly]
        public void SetMode(int mode)
        {
            Mode = (CardViewerMode)mode;
        }

        private void Redisplay()
        {
            HidePreview();

            minimal.alpha = IsVisible && Mode == CardViewerMode.Minimal ? 1 : 0;
            minimal.interactable = IsVisible && Mode == CardViewerMode.Minimal;
            minimal.blocksRaycasts = IsVisible && Mode == CardViewerMode.Minimal;

            expanded.alpha = IsVisible && Mode == CardViewerMode.Expanded ? 1 : 0;
            expanded.interactable = IsVisible && Mode == CardViewerMode.Expanded;
            expanded.blocksRaycasts = IsVisible && Mode == CardViewerMode.Expanded;

            if (cardActionPanel.gameObject.activeSelf)
            {
                if (IsVisible && IsActionable && PlaySettings.ShowActionsMenu)
                    cardActionPanel.Show();
                else
                    cardActionPanel.Hide();
            }

            if (maximal == null)
                return;

            maximal.alpha = IsVisible && Mode == CardViewerMode.Maximal ? 1 : 0;
            maximal.interactable = IsVisible && Mode == CardViewerMode.Maximal;
            maximal.blocksRaycasts = IsVisible && Mode == CardViewerMode.Maximal;
        }

        private void ResetTexts()
        {
            if (SelectedCardModel == null || !IsVisible)
            {
                foreach (var nameText in nameTexts)
                    LocalizedUiText.SetLiteral(nameText, string.Empty);
                foreach (var uniqueIdText in uniqueIdTexts)
                    LocalizedUiText.SetLiteral(uniqueIdText, string.Empty);
                LocalizedUiText.SetLiteral(idText, string.Empty);
                LocalizedUiText.SetLiteral(setText, string.Empty);
                LocalizedUiText.SetLiteral(propertyListText, string.Empty);
                _propertyListCard = null;
                ResetPropertyValueText();
                return;
            }

            foreach (var nameText in nameTexts)
                GameContentText.Set(nameText, SelectedCardModel.Value.Game, display => display.CardName(SelectedCardModel.Value));
            foreach (var uniqueIdText in uniqueIdTexts)
                LocalizedUiText.SetLiteral(uniqueIdText, SelectedCardModel.Id);
            var card = SelectedCardModel.Value;
            GameContentText.Set(idText, card.Game, _ => IdLine(card));
            GameContentText.Set(setText, card.Game, display => SetLine(display, card));
            if (maximal != null)
                ResetMaximalPropertyTexts();
            ResetPropertyListText();
            ResetPropertyValueText();
        }

        private void ResetMaximalPropertyTexts()
        {
            foreach (var propertyText in PropertyTexts)
                Destroy(propertyText.gameObject);
            PropertyTexts.Clear();
            for (var i = 2; i < PropertyOptions.Count; i++)
            {
                var newPropertyText = Instantiate(propertyTextTemplate.gameObject, maximalScrollRect.content)
                    .GetComponent<Text>();
                newPropertyText.gameObject.SetActive(true);
                var path = PropertyPaths[i];
                var label = PropertyLabels[i];
                var card = SelectedCardModel.Value;
                GameContentText.Set(newPropertyText, card.Game, display => PropertyLine(display, card, path, label));
                PropertyTexts.Add(newPropertyText);
            }

            maximalScrollRect.verticalNormalizedPosition = 1;
        }

        private static string IdLine(UnityCard card)
        {
            var message = UiMessage.With("cards.id", IdLabel + Delimiter + card.Id, ("cardId", card.Id));
            return FormatLine(CgsLocalization.Text(message), card.Id);
        }

        private static string SetLine(LocalizationContext display, UnityCard card)
        {
            var setName = card.Game.Sets.TryGetValue(card.SetCode, out var set)
                ? GameContentPresentation.SetDescription(display, set)
                : card.SetCode;
            var message = UiMessage.With("cards.set", SetLabel + Delimiter + setName, ("setName", setName));
            return FormatLine(CgsLocalization.Text(message), setName);
        }

        private static string PropertyLine(LocalizationContext display, UnityCard card, string path, string label)
        {
            var value = display.PropertyValue(card, path);
            return FormatLine(display.PropertyLabel(path, label) + Delimiter + value, value);
        }

        // Every language puts the value last, but the delimiter before it differs, so what precedes the value is the label
        private static string FormatLine(string line, string value)
        {
            value ??= string.Empty;
            if (!line.EndsWith(value, System.StringComparison.Ordinal))
                return SafeMarkup(line);
            var prefix = line[..^value.Length];
            var label = prefix.TrimEnd();
            return LabelStart + SafeMarkup(label) + LabelEnd + prefix[label.Length..] + SafeMarkup(value);
        }

        // One unbalanced tag makes Unity show every tag in the text as is, so show the tags of such card data literally
        private static string SafeMarkup(string text)
        {
            var openTags = new Stack<string>();
            foreach (var groups in MarkupTag.Matches(text).Select(tag => tag.Groups))
            {
                var name = groups[2].Value.ToLowerInvariant();
                if (groups[1].Length == 0)
                    openTags.Push(name);
                else if (openTags.Count == 0 || openTags.Pop() != name)
                    return ShowTags(text);
            }

            return openTags.Count == 0 ? text : ShowTags(text);
        }

        // An empty tag pair after the bracket is invisible, but keeps Unity from reading the rest as a tag
        private static string ShowTags(string text) => MarkupTag.Replace(text, tag => "<<b></b>" + tag.Value[1..]);

        private void ResetPropertyListText()
        {
            if (propertyListText == null)
                return;

            var card = SelectedCardModel.Value;
            GameContentText.Set(propertyListText, card.Game, display =>
            {
                var lines = new List<string>
                {
                    SetLine(display, card),
                    IdLine(card)
                };
                for (var i = 2; i < PropertyPaths.Count; i++)
                    lines.Add(PropertyLine(display, card, PropertyPaths[i], PropertyLabels[i]));
                return string.Join("\n", lines);
            });

            if (_propertyListCard == card)
                return;
            _propertyListCard = card;
            var scrollRect = propertyListText.GetComponentInParent<ScrollRect>(true);
            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1;
        }

        private void ResetPropertyValueText()
        {
            if (SelectedCardModel == null || !IsVisible)
            {
                foreach (var propertyValueText in propertyValueTexts)
                    LocalizedUiText.SetLiteral(propertyValueText, string.Empty);
                return;
            }

            var card = SelectedCardModel.Value;
            var propertyIndex = SelectedPropertyIndex;
            var path = SelectedPropertyName;
            foreach (var propertyValueText in propertyValueTexts)
                GameContentText.Set(propertyValueText, card.Game, display =>
                {
                    if (propertyIndex > 1)
                        return display.PropertyValue(card, path);
                    if (propertyIndex == 1)
                        return card.Id;
                    return card.Game.Sets.TryGetValue(card.SetCode, out var set) ? GameContentPresentation.SetDescription(display, set) : string.Empty;
                });
        }

        public void HidePreview()
        {
            PreviewCardModel = null;
        }

        private void HidePreviewPresentation()
        {
            preview.alpha = 0;
            _hoverPreview?.Hide();
        }

        protected void LateUpdate()
        {
            if (!IsPreviewSourceShowable || IsVisible || Zoom || CgsNetPlayable.IsAnyDragging)
            {
                if (HasPreviewSource || _previewCard != null || preview.alpha > 0)
                    HidePreview();
                return;
            }

            if (_previewCardStack != null && _previewCardStack.FaceupTopCard != _previewCard)
                PreviewCardStack = _previewCardStack;

            if (!CanPreviewOnHover
                || (PlayableViewer.Instance != null && PlayableViewer.Instance.IsVisible)
                || CardGameManager.Instance.ModalCanvas != null)
            {
                HidePreviewPresentation();
                return;
            }

            preview.alpha = 1;
            UpdateHoverOverlay();
        }

        private void UpdateHoverOverlay()
        {
            if (!Menu.Settings.PreviewOnMouseOver)
            {
                _hoverPreview?.Hide();
                return;
            }

            _hoverPreview ??= new CardHoverPreview((RectTransform)transform);
            _hoverPreview.Show(_previewImage);
        }

        protected void OnDisable()
        {
            GameContentPresentation.Changed -= RefreshPropertyLabels;
            HidePreview();
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
            InputSystem.actions.FindAction(Tags.ViewerZoom).performed -= InputZoom;
            InputSystem.actions.FindAction(Tags.ViewerSelectPrevious).performed -= InputSelectPrevious;
            InputSystem.actions.FindAction(Tags.ViewerSelectNext).performed -= InputSelectNext;
            InputSystem.actions.FindAction(Tags.ViewerLess).performed -= InputLess;
            InputSystem.actions.FindAction(Tags.ViewerMore).performed -= InputMore;
        }
    }
}
