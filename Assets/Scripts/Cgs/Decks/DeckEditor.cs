/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Cards;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Decks
{
    [RequireComponent(typeof(Canvas))]
    [NoAutoStaticsCleanup]
    public class DeckEditor : MonoBehaviour, ICardDropHandler
    {
        public const string NewDeckPrompt = "Clear the editor and start a new Untitled deck?";
        public const string SaveChangesPrompt = "You have unsaved changes. Would you like to save?";
        public const string ChangeIndicator = "*";

        public const float CardPrefabHeight = 350f;
        public const float CardPrefabWidth = 250f;
        public const float CardZonePrefabSpacing = -225f;
        public const float VerticalLayoutContentWidthDelta = -25f;
        public const int HorizontalLayoutContentBottomPadding = 85;

        [FormerlySerializedAs("cardZonePrefab")]
        [SerializeField] GameObject cardZoneVerticalPrefab;

        [SerializeField] GameObject cardZoneHorizontalPrefab;
        [SerializeField] GameObject cardModelPrefab;
        [SerializeField] GameObject deckLoadMenuPrefab;
        [SerializeField] GameObject deckSaveMenuPrefab;
        [SerializeField] RectTransform layoutContent;
        [SerializeField] List<CardDropArea> dropZones;
        [SerializeField] ScrollRect scrollRect;

        // top/bottom edge areas that scroll the deck while dragging a card, for the vertical scrollbar layout
        [SerializeField] List<GameObject> verticalScrollAreas;

        // left/right edge areas that scroll the deck while dragging a card, for the horizontal scrollbar layout
        [SerializeField] List<GameObject> horizontalScrollAreas;

        [SerializeField] Text nameText;
        [SerializeField] Text countText;
        [SerializeField] SearchResults searchResults;

        public SearchResults SearchResults => searchResults;

        private static readonly Dictionary<int, int> ResolutionIndexToCardsPerColumn = new()
        {
            { 0, 4 }, { 1, 6 }, { 2, 8 }, { 3, 10 }
        };

        private static readonly Dictionary<int, int> ResolutionIndexToCardsPerRow = new()
        {
            { 0, 4 }, { 1, 8 }, { 2, 12 }, { 3, 16 }
        };

        public static int CardsPerZoneVertical =>
            Mathf.FloorToInt(CardPrefabHeight / (CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.Y) *
                             ResolutionIndexToCardsPerColumn[ResolutionManager.ResolutionIndex]);

        public static int CardsPerZoneHorizontal =>
            Mathf.FloorToInt(CardPrefabWidth / (CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.X) *
                             ResolutionIndexToCardsPerRow[ResolutionManager.ResolutionIndex]);

        private static float CardZoneWidth => CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.X + 30;

        private static float CardZoneHeight => CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.Y + 20;

        public List<CardModel> CardModels
        {
            get
            {
                var cardModels = new List<CardModel>();
                foreach (var cardZone in CardZones)
                    cardModels.AddRange(cardZone.GetComponentsInChildren<CardModel>());
                return cardModels;
            }
        }

        private List<CardZone> CardZones { get; } = new();

        private DeckLoadMenu DeckLoader =>
            _deckLoader ??= Instantiate(deckLoadMenuPrefab).GetOrAddComponent<DeckLoadMenu>();

        private DeckLoadMenu _deckLoader;

        private DeckSaveMenu DeckSaver =>
            _deckSaver ??= Instantiate(deckSaveMenuPrefab).GetOrAddComponent<DeckSaveMenu>();

        private DeckSaveMenu _deckSaver;

        private UnityDeck CurrentDeck
        {
            get
            {
                var deck = new UnityDeck(CardGameManager.Current, SavedDeck?.Name ?? Deck.DefaultName,
                    CardGameManager.Current.DeckFileType);
                foreach (var cardModel in CardZones.SelectMany(zone => zone.GetComponentsInChildren<CardModel>()))
                    deck.Add(cardModel.Value);
                return deck;
            }
        }

        private Deck SavedDeck { get; set; }

        private bool HasChanged
        {
            get
            {
                Deck currentDeck = CurrentDeck;
                if (currentDeck.Cards.Count < 1)
                    return false;
                return !currentDeck.Equals(SavedDeck);
            }
        }

        private bool IsBlocked => CardViewer.Instance.IsVisible || CardViewer.Instance.Zoom ||
                                  CardGameManager.Instance.ModalCanvas != null || searchResults.InputField.isFocused;

        // false: horizontal card zones with a vertical scrollbar; true: vertical card zones with a horizontal scrollbar
        public bool IsHorizontalLayout { get; private set; }

        protected void OnEnable()
        {
            // CardViewer is already in the scene
            searchResults.DoubleClickAction = AddCardModel;
            CardGameManager.Instance.OnSceneActions.Add(Reset);

            InputSystem.actions.FindAction(Tags.DecksNew).performed += InputNew;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed += InputLoad;
            InputSystem.actions.FindAction(Tags.DecksSave).performed += InputSave;
            InputSystem.actions.FindAction(Tags.DecksPivot).performed += InputPivot;
            InputSystem.actions.FindAction(Tags.CardsSort).performed += InputPivot;
            InputSystem.actions.FindAction(Tags.CardsFilter).performed += InputFilter;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed += InputFocus;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        protected IEnumerator Start()
        {
            CardGameManager.Instance.CardCanvases.Add(GetComponent<Canvas>());
            dropZones.ForEach(dropZone => dropZone.DropHandler = this);

            // A deck needs the game's cards, and the screen clears its cards when they fill in, so offer saved decks
            // only once the cards have loaded; until then, the player sees their loading progress
            CardGameManager.Instance.RequireContentForScene();
            yield return CardGameManager.WaitForCurrentContent();

            if (CardGameManager.Current.HasLoaded &&
                Directory.Exists(CardGameManager.Current.DecksDirectoryPath) &&
                Directory.GetFiles(CardGameManager.Current.DecksDirectoryPath).Length > 0)
                ShowDeckLoadMenu();
        }

        protected void Reset()
        {
            ClearCards();
            Consolidate();
        }

        private void ClearCards()
        {
            foreach (var cardZone in CardZones)
                cardZone.transform.DestroyAllChildren();
            scrollRect.horizontalNormalizedPosition = 0;
            scrollRect.verticalNormalizedPosition = 1;

            CardViewer.Instance.IsVisible = false;
            SavedDeck = null;
            UpdateDeckStats();
        }

        private void Consolidate()
        {
            if (IsHorizontalLayout)
                ConsolidateVertical();
            else
                ConsolidateHorizontal();
        }

        private void ConsolidateVertical()
        {
            var cardTransforms = new List<Transform>();
            var seen = new HashSet<Transform>();
            foreach (var cardZoneTransform in CardZones.Select(cardZone => cardZone.transform))
            {
                for (var i = 0; i < cardZoneTransform.childCount; i++)
                {
                    var current = cardZoneTransform.GetChild(i);
                    if (seen.Contains(current))
                        continue;
                    cardTransforms.Add(current);
                    var cardModel = current.GetComponent<CardModel>();
                    if (cardModel != null && cardModel.PlaceHolder != null)
                        seen.Add(cardModel.PlaceHolder);
                    seen.Add(current);
                }
            }

            for (var i = 0; i < cardTransforms.Count; i++)
            {
                var cardTransform = cardTransforms[i];
                if (i / CardsPerZoneVertical >= CardZones.Count)
                    AddCardZoneVertical();
                var cardZoneTransform = CardZones[i / CardsPerZoneVertical].transform;
                if (cardTransform.parent != cardZoneTransform)
                    cardTransform.SetParent(cardZoneTransform);
                var cardZoneIndex = i % CardsPerZoneVertical;
                if (cardTransform.GetSiblingIndex() != cardZoneIndex)
                    cardTransform.SetSiblingIndex(cardZoneIndex);
            }

            for (var i = CardZones.Count - 1; i > 0; i--)
            {
                if (CardZones[i].transform.childCount != 0)
                    break;
                var cardZoneGameObject = CardZones[i].gameObject;
                CardZones.RemoveAt(i);
                Destroy(cardZoneGameObject);
            }

            if (CardZones.Count * CardsPerZoneVertical == cardTransforms.Count)
                AddCardZoneVertical();

            ResizeVertical();
        }

        private void ConsolidateHorizontal()
        {
            var cardTransforms = new List<Transform>();
            var seen = new HashSet<Transform>();
            foreach (var cardZoneTransform in CardZones.Select(cardZone => cardZone.transform))
            {
                for (var i = 0; i < cardZoneTransform.childCount; i++)
                {
                    var current = cardZoneTransform.GetChild(i);
                    if (seen.Contains(current))
                        continue;
                    cardTransforms.Add(current);
                    var cardModel = current.GetComponent<CardModel>();
                    if (cardModel != null && cardModel.PlaceHolder != null)
                        seen.Add(cardModel.PlaceHolder);
                    seen.Add(current);
                }
            }

            for (var i = 0; i < cardTransforms.Count; i++)
            {
                var cardTransform = cardTransforms[i];
                if (i / CardsPerZoneHorizontal >= CardZones.Count)
                    AddCardZoneHorizontal();
                var cardZoneTransform = CardZones[i / CardsPerZoneHorizontal].transform;
                if (cardTransform.parent != cardZoneTransform)
                    cardTransform.SetParent(cardZoneTransform);
                var cardZoneIndex = i % CardsPerZoneHorizontal;
                if (cardTransform.GetSiblingIndex() != cardZoneIndex)
                    cardTransform.SetSiblingIndex(cardZoneIndex);
            }

            for (var i = CardZones.Count - 1; i > 0; i--)
            {
                if (CardZones[i].transform.childCount != 0)
                    break;
                var cardZoneGameObject = CardZones[i].gameObject;
                CardZones.RemoveAt(i);
                Destroy(cardZoneGameObject);
            }

            if (CardZones.Count * CardsPerZoneHorizontal == cardTransforms.Count)
                AddCardZoneHorizontal();

            ResizeHorizontal();
        }

        private void AddCardZoneVertical()
        {
            var cardZone = Instantiate(cardZoneVerticalPrefab, layoutContent).GetOrAddComponent<CardZone>();
            var rectTransform = (RectTransform)cardZone.transform;
            rectTransform.sizeDelta = new Vector2(CardZoneWidth, rectTransform.sizeDelta.y);
            cardZone.Type = CardZoneType.Vertical;
            cardZone.ScrollRectContainer = scrollRect;
            cardZone.DoesImmediatelyRelease = true;
            cardZone.OnLayout = ConsolidateVertical;
            cardZone.OnAddCardActions.Add(OnAddCardModel);
            cardZone.OnRemoveCardActions.Add(OnRemoveCardModel);
            CardZones.Add(cardZone);
            cardZone.GetComponent<VerticalLayoutGroup>().spacing =
                CardZonePrefabSpacing *
                (CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.Y / CardPrefabHeight);
        }

        private void AddCardZoneHorizontal()
        {
            var cardZone = Instantiate(cardZoneHorizontalPrefab, layoutContent).GetOrAddComponent<CardZone>();
            var rectTransform = (RectTransform)cardZone.transform;
            rectTransform.sizeDelta = new Vector2(layoutContent.sizeDelta.x, CardZoneHeight);
            cardZone.Type = CardZoneType.Horizontal;
            cardZone.ScrollRectContainer = scrollRect;
            cardZone.DoesImmediatelyRelease = true;
            cardZone.OnLayout = ConsolidateHorizontal;
            cardZone.OnAddCardActions.Add(OnAddCardModel);
            cardZone.OnRemoveCardActions.Add(OnRemoveCardModel);
            CardZones.Add(cardZone);
            cardZone.GetComponent<HorizontalLayoutGroup>().spacing =
                CardZonePrefabSpacing *
                (CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.X / CardPrefabWidth);
        }

        private void ResizeVertical()
        {
            var size = layoutContent.sizeDelta;
            var width = CardZoneWidth * CardZones.Count;
            if (Math.Abs(width - size.x) > 0.1f)
                layoutContent.sizeDelta = new Vector2(width, layoutContent.sizeDelta.y);
        }

        private void ResizeHorizontal()
        {
            var size = layoutContent.sizeDelta;
            var height = CardZoneHeight * CardZones.Count;
            if (Math.Abs(height - size.y) > 0.1f)
                layoutContent.sizeDelta = new Vector2(layoutContent.sizeDelta.x, height);
        }

        public void OnDrop(CardModel cardModel)
        {
            AddCardModel(cardModel);
        }

        private void AddCardModel(CardModel cardModel)
        {
            if (cardModel == null)
                return;

            EventSystem.current.SetSelectedGameObject(null, cardModel.CurrentPointerEventData);

            AddCard(cardModel.Value);
        }

        private void AddCard(UnityCard card)
        {
            if (card == null || CardZones.Count <= 0)
                return;

            var cardZone = CardZones[^1];
            var cardModel = Instantiate(cardModelPrefab, cardZone.transform).GetOrAddComponent<CardModel>();
            cardModel.Value = card;

            OnAddCardModel(cardZone, cardModel);
        }

        private void OnAddCardModel(CardZone cardZone, CardModel cardModel)
        {
            if (cardZone == null || cardModel == null)
                return;

            cardModel.SecondaryDragAction = cardModel.UpdateParentCardZoneScrollRect;
            cardModel.DefaultAction = DestroyCardModel;

            Consolidate();
            UpdateDeckStats();
        }

        private void OnRemoveCardModel(CardZone cardZone, CardModel cardModel)
        {
            Consolidate();
            UpdateDeckStats();
        }

        private void DestroyCardModel(CardModel cardModel)
        {
            if (cardModel == null)
                return;

            cardModel.transform.SetParent(null);
            Destroy(cardModel.gameObject);
            CardViewer.Instance.IsVisible = false;

            Consolidate();
            UpdateDeckStats();
        }

        public void FocusScrollRectOn(CardModel cardModel)
        {
            if (cardModel == null || cardModel.ParentCardZone == null)
                return;

            var cardZoneIndex = CardZones.IndexOf(cardModel.ParentCardZone);
            if (cardZoneIndex < 0 || cardZoneIndex >= CardZones.Count)
                return;

            if (IsHorizontalLayout)
                scrollRect.horizontalNormalizedPosition = CardZones.Count > 1
                    ? cardZoneIndex / (CardZones.Count - 1f)
                    : 0f;
            else
                scrollRect.verticalNormalizedPosition = CardZones.Count > 1
                    ? 1 - cardZoneIndex / (CardZones.Count - 1f)
                    : 1f;
        }

        private void InputNew(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            PromptForClear();
        }

        [UsedImplicitly]
        public void PromptForClear()
        {
            CardGameManager.Instance.Messenger.Prompt(new UiMessage("decks.new", NewDeckPrompt), Clear);
        }

        [UsedImplicitly]
        public void Clear()
        {
            Reset();
        }

        [UsedImplicitly]
        public string UpdateDeckName(string newName)
        {
            newName ??= string.Empty;
            newName = UnityFileMethods.GetSafeFileName(newName);
            if (SavedDeck is UnityDeck authored && newName != authored.Name)
                authored.ClearAuthoredName();
            Cgs.Localization.LocalizedUiText.SetLiteral(nameText, newName + (HasChanged ? ChangeIndicator : string.Empty));
            return newName;
        }

        [UsedImplicitly]
        public void UpdateDeckStats()
        {
            var deckName = Deck.DefaultName;
            if (SavedDeck != null)
                deckName = SavedDeck.Name;
            var canonicalName = deckName;
            Cgs.GameContent.GameContentText.Set(nameText, CardGameManager.Current, display =>
            {
                var authoredName = (SavedDeck as UnityDeck)?.AuthoredName;
                return display.DeckName(authoredName ?? canonicalName, authoredName != null) +
                    (HasChanged ? ChangeIndicator : string.Empty);
            });
            Cgs.Localization.LocalizedUiText.SetNumber(countText, CurrentDeck.Cards.Count);
        }

        private void InputLoad(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ShowDeckLoadMenu();
        }

        [UsedImplicitly]
        public void ShowDeckLoadMenu()
        {
            Deck currentDeck = CurrentDeck;
            DeckLoader.Show(LoadDeck, currentDeck.Name, currentDeck.Cards.Count > 0 ? currentDeck.ToString() : null);
        }

        private void LoadDeck(UnityDeck deck)
        {
            if (deck == null)
                return;

            Clear();
            foreach (var card in deck.Cards)
                AddCard((UnityCard)card);
            SavedDeck = deck;
            UpdateDeckStats();
            if (IsHorizontalLayout)
                scrollRect.horizontalNormalizedPosition = 0;
            else
                scrollRect.verticalNormalizedPosition = 1;
        }

        private void InputSave(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ShowDeckSaveMenu();
        }

        [UsedImplicitly]
        public void ShowDeckSaveMenu()
        {
            var deckToSave = CurrentDeck;
            var shouldOverwrite = SavedDeck != null && deckToSave.Name.Equals(SavedDeck.Name);
            DeckSaver.Show(deckToSave, UpdateDeckName, OnSaveDeck, shouldOverwrite);
        }

        private void OnSaveDeck(Deck savedDeck)
        {
            SavedDeck = savedDeck;
            UpdateDeckStats();
        }

        private void InputPivot(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            Pivot();
        }

        [UsedImplicitly]
        public void Pivot()
        {
            IsHorizontalLayout = !IsHorizontalLayout;
            ApplyLayout();
        }

        private void ApplyLayout()
        {
            var cards = CardModels.Select(cardModel => cardModel.Value).ToList();

            foreach (var cardZone in CardZones)
                Destroy(cardZone.gameObject);
            CardZones.Clear();

            scrollRect.horizontal = IsHorizontalLayout;
            scrollRect.vertical = !IsHorizontalLayout;
            // ScrollRect only subscribes to enabled axes on enable or scrollbar assignment.
            // Reassign after changing axes so the newly enabled scrollbar moves the content.
            var horizontalScrollbar = scrollRect.horizontalScrollbar;
            var verticalScrollbar = scrollRect.verticalScrollbar;
            scrollRect.horizontalScrollbar = horizontalScrollbar;
            scrollRect.verticalScrollbar = verticalScrollbar;
            if (horizontalScrollbar != null)
                horizontalScrollbar.gameObject.SetActive(IsHorizontalLayout);
            if (verticalScrollbar != null)
                verticalScrollbar.gameObject.SetActive(!IsHorizontalLayout);

            foreach (var verticalScrollArea in verticalScrollAreas)
                verticalScrollArea.SetActive(!IsHorizontalLayout);
            foreach (var horizontalScrollArea in horizontalScrollAreas)
                horizontalScrollArea.SetActive(IsHorizontalLayout);

            var layoutGroup = layoutContent.GetComponent<HorizontalOrVerticalLayoutGroup>();
            if (layoutGroup != null)
            {
                // LayoutGroup is [DisallowMultipleComponent], so the old group must be gone
                // before AddComponent below, or AddComponent returns null
                DestroyImmediate(layoutGroup);
            }

            if (IsHorizontalLayout)
            {
                layoutContent.anchorMin = Vector2.zero;
                layoutContent.anchorMax = Vector2.up;
                layoutContent.pivot = new Vector2(0, 0.5f);
                layoutContent.sizeDelta = new Vector2(CardZoneWidth, 0);
                layoutContent.anchoredPosition = Vector2.zero;
                var horizontalLayoutGroup = layoutContent.gameObject.AddComponent<HorizontalLayoutGroup>();
                horizontalLayoutGroup.padding = new RectOffset(0, 0, 0, HorizontalLayoutContentBottomPadding);
                horizontalLayoutGroup.childControlWidth = false;
                horizontalLayoutGroup.childControlHeight = true;
                horizontalLayoutGroup.childForceExpandWidth = true;
                horizontalLayoutGroup.childForceExpandHeight = false;
            }
            else
            {
                layoutContent.anchorMin = Vector2.up;
                layoutContent.anchorMax = Vector2.one;
                layoutContent.pivot = new Vector2(0.5f, 1);
                layoutContent.sizeDelta = new Vector2(VerticalLayoutContentWidthDelta, CardZoneHeight);
                layoutContent.anchoredPosition = Vector2.zero;
                var verticalLayoutGroup = layoutContent.gameObject.AddComponent<VerticalLayoutGroup>();
                verticalLayoutGroup.childControlWidth = true;
                verticalLayoutGroup.childControlHeight = false;
                verticalLayoutGroup.childForceExpandWidth = false;
                verticalLayoutGroup.childForceExpandHeight = true;
            }

            Consolidate();

            // Rebuild card models directly and consolidate once at the end, rather than
            // going through AddCard, which consolidates per-card and would be O(n^2)
            var cardZoneTransform = CardZones[^1].transform;
            foreach (var card in cards)
            {
                var cardModel = Instantiate(cardModelPrefab, cardZoneTransform).GetOrAddComponent<CardModel>();
                cardModel.Value = card;
                cardModel.SecondaryDragAction = cardModel.UpdateParentCardZoneScrollRect;
                cardModel.DefaultAction = DestroyCardModel;
            }

            Consolidate();
            UpdateDeckStats();

            if (IsHorizontalLayout)
                scrollRect.horizontalNormalizedPosition = 0;
            else
                scrollRect.verticalNormalizedPosition = 1;
        }

        private void InputFilter(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            searchResults.ShowSearchMenu();
        }

        private void InputFocus(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            searchResults.InputField.ActivateInputField();
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            CheckBackToMainMenu();
        }

        [UsedImplicitly]
        public void CheckBackToMainMenu()
        {
            if (HasChanged)
            {
                CardGameManager.Instance.Messenger.Ask(new UiMessage("decks.unsaved", SaveChangesPrompt), BackToMainMenu, ShowDeckSaveMenu);
                return;
            }

            BackToMainMenu();
        }

        private static void BackToMainMenu()
        {
            SceneManager.LoadScene(Tags.MainMenuSceneIndex);
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.DecksNew).performed -= InputNew;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed -= InputLoad;
            InputSystem.actions.FindAction(Tags.DecksSave).performed -= InputSave;
            InputSystem.actions.FindAction(Tags.DecksPivot).performed -= InputPivot;
            InputSystem.actions.FindAction(Tags.CardsSort).performed -= InputPivot;
            InputSystem.actions.FindAction(Tags.CardsFilter).performed -= InputFilter;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed -= InputFocus;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
