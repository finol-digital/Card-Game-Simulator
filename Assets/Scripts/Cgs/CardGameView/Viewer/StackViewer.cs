/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Viewer
{
    public class StackViewer : MonoBehaviour, ICardDropHandler
    {
        public const float NoOverlapSpacing = 10.0f;
        public const float LowOverlapSpacing = -125.0f;
        public const float HighOverlapSpacing = -200.0f;
        private const float HandleHeight = 100.0f;
        private const float ScrollbarHeight = 50.0f;

        [SerializeField] GameObject cardModelPrefab;

        [SerializeField] RectTransform cardZoneTransform;

        [SerializeField] List<CardDropArea> drops;
        [SerializeField] CardZone contentCardZone;
        [SerializeField] HorizontalLayoutGroup contentLayoutGroup;
        [SerializeField] Text nameLabel;
        [SerializeField] Text countLabel;

        public GameObject CardModelPrefab => cardModelPrefab;

        public void AddDropArea(CardDropArea dropArea) => drops.Add(dropArea);

        public void RemoveDropArea(CardDropArea dropArea) => drops.Remove(dropArea);

        /// <summary>Finds the row that takes cards dropped on this viewer, or on the tab of the hand it shows.</summary>
        public bool TryGetRow(int? handIndex, out CardZone row)
        {
            row = contentCardZone;
            return row != null && (handIndex == null || handIndex == (_handIndex ?? 0));
        }

        public bool IsNew { get; private set; }

        private CardStack _cardStack;
        private int? _handIndex;
        private CardModel[] _handModels;
        private bool _isStackDirty;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.DecksNew).performed += InputShuffle;
        }

        protected void Start()
        {
            foreach (var cardDropArea in drops)
                cardDropArea.DropHandler = this;
            BindCardZone(contentCardZone);
        }

        protected void Update()
        {
            IsNew = false;
            if (_isStackDirty && _cardStack != null)
                Sync(_cardStack);
        }

        public void Show(CardStack stack)
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            ApplyOverlapSpacing();

            Resize();

            if (!EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject);

            Sync(stack);

            contentCardZone.ScrollRectContainer.horizontalNormalizedPosition = 0;

            IsNew = true;
        }

        public void ApplyOverlapSpacing()
        {
            var spacing = PlaySettings.StackViewerOverlap switch
            {
                2 => HighOverlapSpacing,
                1 => LowOverlapSpacing,
                _ => NoOverlapSpacing
            };

            contentLayoutGroup.spacing = spacing;
        }

        private void Resize()
        {
            var rectTransform = (RectTransform)transform;
            var cardHeight = CardGameManager.Current.CardSize.Y * CardGameManager.PixelsPerInch;
            rectTransform.sizeDelta =
                new Vector2(rectTransform.sizeDelta.x, HandleHeight + cardHeight + ScrollbarHeight);
            cardZoneTransform.sizeDelta = new Vector2(cardZoneTransform.sizeDelta.x, cardHeight);
        }

        public void Sync(CardStack stack)
        {
            _cardStack = stack;
            GameContent.GameContentText.Set(nameLabel, CardGameManager.Current, _cardStack.ResolveDisplayName);

            // The result of a move decides which of the cards leaves, so wait for it
            _isStackDirty = contentCardZone.HasPendingMove;
            if (_isStackDirty)
                return;

            var cards = _cardStack.Cards.Reverse().ToList();
            contentCardZone.SyncCards(cards, CreateStackCard);
            var index = cards.Count;
            foreach (var cardModel in contentCardZone.GetComponentsInChildren<CardModel>())
                cardModel.Index = --index;

            Localization.LocalizedUiText.SetNumber(countLabel, cards.Count);
        }

        public void Sync(int handIndex, CardZone cardZone, Text nameText, Text countText)
        {
            _handIndex = handIndex;
            _handModels = cardZone.GetComponentsInChildren<CardModel>();
            BindCardZone(cardZone);
            contentCardZone = cardZone;
            nameLabel = nameText;
            countLabel = countText;
        }

        private CardModel CreateStackCard(UnityCard card)
        {
            var cardModel = Instantiate(cardModelPrefab, contentCardZone.transform).GetOrAddComponent<CardModel>();
            cardModel.Value = card;
            cardModel.ViewerSourceId = card.Id;
            cardModel.DefaultAction = CardActionPanel.Move;
            return cardModel;
        }

        /// <summary>Forgets a card that the server moved out of the hand that this shows, if it was in it.</summary>
        public void OnMovedAway(CardModel cardModel)
        {
            if (_handModels == null || !_handModels.Contains(cardModel))
                return;

            _handModels = _handModels.Where(model => model != cardModel).ToArray();
            Localization.LocalizedUiText.SetNumber(countLabel, _handModels.Length);
        }

        private void BindCardZone(CardZone zone)
        {
            zone.DoesStraightenCards = true;
            if (!zone.OnAddCardActions.Contains(OnAddCardModel))
                zone.OnAddCardActions.Add(OnAddCardModel);
            if (!zone.OnRemoveCardActions.Contains(OnRemoveCardModel))
                zone.OnRemoveCardActions.Add(OnRemoveCardModel);
        }

        private void SyncHandEdit(CardZone zone, CardModel changed, CardModel[] models)
        {
            if (_handIndex == null || zone != contentCardZone)
                return;

            // A reorder can notify both removal and addition after the card has already moved.
            var previous = System.Array.IndexOf(_handModels, changed);
            var current = System.Array.IndexOf(models, changed);
            var before = _handModels;
            _handModels = models;
            if (previous < 0)
                changed.ViewerSourceId = changed.Id;
            if (previous != current && CgsNetManager.Instance.IsOnline)
                CgsNetManager.Instance.LocalPlayer.RequestHandEdit(_handIndex.Value, changed.ViewerSourceId ?? changed.Id,
                    previous, current, before.Select(model => model.ViewerSourceId ?? model.Id));
        }

        public void OnDrop(CardModel cardModel)
        {
            AddCard(cardModel.Value);
            cardModel.RequestDelete();
        }

        public CardModel AddCard(UnityCard card)
        {
            var cardModel = Instantiate(cardModelPrefab, contentCardZone.transform).GetOrAddComponent<CardModel>();
            cardModel.Value = card;
            cardModel.transform.SetAsFirstSibling();

            OnAddCardModel(contentCardZone, cardModel);
            return cardModel;
        }

        private void OnAddCardModel(CardZone cardZone, CardModel cardModel)
        {
            cardModel.transform.rotation = Quaternion.identity;
            cardModel.IsFacedown = false;
            cardModel.DefaultAction = CardActionPanel.Move;

            var cardModels = contentCardZone.GetComponentsInChildren<CardModel>();
            Localization.LocalizedUiText.SetNumber(countLabel, cardModels.Length);

            SyncHandEdit(cardZone, cardModel, cardModels);

            if (_cardStack == null)
            {
                cardModel.AnnounceMoveToHand();
                return;
            }

            cardModel.ViewerSourceId = cardModel.Id;
            var cardCount = cardZone.GetComponentsInChildren<CardModel>().Length;
            var cardIndex = cardCount - 1 - cardModel.transform.GetSiblingIndex();
            if (CgsNetManager.Instance.IsOnline)
                CgsNetManager.Instance.LocalPlayer.RequestInsert(_cardStack.gameObject, cardIndex, cardModel.Id);
            else
                _cardStack.OwnerInsert(cardIndex, cardModel.Id);
        }

        private void OnRemoveCardModel(CardZone cardZone, CardModel cardModel)
        {
            var cardModels = contentCardZone.GetComponentsInChildren<CardModel>();
            Localization.LocalizedUiText.SetNumber(countLabel, cardModels.Length);

            SyncHandEdit(cardZone, cardModel, cardModels);

            if (_cardStack != null)
                _cardStack.RequestRemoveAt(cardModel.Index);
        }

        private void InputShuffle(InputAction.CallbackContext context)
        {
            if (CardViewer.IsShown || CardViewer.WasShown || CardViewer.IsZoomed
                || PlayableViewer.IsShown || PlayableViewer.WasShown
                || CardGameManager.Instance.ModalCanvas != null
                || PlayController.Instance.Scoreboard.NameInputField.isFocused)
                return;

            PromptShuffle();
        }

        [UsedImplicitly]
        public void PromptShuffle()
        {
            if (_cardStack == null)
                return;

            _cardStack.PromptShuffle();
            Close();
        }

        [UsedImplicitly]
        public void Close()
        {
            // Cards that are still landing here must land while they can still be added to the stack
            if (contentCardZone != null)
                contentCardZone.ReleasePlaceHolders();
            Destroy(gameObject);
        }

        /// <summary>Closes this viewer when its stack is gone, so cards that are still landing go to the table.</summary>
        public void CloseWithoutStack()
        {
            if (contentCardZone != null)
                contentCardZone.ReleasePlaceHolders(false);
            Destroy(gameObject);
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.DecksNew).performed -= InputShuffle;
        }
    }
}
