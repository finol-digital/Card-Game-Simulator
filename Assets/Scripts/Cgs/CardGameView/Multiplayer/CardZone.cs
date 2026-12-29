/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Viewer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.UI.ScrollRects;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityExtensionMethods;
using CardAction = FinolDigital.Cgs.Json.CardAction;

namespace Cgs.CardGameView.Multiplayer
{
    public delegate void OnAddCardDelegate(CardZone cardZone, CardModel cardModel);

    public delegate void OnRemoveCardDelegate(CardZone cardZone, CardModel cardModel);

    public enum CardZoneType
    {
        Area = 0,
        Horizontal = 1,
        Vertical = 2
    }

    public class CardZone : CgsNetPlayable, ICardContainer
    {
        [SerializeField] GameObject countLabelPrefab;

        [SerializeField] CardZoneType type;
        [SerializeField] bool allowsFlip;
        [SerializeField] bool allowsRotation;
        [SerializeField] ScrollRect scrollRectContainer;

        public bool AllowsFlip => allowsFlip;

        public bool AllowsRotation => allowsRotation;

        public ScrollRect ScrollRectContainer
        {
            get => scrollRectContainer;
            set => scrollRectContainer = value;
        }

        private Text _countLabel;
        private int _countLabelCardCount = -1;

        public CardZoneType Type
        {
            get => IsSpawned ? (CardZoneType)_typeNetworkVariable.Value : type;
            set
            {
                type = value;
                if (IsSpawned)
                    _typeNetworkVariable.Value = (int)value;
            }
        }

        private NetworkVariable<int> _typeNetworkVariable;

        public string Name
        {
            get => IsSpawned ? _nameNetworkVariable.Value : _name;
            set
            {
                _name = value;
                if (IsSpawned)
                    _nameNetworkVariable.Value = value;
            }
        }

        private string _name = string.Empty;
        private NetworkVariable<CgsNetString> _nameNetworkVariable;

        public FacePreference DefaultFace
        {
            get => IsSpawned ? (FacePreference)_facePreferenceNetworkVariable.Value : _facePreference;
            set
            {
                _facePreference = value;
                if (IsSpawned)
                    _facePreferenceNetworkVariable.Value = (int)value;
            }
        }

        private FacePreference _facePreference = FacePreference.Any;
        private NetworkVariable<int> _facePreferenceNetworkVariable;

        public CardAction DefaultAction
        {
            get => IsSpawned ? (CardAction)_cardActionNetworkVariable.Value : _cardAction;
            set
            {
                _cardAction = value;
                if (IsSpawned)
                    _cardActionNetworkVariable.Value = (int)value;
            }
        }

        private CardAction _cardAction = CardAction.Move;
        private NetworkVariable<int> _cardActionNetworkVariable;

        // 0 means cards keep their rotation when added, matching CardRotationDefault
        public float DefaultCardRotation
        {
            get => IsSpawned ? _defaultCardRotationNetworkVariable.Value : _defaultCardRotation;
            set
            {
                _defaultCardRotation = value;
                if (IsSpawned)
                    _defaultCardRotationNetworkVariable.Value = value;
            }
        }

        private float _defaultCardRotation;
        private NetworkVariable<float> _defaultCardRotationNetworkVariable;

        public bool DoesImmediatelyRelease { get; set; }

        // Hands and stack viewers show their cards upright, however those cards were turned on the table
        public bool DoesStraightenCards { get; set; }

        public UnityAction OnLayout { get; set; }

        public List<OnAddCardDelegate> OnAddCardActions { get; } = new();
        public List<OnRemoveCardDelegate> OnRemoveCardActions { get; } = new();

        // Rows and columns only
        private CardRowSlide _slide;

        protected override void OnAwakePlayable()
        {
            _typeNetworkVariable = new NetworkVariable<int>();
            _nameNetworkVariable = new NetworkVariable<CgsNetString>();
            _facePreferenceNetworkVariable = new NetworkVariable<int>();
            _cardActionNetworkVariable = new NetworkVariable<int>();
            _defaultCardRotationNetworkVariable = new NetworkVariable<float>();
        }

        protected override void OnNetworkSpawnPlayable()
        {
            if (IsServer)
            {
                _typeNetworkVariable.Value = (int)type;
                _nameNetworkVariable.Value = _name;
                _facePreferenceNetworkVariable.Value = (int)_facePreference;
                _cardActionNetworkVariable.Value = (int)_cardAction;
                _defaultCardRotationNetworkVariable.Value = _defaultCardRotation;
            }

            type = (CardZoneType)_typeNetworkVariable.Value;
            _name = _nameNetworkVariable.Value;
            _facePreference = (FacePreference)_facePreferenceNetworkVariable.Value;
            _cardAction = (CardAction)_cardActionNetworkVariable.Value;
            _defaultCardRotation = _defaultCardRotationNetworkVariable.Value;
        }

        protected override void OnStartPlayable()
        {
            if (PlayController.Instance != null && TryGetComponent<HorizontalOrVerticalLayoutGroup>(out _))
                _slide = gameObject.GetOrAddComponent<CardRowSlide>();

            if (PlayController.Instance == null ||
                PlayController.Instance.PlayAreaCardZone.transform != transform.parent)
                return;

            var rectTransform = (RectTransform)transform;
            rectTransform.anchorMin = 0.5f * Vector2.one;
            rectTransform.anchorMax = 0.5f * Vector2.one;
            rectTransform.anchoredPosition = Vector2.zero;
            if (!Vector2.zero.Equals(Position))
                rectTransform.localPosition = Position;
            if (!Vector2.zero.Equals(Size))
                rectTransform.sizeDelta = Size;

            var spacing = PlaySettings.StackViewerOverlap switch
            {
                2 => StackViewer.HighOverlapSpacing,
                1 => StackViewer.LowOverlapSpacing,
                _ => StackViewer.NoOverlapSpacing
            };

            HorizontalOrVerticalLayoutGroup layoutGroup = GetComponent<HorizontalLayoutGroup>();
            if (layoutGroup != null)
                layoutGroup.spacing = spacing;
            else
                layoutGroup = GetComponent<VerticalLayoutGroup>();
            if (layoutGroup != null)
                layoutGroup.spacing = -225f;

            allowsFlip = true;
            allowsRotation = true;
            scrollRectContainer = PlayController.Instance.PlayArea;
            DoesImmediatelyRelease = true;

            CreateCountLabel();

            OnAddCardActions.Add((cardZone, cardModel) =>
            {
                cardModel.IsFacedown = cardZone.DefaultFace switch
                {
                    FacePreference.Down => true,
                    FacePreference.Up => false,
                    _ => cardModel.IsFacedown
                };
                cardModel.DefaultAction = CardActionPanel.CardActionDictionary[cardZone.DefaultAction];
                cardModel.SecondaryDragAction = cardModel.UpdateParentCardZoneScrollRect;
                if (cardZone.DefaultCardRotation != 0)
                {
                    // Set the transform directly so this rotation does not animate,
                    // since MoveCardToServer may immediately read the final rotation from the transform
                    cardModel.transform.localRotation = Quaternion.Euler(0, 0, cardZone.DefaultCardRotation);
                    cardModel.Rotation = cardModel.transform.localRotation;
                }
            });

            StartCoroutine(WaitToAddMoveCardToServer());
        }

        // Show the count of cards in this zone, like the count labels of card stacks and dice zones
        private void CreateCountLabel()
        {
            if (countLabelPrefab == null)
                return;

            var countLabelGameObject = Instantiate(countLabelPrefab, transform);
            // The label is not a card, so the layout group and the card raycasts must both ignore it
            countLabelGameObject.GetOrAddComponent<LayoutElement>().ignoreLayout = true;
            var countLabelRectTransform = (RectTransform)countLabelGameObject.transform;
            countLabelRectTransform.anchorMin = Vector2.one;
            countLabelRectTransform.anchorMax = Vector2.one;
            countLabelRectTransform.pivot = new Vector2(1, 0);
            countLabelRectTransform.anchoredPosition = new Vector2(-10, 0);
            countLabelRectTransform.sizeDelta = new Vector2(100, 60);
            _countLabel = countLabelGameObject.GetComponent<Text>();
            _countLabel.alignment = TextAnchor.MiddleRight;
            _countLabel.raycastTarget = false;
            Localization.LocalizedUiText.SetNumber(_countLabel, 0);
        }

        private bool _isCountDirty = true;
        private bool _isPieceOrderDirty = true;
        private CardZoneType _pieceOrderType;

        protected void OnTransformChildrenChanged()
        {
            _isCountDirty = true;
            _isPieceOrderDirty = true;
        }

        protected void LateUpdate()
        {
            // Read Type so both local changes and synchronized snapshots invalidate the order.
            var currentType = Type;
            if (!_isPieceOrderDirty && _pieceOrderType == currentType)
                return;

            _pieceOrderType = currentType;

            // Area pieces must remain visible and selectable after cards or stacks are
            // created, dropped, dragged, or reordered by a network update. Row/column
            // zones retain their synchronized card indices unchanged.
            if (currentType == CardZoneType.Area)
            {
                var lastIndex = transform.childCount - 1;
                for (var i = lastIndex; i >= 0; i--)
                {
                    var child = transform.GetChild(i);
                    if (!child.TryGetComponent<CgsNetPlayable>(out var playable) || playable is not (Die or Counter))
                        continue;

                    // Walk backwards to preserve the relative order of both groups.
                    if (i != lastIndex)
                        child.SetSiblingIndex(lastIndex);
                    lastIndex--;
                }

                if (_countLabel != null)
                    _countLabel.transform.SetAsLastSibling();
            }

            // Our own sibling changes also invoke OnTransformChildrenChanged.
            _isPieceOrderDirty = false;
        }

        protected override void OnUpdatePlayable()
        {
            if (_countLabel == null || !_isCountDirty)
                return;

            _isCountDirty = false;

            var cardCount = 0;
            for (var i = 0; i < transform.childCount; i++)
                if (transform.GetChild(i).TryGetComponent<CardModel>(out _))
                    cardCount++;
            if (cardCount != _countLabelCardCount)
            {
                _countLabelCardCount = cardCount;
                Localization.LocalizedUiText.SetNumber(_countLabel, cardCount);
            }

            // Cards in this zone are ordered by sibling index, which is synced across the network,
            // so the label must stay last to keep card sibling indices consistent on all clients
            var countLabelTransform = _countLabel.transform;
            if (countLabelTransform.GetSiblingIndex() != transform.childCount - 1)
                countLabelTransform.SetAsLastSibling();
        }
        private IEnumerator WaitToAddMoveCardToServer()
        {
            while (CgsNetManager.Instance.LocalPlayer == null)
                yield return null;
            OnAddCardActions.Add(CgsNetManager.Instance.LocalPlayer.MoveCardToServer);
        }

        protected override void OnPointerEnterPlayable(PointerEventData eventData)
        {
            var cardModel = CardModel.GetPointerDrag(eventData);
            if (cardModel != null && (Type != CardZoneType.Area || cardModel.transform.parent != transform) &&
                !cardModel.IsStatic)
                cardModel.PlaceHolderCardZone = this;

            if (Type == CardZoneType.Area && scrollRectContainer is RotateZoomableScrollRect scrollRect)
                scrollRect.OnPointerEnter(eventData);
        }

        protected override void OnPointerExitPlayable(PointerEventData eventData)
        {
            var cardModel = CardModel.GetPointerDrag(eventData);
            // A drop area around this zone can still send the card here, which the card checks as it is dragged
            if (cardModel != null && cardModel.PlaceHolderCardZone == this && cardModel.DropRow != this)
                cardModel.PlaceHolderCardZone = null;

            OnLayout?.Invoke();

            if (Type == CardZoneType.Area && scrollRectContainer is RotateZoomableScrollRect scrollRect)
                scrollRect.OnPointerExit(eventData);
        }

        protected override void OnPointerDownPlayable(PointerEventData eventData)
        {
            // Nothing
        }

        protected override void OnPointerUpSelectPlayable(PointerEventData eventData)
        {
            // Nothing
        }

        protected override void OnSelectPlayable(BaseEventData eventData)
        {
            // Nothing
        }

        protected override void OnDeselectPlayable(BaseEventData eventData)
        {
            // Nothing
        }

        protected override void OnBeginDragPlayable(PointerEventData eventData)
        {
            if (Type == CardZoneType.Area && scrollRectContainer is RotateZoomableScrollRect scrollRect)
                scrollRect.OnBeginDrag(eventData);
            else if (scrollRectContainer != null)
                scrollRectContainer.OnBeginDrag(eventData);
        }

        protected override void OnDragPlayable(PointerEventData eventData)
        {
            if (Type == CardZoneType.Area && scrollRectContainer is RotateZoomableScrollRect scrollRect)
                scrollRect.OnDrag(eventData);
            else if (scrollRectContainer != null)
                scrollRectContainer.OnDrag(eventData);
        }

        protected override void OnEndDragPlayable(PointerEventData eventData)
        {
            if (Type == CardZoneType.Area && scrollRectContainer is RotateZoomableScrollRect scrollRect)
                scrollRect.OnEndDrag(eventData);
            else if (scrollRectContainer != null)
                scrollRectContainer.OnEndDrag(eventData);
        }

        protected override void PostDragPlayable(PointerEventData eventData)
        {
            // Nothing
        }

        protected override void UpdatePosition()
        {
            // Nothing
        }

        /// <summary>Whether this zone shows the card facedown, same as when the card is dropped into the zone.</summary>
        public bool GetFacedown(Card card, bool isFacedown)
        {
            return DefaultFace switch
            {
                FacePreference.Down => true,
                FacePreference.Up => false,
                _ => isFacedown
            } && !card.IsBackFaceCard;
        }

        public void AddCard(Card card)
        {
            AddCard(card, false);
        }

        /// <returns>The new card, or null if the server creates it.</returns>
        public CardModel AddCard(Card card, bool isFacedown)
        {
            isFacedown = GetFacedown(card, isFacedown);

            var isCardShared = SharePreference.Share == CardGameManager.Current.DeckSharePreference;
            var rotation = Quaternion.Euler(0, 0, DefaultCardRotation);
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewCardInZone(this, card.Id, Vector2.zero,
                    rotation, isFacedown, isCardShared);
            else
            {
                var cardModel = PlayController.Instance.CreateCardModel(gameObject, card.Id, Vector2.zero,
                    rotation, isFacedown, isCardShared);
                OnAdd(cardModel);
                return cardModel;
            }

            return null;
        }

        public void OnAdd(CardModel cardModel)
        {
            if (cardModel == null)
                return;

            // A card added over a nested card zone belongs in that zone, not loose in this area
            if (Type == CardZoneType.Area && cardModel.MoveToOverlappingCardZone())
                return;

            if (Type == CardZoneType.Area)
                cardModel.SnapToGrid();

            if (cardModel.ToDelete)
                return;

            foreach (var onAddCardDelegate in OnAddCardActions)
                onAddCardDelegate(this, cardModel);
        }

        public void OnRemove(CardModel cardModel)
        {
            if (cardModel == null)
                return;

            foreach (var onRemoveCardDelegate in OnRemoveCardActions)
                onRemoveCardDelegate(this, cardModel);
        }

        public void UpdateLayout(RectTransform child, Vector2 targetPosition)
        {
            if (child == null)
                return;

            switch (Type)
            {
                case CardZoneType.Vertical:
                case CardZoneType.Horizontal:
                    var newSiblingIndex = FindInsertionIndex(targetPosition);
                    if (newSiblingIndex < transform.childCount && child.GetSiblingIndex() < newSiblingIndex)
                        newSiblingIndex--;

                    child.SetSiblingIndex(newSiblingIndex);
                    break;
                case CardZoneType.Area:
                default:
                    child.position = targetPosition;
                    break;
            }

            OnLayout?.Invoke();
        }

        /// <summary>Puts the child in the first slot of this row or column.</summary>
        public void PlaceFirst(RectTransform child)
        {
            if (child == null)
                return;

            child.SetSiblingIndex(0);
            OnLayout?.Invoke();
        }

        /// <summary>
        /// Lets go of the placeholders in this zone before it stops taking cards. Cards that a player still holds find
        /// a new place as they are dragged, and cards that are already landing here do so at once.
        /// </summary>
        public void ReleasePlaceHolders(bool canLand = true)
        {
            foreach (var movingCard in GetComponentsInChildren<CardPlaceHolder>(true)
                         .Select(placeHolder => placeHolder.MovingCard).Where(movingCard => movingCard != null))
                movingCard.ReleasePlaceHolder(canLand);
        }

        /// <summary>Whether a card here waits to hear if it could be moved, so this row cannot be synced yet.</summary>
        public bool HasPendingMove
        {
            get
            {
                for (var i = 0; i < transform.childCount; i++)
                    if (transform.GetChild(i).TryGetComponent<CardModel>(out var card) && card.IsMovePending)
                        return true;
                return false;
            }
        }

        /// <summary>
        /// Makes this hand or stack viewer show the cards in this order. Cards that are already here stay, so that
        /// anything they are doing goes on, and so do placeholders.
        /// </summary>
        public void SyncCards(IReadOnlyList<UnityCard> cards, Func<UnityCard, CardModel> createCard)
        {
            var current = new List<CardModel>();
            var placeHolders = new List<(Transform PlaceHolder, CardModel Next)>();
            CardModel next = null;
            for (var i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i);
                if (child.TryGetComponent<CardModel>(out var card))
                {
                    current.Insert(0, card);
                    next = card;
                }
                else
                    placeHolders.Insert(0, (child, next));
            }

            // New cards usually go first, so match from the end to keep the original occurrence of a duplicate
            var synced = new CardModel[cards.Count];
            var unmatched = new List<CardModel>(current);
            for (var i = cards.Count - 1; i >= 0; i--)
            {
                var match = unmatched.FindLastIndex(card => (card.ViewerSourceId ?? card.Id) == cards[i].Id);
                if (match < 0)
                    continue;
                synced[i] = unmatched[match];
                unmatched.RemoveAt(match);
            }

            foreach (var card in unmatched)
            {
                // Destroy waits until the end of the frame
                card.transform.SetParent(null, false);
                Destroy(card.gameObject);
            }

            for (var i = 0; i < synced.Length; i++)
            {
                if (synced[i] == null)
                    synced[i] = createCard(cards[i]);
                if (synced[i].transform.GetSiblingIndex() != i)
                    synced[i].transform.SetSiblingIndex(i);
            }

            foreach (var (placeHolder, nextCard) in placeHolders)
            {
                // The card after the placeholder may be gone, but one of those after that can still be here
                var index = nextCard == null ? -1 : current.IndexOf(nextCard);
                while (index >= 0 && index < current.Count && unmatched.Contains(current[index]))
                    index++;
                placeHolder.SetAsLastSibling();
                if (index >= 0 && index < current.Count)
                    placeHolder.SetSiblingIndex(current[index].transform.GetSiblingIndex());
            }
        }

        /// <summary>The place in this row or column of a card that goes to the target position.</summary>
        public int FindInsertionIndex(Vector2 targetPosition)
        {
            for (var i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                // Cards that slide aside must not change which place this finds
                if (_slide == null || !_slide.TryGetPlace(child, out var childPosition))
                    childPosition = child.position;
                if (Type == CardZoneType.Vertical
                        ? targetPosition.y >= childPosition.y
                        : targetPosition.x <= childPosition.x)
                    return i;
            }

            return transform.childCount;
        }

        /// <summary>
        /// Calculates where the layout of this row or column will place a card dropped at the target position.
        /// Sibling indices are synced between players, so this must not insert anything into the zone.
        /// </summary>
        public Vector2 CalculateLandingPosition(Vector2 cardSize, Vector2 targetPosition)
        {
            if (!TryGetComponent<HorizontalOrVerticalLayoutGroup>(out var layoutGroup))
                return targetPosition;

            var axis = Type == CardZoneType.Vertical ? 1 : 0;
            var insertionIndex = FindInsertionIndex(targetPosition);
            var before = 0f;
            var total = cardSize[axis];
            var countBefore = 0;
            var count = 1;
            for (var i = 0; i < transform.childCount; i++)
            {
                var child = (RectTransform)transform.GetChild(i);
                if (!child.gameObject.activeInHierarchy ||
                    child.TryGetComponent<LayoutElement>(out var layoutElement) && layoutElement.ignoreLayout)
                    continue;

                var length = child.rect.size[axis] + layoutGroup.spacing;
                total += length;
                count++;
                if (i >= insertionIndex)
                    continue;
                before += length;
                countBefore++;
            }

            var alignment = (int)layoutGroup.childAlignment;
            var padding = layoutGroup.padding;
            var rect = ((RectTransform)transform).rect;
            var alignmentRow = alignment / 3;
            var alignmentOnAxis = new Vector2(alignment % 3, alignmentRow) * 0.5f;
            // Layouts measure from the top left corner, and align a single line of cards across the axis
            var offset = new Vector2(padding.left, padding.top) + Vector2.Scale(alignmentOnAxis,
                rect.size - cardSize - new Vector2(padding.horizontal, padding.vertical));
            // Along the axis, cards that overflow start at the edge, and spare space may be shared between the cards
            var spare = Mathf.Max(0,
                rect.size[axis] - total - (axis == 0 ? padding.horizontal : padding.vertical));
            var doesExpand = axis == 0 ? layoutGroup.childForceExpandWidth : layoutGroup.childForceExpandHeight;
            var expansion = doesExpand ? spare / count : spare;
            offset[axis] = (axis == 0 ? padding.left : padding.top) + before + expansion * alignmentOnAxis[axis];
            if (doesExpand)
                offset[axis] += expansion * countBefore;
            return transform.TransformPoint(new Vector2(rect.xMin + offset.x + cardSize.x / 2,
                rect.yMax - offset.y - cardSize.y / 2));
        }

        public void UpdateScrollRect(DragPhase dragPhase, PointerEventData eventData)
        {
            if (scrollRectContainer == null)
                return;

            switch (dragPhase)
            {
                case DragPhase.Begin:
                    scrollRectContainer.OnBeginDrag(eventData);
                    break;
                case DragPhase.Drag:
                    scrollRectContainer.OnDrag(eventData);
                    break;
                case DragPhase.End:
                default:
                    scrollRectContainer.OnEndDrag(eventData);
                    break;
            }
        }

        public void Clear()
        {
            transform.DestroyAllChildren();
        }
    }
}
