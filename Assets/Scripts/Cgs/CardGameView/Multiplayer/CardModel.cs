/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System;
using Cgs.GameContent;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Viewer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.UI.ScrollRects;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using PrimeTween;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Multiplayer
{
    public class CardModel : CgsNetPlayable, ICardDisplay, ICardPresentationDisplay, ICardDropHandler, IStackDropHandler
    {
        public const string DropErrorMessage = "Error: Card dropped on Card outside of play area!";
        public override string DeletePrompt => $"Delete cannot be undone. Delete {gameObject.name}?";
        protected override UiMessage LocalizedDeletePrompt => UiMessage.With("play.delete.card", DeletePrompt, ("name", gameObject.name));

        protected override bool CanClientRequestOwnedObject => true;

        protected override bool IsAdditionalClientAuthorized(ulong clientId) => true;

        private const float ZoomHoldTime = 0.5f;
        private const float FlipHalfDuration = 0.125f;

        /// <summary>The request that made the server create this card. The server sets this before it spawns.</summary>
        public CardOperation Operation { get; set; }

        private NetworkVariable<CardOperation> _operationNetworkVariable;
        private bool _isWaitingToBeReady;

        public int Index { get; set; }
        public string ViewerSourceId { get; set; }
        public bool IsMovePending { get; private set; }

        public void SetMovePending(bool pending)
        {
            if (pending && CardViewer.Instance != null && CardViewer.Instance.SelectedCardModel == this)
                CardViewer.Instance.SelectedCardModel = null;
            IsMovePending = pending;
            Visibility.blocksRaycasts = !pending;
            enabled = !pending;
        }

        public bool IsStatic { get; set; }
        public bool DoesCloneOnDrag { get; set; }
        public CardAction DefaultAction { get; set; }
        public UnityAction SecondaryDragAction { get; set; }
        public CardDropArea DropTarget { get; set; }

        public string Id
        {
            get => IsSpawned ? _idNetworkVariable.Value : _id;
            private set
            {
                var oldValue = _id;
                _id = value;
                if (IsSpawned)
                    _idNetworkVariable.Value = value;
                else if (oldValue != _id)
                    OnChangeId(oldValue, _id);
            }
        }

        private string _id = UnityCard.Blank.Id;
        private NetworkVariable<CgsNetString> _idNetworkVariable;

        public override string ViewValue => Value.Name;

        public UnityCard Value
        {
            get
            {
                if (string.IsNullOrEmpty(Id) ||
                    !CardGameManager.Current.Cards.TryGetValue(Id, out var unityCard))
                    return UnityCard.Blank;
                return unityCard;
            }
            set
            {
                Value.UnregisterDisplay(this);
                Id = value?.Id ?? UnityCard.Blank.Id;
                gameObject.name = $"[{Id}] {value?.Name}";
                if (!IsFacedown)
                    value?.RegisterDisplay(this);
            }
        }

        public bool IsFacedown
        {
            get => _isFacedown;
            set
            {
                var oldValue = _isFacedown;
                _isFacedown = value;
                if (IsSpawned)
                {
                    CgsNetDiagnostics.Record("card-flip-send", this);
                    SetIsFacedownServerRpc(_isFacedown);
                }
                else if (oldValue != _isFacedown)
                    OnChangeIsFacedown(oldValue, _isFacedown);
            }
        }

        private bool _isFacedown;
        private NetworkVariable<bool> _isFacedownNetworkVariable;

        public bool IsCardShared
        {
            get => IsSpawned ? _isCardSharedNetworkVariable.Value : _isCardShared;
            set
            {
                _isCardShared = value;
                if (IsSpawned && IsServer)
                    _isCardSharedNetworkVariable.Value = value;
            }
        }

        private bool _isCardShared;
        private NetworkVariable<bool> _isCardSharedNetworkVariable;

        private Sprite CardBackImageSprite => GetCardBackImageSprite(Value.BackFaceId);

        internal static Sprite GetCardBackImageSprite(string backFaceId)
        {
            if (!string.IsNullOrEmpty(backFaceId) &&
                CardGameManager.Current.CardBackFaceImageSprites.TryGetValue(backFaceId,
                    out var backFaceImageSprite))
                return backFaceImageSprite;
            return CardGameManager.Current.CardBackImageSprite;
        }

        internal static GameContentImage SetCardBackImage(Image image, string backFaceId)
        {
            var path = !string.IsNullOrEmpty(backFaceId)
                ? new[] { "cardBacks", backFaceId } : new[] { "cardBackImageUrl" };
            return GameContentImage.Set(image, CardGameManager.Current, GetCardBackImageSprite(backFaceId), true, path);
        }

        public RectTransform PlaceHolder
        {
            get => _placeHolder;
            private set
            {
                if (_placeHolder != null)
                {
                    // Destroy waits until the end of the frame, so stop showing the placeholder now
                    _placeHolder.gameObject.SetActive(false);
                    _placeHolder.SetParent(null);
                    Destroy(_placeHolder.gameObject);
                }

                _placeHolder = value;
                if (_placeHolder == null)
                {
                    if (ParentCardZone == null && DropTarget == null)
                        HighlightMode = HighlightMode.Warn;
                    _placeHolderCardZone = null;
                }
                else
                    HighlightMode = HighlightMode.Off;
            }
        }

        private RectTransform _placeHolder;

        public CardZone PlaceHolderCardZone
        {
            get => _placeHolderCardZone;
            set
            {
                _placeHolderCardZone = value;

                if (_placeHolderCardZone == null)
                {
                    PlaceHolder = null;
                    return;
                }

                PlaceHolder = (RectTransform)CardPlaceHolder.Create(this, _placeHolderCardZone).transform;
            }
        }

        private CardZone _placeHolderCardZone;

        private bool IsMovingToPlaceHolder
        {
            get => _isMovingToPlaceHolder;
            set
            {
                if (value && !_isMovingToPlaceHolder)
                {
                    _moveStart = new CardPose(transform);
                    _moveProgress = 0;
                }

                _isMovingToPlaceHolder = value;
            }
        }

        private bool _isMovingToPlaceHolder;
        private CardPose _moveStart;
        private float _moveProgress;

        private CardFlight _arrival;

        /// <summary>Whether this card is still shown on its way here.</summary>
        public bool IsArriving => _arrival != null;

        internal void StartArriving(CardFlight flight)
        {
            FinishArriving();
            _arrival = flight;
            Visibility.alpha = CardPlaceHolder.Opacity;
        }

        internal void StopArriving(CardFlight flight)
        {
            if (_arrival != flight)
                return;
            _arrival = null;
            Visibility.alpha = 1;
        }

        /// <summary>Shows this card here at once if it is still on its way.</summary>
        public void FinishArriving()
        {
            if (_arrival != null)
                _arrival.End();
        }

        // Where a dragged card was first lifted, since another card replaces it as it leaves its zone. Null if this is
        // not being dragged.
        private CardMotionEnd? _origin;
        // Cards from hands and stack viewers are not on the table, so the other players do not see them there
        private bool _isOriginPrivate;

        /// <summary>Where the other players last saw this dragged card, if they did.</summary>
        public CardMotionEnd? LastSharedPose { get; set; }

        private void RecordOrigin()
        {
            var table = PlayController.Instance != null ? PlayController.Instance.PlayAreaCardZone : null;
            if (table == null)
                return;
            _isOriginPrivate = !transform.IsChildOf(table.transform);
            _origin = CardMotionEnd.Of(this);
            if (!_isOriginPrivate)
                return;

            var viewer = GetComponentInParent<StackViewer>();
            var viewedStack = viewer != null
                ? PlayController.Instance.AllCardStacks.FirstOrDefault(stack => stack.Viewer == viewer)
                : null;
            _origin = viewedStack != null ? CardMotionEnd.Of(viewedStack) : CardMotionEnd.Hand;
        }

        /// <summary>Shows this card joining a stack, to this player and to the others.</summary>
        internal void ShowStacking(CgsNetPlayable target, CardFlightEnd end, CardMotionEnd motionEnd)
        {
            var isTargetFacedown = target is CardStack stack ? !stack.IsTopFaceup : ((CardModel)target).IsFacedown;
            CardFlight.Launch(CardFlightEnd.At(transform), end, CardFace.Of(Value, IsFacedown),
                CardFace.Of(Value, isTargetFacedown));

            var player = CgsNetManager.Instance.IsOnline ? CgsNetManager.Instance.LocalPlayer : null;
            var from = LastSharedPose ?? _origin ?? CardMotionEnd.Of(this);
            if (player != null)
                player.AnnounceMotion(this, from, motionEnd, target);
        }

        /// <summary>Shows the other players this card moving from the table to this player's hand, if it was there.</summary>
        public void AnnounceMoveToHand()
        {
            var player = CgsNetManager.Instance.IsOnline ? CgsNetManager.Instance.LocalPlayer : null;
            if (player != null && _origin != null && !_isOriginPrivate)
                player.AnnounceMotion(this, LastSharedPose ?? _origin.Value, CardMotionEnd.Hand, null);
        }

        /// <summary>The row of the hand or stack viewer that a drop area under the pointer sends this card to.</summary>
        public CardZone DropRow { get; private set; }

        /// <summary>
        /// Shows this dragged card in the row that the innermost drop area under the pointer sends it to, if any.
        /// </summary>
        public bool ResolveDropRow(PointerEventData eventData)
        {
            // Once dragged out of a zone, another card takes over the drag
            if (ToDelete || ParentCardZone != null || IsMovingToPlaceHolder || eventData.pointerDrag != gameObject)
                return false;

            var dropArea = eventData.pointerEnter != null
                ? eventData.pointerEnter.GetComponentInParent<CardDropArea>()
                : null;
            if (dropArea == null || !dropArea.TryGetRow(out var row, out var isLeftmost))
            {
                if (DropRow != null && PlaceHolderCardZone == DropRow)
                    PlaceHolderCardZone = null;
                DropRow = null;
                return false;
            }

            DropRow = row;
            DropTarget = dropArea;
            if (PlaceHolderCardZone != row)
                PlaceHolderCardZone = row;
            if (isLeftmost)
                row.PlaceFirst(PlaceHolder);
            else
                row.UpdateLayout(PlaceHolder, eventData.position);
            return true;
        }

        /// <summary>Lets go of this card's placeholder, whose zone will stop taking cards.</summary>
        public void ReleasePlaceHolder(bool canLand)
        {
            if (canLand && IsMovingToPlaceHolder && !ToDelete)
            {
                FinishMovingToPlaceHolder();
                return;
            }

            DropRow = null;
            PlaceHolderCardZone = null;
        }

        private void SetIsNameVisible(bool value)
        {
            nameLabel.SetActive(value);
            if (value)
                GameContentText.Set(nameText, Value.Game, display => display.CardName(Value));
        }

        [SerializeField] GameObject nameLabel;
        [SerializeField] Text nameText;

        private Image View => _view ??= GetComponent<Image>();
        private Image _view;

        private Sequence _flipAnimation;
        private Action _flipMidpointAction;

        protected override void OnAwakePlayable()
        {
            _idNetworkVariable = new NetworkVariable<CgsNetString>();
            _idNetworkVariable.OnValueChanged += OnChangeId;
            _isFacedownNetworkVariable = new NetworkVariable<bool>();
            _isFacedownNetworkVariable.OnValueChanged += OnChangeIsFacedown;
            _isCardSharedNetworkVariable = new NetworkVariable<bool>();
            _operationNetworkVariable = new NetworkVariable<CardOperation>();
        }

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.ViewerZoom).performed += InputZoom;
        }

        protected override void SeedNetworkStateFromLocal()
        {
            // The card already shows this state, so seed it without the change callbacks
            _idNetworkVariable.OnValueChanged -= OnChangeId;
            _idNetworkVariable.Value = _id;
            _idNetworkVariable.OnValueChanged += OnChangeId;

            _isFacedownNetworkVariable.OnValueChanged -= OnChangeIsFacedown;
            _isFacedownNetworkVariable.Value = _isFacedown;
            _isFacedownNetworkVariable.OnValueChanged += OnChangeIsFacedown;

            _isCardSharedNetworkVariable.Value = _isCardShared;
        }

        protected override void OnNetworkSpawnPlayable()
        {
            if (IsServer)
                _operationNetworkVariable.Value = Operation;
            Operation = _operationNetworkVariable.Value;
            _isWaitingToBeReady = Operation.Id != 0 && PlayController.Instance != null;
            if (_isWaitingToBeReady && PlayController.Instance.Arrivals.HasStandIn(NetworkManager, Operation))
                WaitForStandIn(true);

            _isFacedown = _isFacedownNetworkVariable.Value;
            _isCardShared = _isCardSharedNetworkVariable.Value;

            if (string.IsNullOrEmpty(_idNetworkVariable.Value))
                return;

            var oldId = _id;
            _id = _idNetworkVariable.Value;
            OnChangeId(oldId, _id);
        }

        protected override void OnStartPlayable()
        {
            if (PlayController.Instance != null &&
                PlayController.Instance.PlayAreaCardZone.transform == transform.parent)
            {
                PlayController.SetPlayAreaActions(this);
                var cardDropArea = gameObject.GetOrAddComponent<CardDropArea>();
                cardDropArea.IsBlocker = true;
                cardDropArea.DropHandler = this;

                var stackDropArea = gameObject.GetOrAddComponent<StackDropArea>();
                stackDropArea.DropHandler = this;

                // Cards spawned over the network skip OnAdd, so the owner checks for card zone capture here.
                // A restored card was not in a zone when it was saved.
                if (!IsArriving && !IsRestored)
                    MoveToOverlappingCardZone();
            }

            var cardSize = new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);
            ((RectTransform)transform).sizeDelta = CardGameManager.PixelsPerInch * cardSize;
            gameObject.GetOrAddComponent<BoxCollider2D>().size = CardGameManager.PixelsPerInch * cardSize;

            if (!IsRestored && (CgsNetManager.Instance == null || !CgsNetManager.Instance.IsOnline ||
                                (CgsNetManager.Instance.IsServer && !IsSpawned)))
            {
                var targetRotation = Value.GetPropertyValueInt(CardGameManager.Current.CardRotationIdentifier);
                if (targetRotation == 0)
                    targetRotation = CardGameManager.Current.CardRotationDefault;
                // A zone that turns its cards has already done so
                if (targetRotation != 0 && (ParentCardZone == null || ParentCardZone.DefaultCardRotation == 0))
                {
                    // This initial rotation is not a transition, so it must not animate
                    transform.localRotation = Quaternion.Euler(0, 0, targetRotation);
                    Rotation = transform.localRotation;
                }
            }

            SetIsNameVisible(!IsFacedown && !IsSpawned);
            if (!IsFacedown && !IsSpawned)
                Value.RegisterDisplay(this);
        }

        private UnityCard _imageCard;
        public void SetImageCard(UnityCard card)
        {
            _imageCard = card;
            SetImageSprite(card?.OrientedImageSprite);
        }

        public bool UsesOrientedImage => true;

        public void SetImageSprite(Sprite imageSprite)
        {
            if (_imageCard == null)
            {
                RemoveImageSprite();
                return;
            }
            GameContentImage.Set(View, _imageCard.Game, imageSprite != null ? imageSprite : CardBackImageSprite,
                true, "cardImages", _imageCard.Id)?.ObserveApplied(localized =>
                SetIsNameVisible(!localized && _imageCard?.OrientedImageSprite == null && !IsFacedown && !IsSpawned));
        }

        private void RemoveImageSprite()
        {
            SetCardBackImage(View, Value.BackFaceId)?.ObserveApplied(null);
            if (!IsFacedown && !IsSpawned)
                SetIsNameVisible(true);
        }

        protected override void OnUpdatePlayable()
        {
            if (_isWaitingToBeReady)
                CheckIsReady();

            if (HoldTime > ZoomHoldTime)
                RequestZoomOnThis();

            UpdateCheckForPlaceHolder();

            UpdateHeldPlaceHolder();

            UpdateForMovingToPlaceHolder();
        }

        // Another image shows this card and keeps its place in its row until this can be shown
        private void WaitForStandIn(bool isWaiting)
        {
            Visibility.alpha = isWaiting ? 0 : 1;
            if (isWaiting || TryGetComponent<LayoutElement>(out _))
                gameObject.GetOrAddComponent<LayoutElement>().ignoreLayout = isWaiting;
        }

        // The network values of a card can arrive after the card itself
        private void CheckIsReady()
        {
            if (PlayController.Instance == null)
                return;

            var arrivals = PlayController.Instance.Arrivals;
            var container = Container;
            var isReady = !string.IsNullOrEmpty(Id) && CardGameManager.Current.Cards.ContainsKey(Id) &&
                          (container == null || transform.parent == container.transform);
            if (isReady || !arrivals.HasStandIn(NetworkManager, Operation))
                WaitForStandIn(false);
            if (!isReady)
                return;

            _isWaitingToBeReady = false;
            arrivals.OnCardReady(this, Operation);
        }

        private void InputZoom(InputAction.CallbackContext context)
        {
            if (EventSystem.current.currentSelectedGameObject != gameObject)
                return;

            RequestZoomOnThis();
        }

        private void RequestZoomOnThis()
        {
            CurrentPointerEventData = null;
            PointerPositions.Clear();
            PointerDragOffsets.Clear();
            if (CardViewer.Instance != null)
                CardViewer.Instance.ZoomOn(this);
        }

        protected override void OnPointerDownPlayable(PointerEventData eventData)
        {
            FinishArriving();
            DidSelectOnDown =
                eventData.button != PointerEventData.InputButton.Middle && eventData.button !=
                                                                        PointerEventData.InputButton.Right
                                                                        && CardViewer.Instance.SelectedCardModel !=
                                                                        this && CardViewer.Instance.WasVisible;
            if (DidSelectOnDown && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject, eventData);
        }

        protected override void OnPointerUpSelectPlayable(PointerEventData eventData)
        {
            if (CurrentPointerEventData == null || CurrentPointerEventData.pointerId != eventData.pointerId ||
                eventData.dragging || eventData.button is PointerEventData.InputButton.Middle)
                return;

            if (!DidSelectOnDown && EventSystem.current.currentSelectedGameObject == gameObject &&
                DefaultAction != null)
                DefaultAction(this);
            else if (PlaceHolder == null)
            {
                if (CardViewer.Instance != null && CardViewer.Instance.Mode == CardViewerMode.Maximal)
                    CardViewer.Instance.Mode = CardViewerMode.Expanded;
                if (!EventSystem.current.alreadySelecting)
                    EventSystem.current.SetSelectedGameObject(gameObject, eventData);
            }
        }

        protected override void OnPointerEnterPlayable(PointerEventData eventData)
        {
            if (CardViewer.Instance == null)
                return;

            if (CardViewer.Instance.CanPreviewOnHover && !CardViewer.Instance.IsVisible
                                            && !(PlayableViewer.Instance != null && PlayableViewer.Instance.IsVisible)
                                            && !CardViewer.Instance.Zoom && !IsAnyDragging && !IsFacedown)
                CardViewer.Instance.PreviewCardModel = this;
        }

        protected override void OnPointerExitPlayable(PointerEventData eventData)
        {
            if (CardViewer.Instance == null)
                return;

            if (CardViewer.Instance.PreviewCardModel == this)
                CardViewer.Instance.HidePreview();
        }

        protected override void OnSelectPlayable(BaseEventData eventData)
        {
            if (CardViewer.Instance != null)
                CardViewer.Instance.SelectedCardModel = this;
            UpdateSelectableHighlight(true);
        }

        protected override void OnDeselectPlayable(BaseEventData eventData)
        {
            if (CardViewer.Instance != null && !CardViewer.Instance.Zoom)
                CardViewer.Instance.IsVisible = false;
            UpdateSelectableHighlight(false);
        }

        public void OnDrop(CardModel cardModel)
        {
            if (cardModel == this || (_placeHolder != null && cardModel == _placeHolder.GetComponent<CardModel>()))
                return;

            // The event system and PostDragPlayable can both deliver the same drop,
            // so a card that has already been stacked must not be stacked again
            if (ToDelete || cardModel.ToDelete)
                return;

            Debug.Log($"Dropped {cardModel.gameObject.name} on {gameObject.name}");

            if (!PlaySettings.AutoStackCards)
            {
                Debug.Log(" Ignoring drop request because PlaySettings.AutoStackCards is false.");
                return;
            }

            if (CgsNetManager.Instance == null || PlayController.Instance == null)
            {
                Debug.LogError(DropErrorMessage);
                CardGameManager.Instance.Messenger.Show(new UiMessage("play.card.drop.error", DropErrorMessage));
                return;
            }

            PlayController.Instance.ShowStacking(cardModel, this);
            var cards = new List<UnityCard> { Value, cardModel.Value };
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewCardStack(PlayController.DefaultStackName, cards,
                    Position, Rotation, !IsFacedown);
            else
                PlayController.Instance.CreateCardStack(PlayController.DefaultStackName, cards, Position, Rotation,
                    !IsFacedown);

            Debug.Log($"OnDrop {cardModel.gameObject.name} on {gameObject.name} delete");
            cardModel.RequestDelete();
            RequestDelete();
        }

        public void OnDrop(CardStack cardStack)
        {
            if (ToDelete || cardStack.ToDelete)
                return;

            var face = CardFace.Of(Value, IsFacedown);
            CardFlight.Launch(CardFlightEnd.At(transform), CardFlightEnd.OnStack(cardStack), face, face);
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.AnnounceMotion(this, CardMotionEnd.Of(this),
                    CardMotionEnd.Of(cardStack), cardStack);
            cardStack.RequestInsert(0, Id);
            RequestDelete();
        }

        public static CardModel CreateDrag(PointerEventData eventData, GameObject gameObject, Transform transform,
            UnityCard value, bool isFacedown, bool isCardShared, CardZone placeHolderCardZone = null)
        {
            var source = transform.GetComponent<CgsNetPlayable>();
            var position = transform.position;
            var newGameObject = Instantiate(gameObject, position, transform.rotation,
                CardGameManager.Instance.CardCanvas.transform);
            eventData.pointerPress = newGameObject;
            eventData.pointerDrag = newGameObject;
            var cardModel = newGameObject.GetOrAddComponent<CardModel>();
            cardModel.Visibility.blocksRaycasts = false;
            cardModel.Visibility.alpha = 1;
            cardModel.HighlightMode = HighlightMode.Off;
            cardModel.Value = value;
            cardModel.IsCardShared = isCardShared;
            cardModel.IsFacedown = isFacedown;
            if (source is CardStack)
                cardModel._origin = CardMotionEnd.Of(source);
            else if (source is CardModel sourceCard)
            {
                cardModel._origin = sourceCard._origin;
                cardModel._isOriginPrivate = sourceCard._isOriginPrivate;
            }
            cardModel.PlaceHolderCardZone = placeHolderCardZone;
            cardModel.DoesCloneOnDrag = false;
            cardModel.PointerDragOffsets[eventData.pointerId] = (Vector2)position - eventData.position;
            cardModel.OnBeginDrag(eventData);
            return cardModel;
        }

        protected override bool PreBeginDrag(PointerEventData eventData)
        {
            if (IsMovePending)
                return true;

            if (ParentCardZone != null)
                RecordOrigin();

            if (DoesCloneOnDrag)
            {
                if (!(Container != null && Container.transform == transform.parent) && IsSpawned)
                    MyNetworkObject.Despawn(false);
                CreateDrag(eventData, gameObject, transform, Value, IsFacedown, IsCardShared);
                RemovePointer(eventData);
                return true;
            }

            DidDrag = true;
            EventSystem.current.SetSelectedGameObject(null, eventData);
            return false;
        }

        protected override void OnBeginDragPlayable(PointerEventData eventData)
        {
            if (CardViewer.Instance != null)
                CardViewer.Instance.HidePreview();

            if (LacksOwnership)
            {
                if (CanRequestOwnership)
                    RequestChangeOwnership();
            }
            else
                ActOnDrag();
        }

        protected override void OnEndDragPlayable(PointerEventData eventData)
        {
            if (!LacksOwnership)
                ActOnDrag();
        }

        protected override void PostDragPlayable(PointerEventData eventData)
        {
            if (IsProcessingSecondaryDragAction)
            {
                Debug.Log("PostDragPlayable::IsProcessingSecondaryDragAction");
                return;
            }

            // A drop that the event system already delivered has consumed this card
            if (ToDelete)
                return;

            if (DropTarget != null && DropTarget.gameObject != gameObject)
            {
                var dropTargetCardModel = DropTarget.GetComponent<CardModel>();

                if (Visibility.blocksRaycasts && ParentCardZone != null && ParentCardZone.Type == CardZoneType.Area
                    || PlaceHolderCardZone != null && PlaceHolderCardZone.Type == CardZoneType.Area
                    || dropTargetCardModel != null && dropTargetCardModel.ParentCardZone != null &&
                    dropTargetCardModel.ParentCardZone.Type == CardZoneType.Area)
                {
                    var hits = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(eventData, hits);
                    var isPointerOverDropTarget = hits.Any(hit => hit.gameObject == DropTarget.gameObject);
                    if (isPointerOverDropTarget)
                    {
                        DropTarget.OnDrop(eventData);

                        var cardScrollArea = DropTarget.GetComponent<CardScrollArea>();
                        var shouldDeleteOnDropTarget = PlaySettings.AutoStackCards || dropTargetCardModel == null;

                        if (cardScrollArea != null)
                        {
                            Debug.Log("PostDragPlayable::cardScrollArea");
                        }
                        else if (shouldDeleteOnDropTarget)
                        {
                            Debug.Log("PostDragPlayable::shouldDeleteOnDropTarget");
                            RequestDelete();
                            return;
                        }
                    }
                }

                if (dropTargetCardModel != null && dropTargetCardModel.ParentCardZone != null &&
                    dropTargetCardModel.ParentCardZone.Type == CardZoneType.Area)
                {
                    PlaceHolderCardZone = dropTargetCardModel.ParentCardZone;
                    PlaceHolderCardZone.UpdateLayout(PlaceHolder, transform.position);
                }
            }

            if (DropTarget == null && ParentCardZone == null && PlaceHolderCardZone == null &&
                CgsNetManager.Instance != null && PlayController.Instance != null)
            {
                PlaceHolderCardZone = PlayController.Instance.PlayAreaCardZone;
                PlaceHolderCardZone.UpdateLayout(PlaceHolder, transform.position);
            }

            var placeHolder = PlaceHolder != null ? PlaceHolder.GetComponent<CardPlaceHolder>() : null;
            var captureRow = default(CardZone);
            var capturePosition = Vector3.zero;
            var isCaptured = placeHolder != null &&
                             placeHolder.TryGetCaptureRow(out captureRow, out capturePosition);
            DropTarget = null;
            // The row would capture this card once it lands on the table, so move it straight there
            if (isCaptured)
            {
                PlaceHolderCardZone = captureRow;
                captureRow.UpdateLayout(PlaceHolder, capturePosition);
            }

            if (PlaceHolder != null)
                IsMovingToPlaceHolder = true;
            else if (ParentCardZone == null)
            {
                Debug.LogWarning($"PostDragPlayable Lost PlaceHolder and ParentCardZone for {gameObject.name}!");
                RecoverLostPlaceholder();
            }
            else if (ParentCardZone.Type == CardZoneType.Area)
                SnapToGrid();
        }

        public static CardModel GetPointerDrag(PointerEventData eventData)
        {
            return eventData.pointerDrag == null ? null : eventData.pointerDrag.GetComponent<CardModel>();
        }

        protected override void ActOnDrag()
        {
            UpdatePosition();
            if (SecondaryDragAction != null && IsProcessingSecondaryDragAction)
                SecondaryDragAction();
        }

        public override void SnapToGrid()
        {
            if (ToDelete)
                return;

            var gridPosition = CalculateGridPosition();

            // Grid positions are local to the play area, so only cards in the play area can be compared to siblings
            if (PlaySettings.AutoStackCards && PlayController.Instance != null &&
                PlayController.Instance.PlayAreaCardZone.transform == transform.parent)
            {
                switch (FindAutoStackTarget(gridPosition))
                {
                    case CardModel siblingCardModel:
                        PlayController.Instance.ShowStacking(this, siblingCardModel);
                        var cards = new List<UnityCard> { siblingCardModel.Value, Value };
                        if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline &&
                            CgsNetManager.Instance.LocalPlayer != null)
                            CgsNetManager.Instance.LocalPlayer.RequestNewCardStack(PlayController.DefaultStackName,
                                cards, siblingCardModel.Position, siblingCardModel.Rotation,
                                !siblingCardModel.IsFacedown);
                        else
                            PlayController.Instance.CreateCardStack(PlayController.DefaultStackName,
                                cards, siblingCardModel.Position, siblingCardModel.Rotation,
                                !siblingCardModel.IsFacedown);
                        siblingCardModel.RequestDelete();
                        RequestDelete();
                        return;
                    case CardStack siblingCardStack:
                        siblingCardStack.OnDrop(this);
                        RequestDelete();
                        return;
                }
            }

            base.SnapToGrid();
        }

        /// <summary>
        /// Finds the card or stack in the play area that this card stacks with when it snaps to the grid position.
        /// </summary>
        internal CgsNetPlayable FindAutoStackTarget(Vector2 gridPosition)
        {
            var playAreaTransform = PlayController.Instance.PlayAreaCardZone.transform;
            for (var i = 0; i < playAreaTransform.childCount; i++)
            {
                var siblingTransform = playAreaTransform.GetChild(i);
                if (siblingTransform == transform)
                    continue;

                if (siblingTransform.TryGetComponent<CgsNetPlayable>(out var sibling) &&
                    sibling is CardModel or CardStack &&
                    Vector2.Distance(sibling.SettledLocalPosition, gridPosition) <= 0.1f)
                    return sibling;
            }

            return null;
        }

        protected override void UpdatePosition()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (SecondaryDragAction != Rotate && IsProcessingSecondaryDragAction)
                return;
#else
            if (Mouse.current != null && (Mouse.current.rightButton.isPressed
                                          || Mouse.current.rightButton.wasReleasedThisFrame
                                          || Mouse.current.middleButton.isPressed
                                          || Mouse.current.middleButton.wasReleasedThisFrame))
                return;
#endif

            if (PointerPositions.Count == 0)
                return;

            if (DropTarget == null && PlaceHolder == null && ParentCardZone == null)
                HighlightMode = HighlightMode.Warn;
            else if (CurrentDragPhase != DragPhase.End)
                HighlightMode = HighlightMode.Authorized;
            else
                HighlightMode = HighlightMode.Off;

            var targetPosition =
                UnityExtensionMethods.UnityExtensionMethods.CalculateMean(PointerPositions.Values.ToList());
            targetPosition +=
                UnityExtensionMethods.UnityExtensionMethods.CalculateMean(PointerDragOffsets.Values.ToList());

            var rectTransform = (RectTransform)transform;
            if (ParentCardZone != null)
                UpdateCardZonePosition(targetPosition);
            else if (!IsStatic)
                rectTransform.position = targetPosition;

            if (IsStatic)
                return;

            if (DropTarget != null && DropTarget.IsBlocker && DropTarget.gameObject != gameObject
                && ParentCardZone != null)
                ParentToCanvas(targetPosition);

            // Check for card zones
            if (PlayController.Instance != null && ParentCardZone == PlayController.Instance.PlayAreaCardZone &&
                PlaceHolderCardZone == null)
            {
                foreach (var cardZone in PlayController.Instance.AllCardZones)
                {
                    if (cardZone == PlayController.Instance.PlayAreaCardZone)
                        continue;
                    if (RectTransformUtility.RectangleContainsScreenPoint((RectTransform)cardZone.transform,
                            CurrentPointerEventData.position))
                        PlaceHolderCardZone = cardZone;
                }
            }
            else if (PlaceHolderCardZone != null && PlayController.Instance != null
                     && PlaceHolderCardZone.transform.parent == PlayController.Instance.PlayAreaCardZone.transform
                     && !RectTransformUtility.RectangleContainsScreenPoint(
                         (RectTransform)PlaceHolderCardZone.transform,
                         CurrentPointerEventData.position))
                PlaceHolderCardZone = null;
            // end check

            // The play area gets no new pointer enter when the pointer leaves a card zone inside of it, even if the
            // pointer goes straight to a card or stack
            if (PlaceHolderCardZone == null && ParentCardZone == null && PlayController.Instance != null &&
                (DropTarget == null ||
                 DropTarget.transform.IsChildOf(PlayController.Instance.PlayAreaCardZone.transform)) &&
                CurrentPointerEventData.hovered.Contains(PlayController.Instance.PlayAreaCardZone.gameObject))
                PlaceHolderCardZone = PlayController.Instance.PlayAreaCardZone;

            if (!ResolveDropRow(CurrentPointerEventData) && PlaceHolderCardZone != null)
                PlaceHolderCardZone.UpdateLayout(PlaceHolder, targetPosition);

            if (IsSpawned && IsOwner)
                RequestUpdatePosition(rectTransform.localPosition);
        }

        private void UpdateCardZonePosition(Vector2 targetPosition)
        {
            var cardZone = ParentCardZone;
            if (cardZone == null || LacksOwnership)
                return;

            if (!cardZone.DoesImmediatelyRelease && cardZone.Type is CardZoneType.Vertical or CardZoneType.Horizontal)
                cardZone.UpdateScrollRect(CurrentDragPhase, CurrentPointerEventData);
            else if (!IsStatic)
                cardZone.UpdateLayout(transform as RectTransform, targetPosition);

            if (IsStatic)
                return;

            if (cardZone.Type == CardZoneType.Area)
                transform.SetAsLastSibling();

            var zoneCorners = new Vector3[4];
            ((RectTransform)cardZone.transform).GetWorldCorners(zoneCorners);
            var isOutYBounds = targetPosition.y < zoneCorners[0].y || targetPosition.y > zoneCorners[1].y;
            var isOutXBounds = targetPosition.x < zoneCorners[0].x || targetPosition.y > zoneCorners[2].x;
            if ((cardZone.DoesImmediatelyRelease && !IsProcessingSecondaryDragAction)
                || (cardZone.Type == CardZoneType.Vertical && isOutXBounds)
                || (cardZone.Type == CardZoneType.Horizontal && isOutYBounds)
                || cardZone.Type == CardZoneType.Area)
            {
                if (cardZone.Type == CardZoneType.Area && PlaceHolderCardZone == null)
                    PlaceHolderCardZone = cardZone;

                ParentToCanvas(targetPosition);
            }
        }

        public void UpdateParentCardZoneScrollRect()
        {
            var cardZone = ParentCardZone;
            if (cardZone != null)
                cardZone.UpdateScrollRect(CurrentDragPhase, CurrentPointerEventData);
        }

        public bool MoveToOverlappingCardZone()
        {
            if (IsStatic || ToDelete || IsMovingToPlaceHolder || PlaceHolderCardZone != null)
                return false;

            if (PlayController.Instance == null ||
                PlayController.Instance.PlayAreaCardZone.transform != transform.parent)
                return false;

            // For spawned cards, only the owner moves the card, and the move syncs through MoveCardToServer
            if (IsSpawned && !IsOwner)
                return false;

            var cardZone = PlayController.Instance.FindCardZoneAt(transform.position);
            if (cardZone == null)
                return false;

            PlaceHolderCardZone = cardZone;
            cardZone.UpdateLayout(PlaceHolder, transform.position);
            IsMovingToPlaceHolder = true;
            return true;
        }

        private void UpdateCheckForPlaceHolder()
        {
            if (ParentCardZone != null || CurrentDragPhase != DragPhase.End)
                return;

            if (PlaceHolder == null)
            {
                Debug.LogWarning("UpdateCheckForPlaceHolder: PlaceHolder == null");
                RecoverLostPlaceholder();
            }

            IsMovingToPlaceHolder = true;
        }

        // The table can scroll or zoom under a card that is held still, and the drop goes by where the card is held
        private void UpdateHeldPlaceHolder()
        {
            if (CurrentDragPhase == DragPhase.Drag && PointerPositions.Count > 0 && !IsMovingToPlaceHolder &&
                ParentCardZone == null && PlaceHolder != null && PlayController.Instance != null &&
                PlaceHolder.IsChildOf(PlayController.Instance.PlayAreaCardZone.transform))
                PlaceHolderCardZone.UpdateLayout(PlaceHolder, transform.position);
        }

        private void UpdateForMovingToPlaceHolder()
        {
            if (!IsMovingToPlaceHolder)
                return;

            if (PlaceHolder == null)
            {
                FinishMovingToPlaceHolder();
                return;
            }

            // A new placeholder in a row has no place until the row is laid out
            if (_moveProgress <= 0 && PlaceHolderCardZone.Type != CardZoneType.Area)
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)PlaceHolderCardZone.transform);
            var landing = PlaceHolder.GetComponent<CardPlaceHolder>().Landing;
            _moveProgress += Time.deltaTime / CardFlight.Duration;
            if (_moveProgress >= 1 || _moveStart.IsSameAs(landing))
            {
                FinishMovingToPlaceHolder();
                return;
            }

            FinishFlipAnimation();
            _moveStart.EaseTo(landing, _moveProgress).ApplyTo(transform);
        }

        private void RecoverLostPlaceholder()
        {
            if (PlayController.Instance == null)
            {
                Debug.LogWarning("RecoverLostPlaceholder: PlayController.Instance == null");
                RequestDelete();
                return;
            }

            PlaceHolderCardZone = PlayController.Instance.PlayAreaCardZone;
            if (!Vector2.zero.Equals(Position))
                PlaceHolder.localPosition = Position;
        }

        private void FinishMovingToPlaceHolder()
        {
            if (PlaceHolder == null)
            {
                Debug.LogWarning($"FinishMovingToPlaceHolder Lost PlaceHolder for {gameObject.name}!");
                RecoverLostPlaceholder();
                if (PlaceHolder == null)
                {
                    IsMovingToPlaceHolder = false;
                    return;
                }
            }

            var previousParentCardZone = ParentCardZone;
            var cachedTransform = transform;
            // The card was shown as it will be after it lands, but it has to land where and how it was dropped
            if (IsMovingToPlaceHolder)
                cachedTransform.SetPositionAndRotation(PlaceHolder.position, _moveStart.Rotation);
            cachedTransform.SetParent(PlaceHolder.parent);
            cachedTransform.SetSiblingIndex(PlaceHolder.GetSiblingIndex());
            cachedTransform.localScale = Vector3.one;
            // A table hosted later sends each card's container to joining players, so keep it in step with the zone
            if (!IsSpawned && ParentCardZone != null)
                Container = ParentCardZone.gameObject;

            // The move is over before the zones are notified, since their add behaviors,
            // like capture into an overlapping card zone, may start a new move
            PlaceHolderCardZone = null;
            Visibility.blocksRaycasts = true;
            IsMovingToPlaceHolder = false;

            // It is already shown where it lands
            _isLanding = true;
            if (previousParentCardZone != null)
                previousParentCardZone.OnRemove(this);
            if (ParentCardZone != null)
                ParentCardZone.OnAdd(this);
            _isLanding = false;
            _origin = null;
            LastSharedPose = null;
        }

        private bool _isLanding;

        protected override bool IsPositionInstant => _isLanding;

        private void ParentToCanvas(Vector3 targetPosition)
        {
            Debug.Log($"ParentToCanvas {gameObject.name}");

            var cardDropArea = GetComponent<CardDropArea>();
            if (cardDropArea != null)
                Destroy(cardDropArea);

            var previousParentCardZone = ParentCardZone;
            if (CurrentDragPhase == DragPhase.Drag)
                previousParentCardZone.UpdateScrollRect(DragPhase.End, CurrentPointerEventData);
            transform.SetParent(CardGameManager.Instance.CardCanvas.transform);
            transform.SetAsLastSibling();
            if (previousParentCardZone != null)
                previousParentCardZone.OnRemove(this);
            Visibility.blocksRaycasts = false;
            var rectTransform = (RectTransform)transform;
            rectTransform.anchorMax = 0.5f * Vector2.one;
            rectTransform.anchorMin = 0.5f * Vector2.one;
            rectTransform.pivot = 0.5f * Vector2.one;
            rectTransform.position = targetPosition;
            rectTransform.localScale = Vector3.one;

            CreateDrag(CurrentPointerEventData, gameObject, transform, Value, IsFacedown, IsCardShared, PlaceHolderCardZone);
            // The new card has its own placeholder, while this card may wait for the server to delete it
            if (PlaceHolder != null)
                PlaceHolder.gameObject.SetActive(false);

            if (IsSpawned)
            {
                if (CgsNetManager.Instance.LocalPlayer != null)
                    CgsNetManager.Instance.LocalPlayer.OnLiftedCard();
                DeleteServerRpc(true);
            }
            else
                Destroy(gameObject);
        }

        protected override void OnLifted(ulong clientId)
        {
            if (NetworkManager.ConnectedClients.TryGetValue(clientId, out var client) && client.PlayerObject != null &&
                client.PlayerObject.TryGetComponent<CgsNetPlayer>(out var player))
                player.HoldTableCard(this);
        }

        [PublicAPI]
        public void OnChangeId(CgsNetString oldValue, CgsNetString newValue)
        {
            UnityCard oldCard = null;
            var isFaceFlip = didStart && gameObject.activeInHierarchy && !IsFacedown &&
                             IsFaceFlip(oldValue, newValue, out oldCard);
            if (!isFaceFlip)
                Value.UnregisterDisplay(this);

            _id = newValue;
            if (string.IsNullOrEmpty(_id))
            {
                Debug.LogError($"ERROR: Id for {gameObject.name} changed to unknown card!");
                return;
            }

            if (!CardGameManager.Current.Cards.TryGetValue(_id, out var unityCard) || unityCard == null)
            {
                if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline)
                {
                    // A joining client may not yet have downloaded and loaded the host's card game,
                    // so wait for the card to load and then try again
                    Debug.Log($"CardModel: Waiting for {_id} to load before applying it to {gameObject.name}...");
                    StartCoroutine(WaitToResolveId(_id));
                }
                else
                    Debug.LogError($"ERROR: Id for {gameObject.name} changed to unknown card!");

                return;
            }

            gameObject.name = $"[{_id}] {unityCard.Name}";
            if (isFaceFlip)
                AnimateFlip(() =>
                {
                    oldCard.UnregisterDisplay(this);
                    if (!IsFacedown)
                        Value.RegisterDisplay(this);
                });
            else if (!IsFacedown)
                unityCard.RegisterDisplay(this);
            // Refresh a viewer that shows this card; a viewer that does not exist yet shows nothing
            var cardViewer = CardViewer.Existing;
            if (cardViewer == null)
                return;
            if (cardViewer.IsVisible && cardViewer.SelectedCardModel == this)
                cardViewer.SelectedCardModel = this;
            if (cardViewer.PreviewCardModel == this)
                cardViewer.PreviewCardModel = this;
        }

        private static bool IsFaceFlip(string oldId, string newId, out UnityCard oldCard)
        {
            oldCard = null;
            if (string.IsNullOrEmpty(oldId) || string.IsNullOrEmpty(newId) || oldId.Equals(newId))
                return false;
            if (!CardGameManager.Current.Cards.TryGetValue(oldId, out oldCard) || oldCard == null)
                return false;
            if (!CardGameManager.Current.Cards.TryGetValue(newId, out var newCard) || newCard == null)
                return false;
            return newId.Equals(oldCard.BackFaceId) || oldId.Equals(newCard.BackFaceId);
        }

        private IEnumerator WaitToResolveId(string cardId)
        {
            while (cardId.Equals(_id) && !CardGameManager.Current.Cards.ContainsKey(cardId))
                yield return null;

            if (cardId.Equals(_id))
                OnChangeId(_id, _id);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetIsFacedownServerRpc(bool isFacedown, RpcParams rpcParams = default)
        {
            TraceServerAction("card-flip-received", rpcParams.Receive.SenderClientId);
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CardModel: Rejecting face-down change for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            _isFacedownNetworkVariable.Value = isFacedown;
        }

        [PublicAPI]
        public void OnChangeIsFacedown(bool oldValue, bool newValue)
        {
            _isFacedown = newValue;
            if (oldValue == newValue || !didStart || !gameObject.activeInHierarchy)
                ApplyFacedownDisplay();
            else
                AnimateFlip(ApplyFacedownDisplay);
        }

        private void ApplyFacedownDisplay()
        {
            if (!IsFacedown)
                Value.RegisterDisplay(this);
            else
                Value.UnregisterDisplay(this);
        }

        private void AnimateFlip(Action midpointAction)
        {
            FinishFlipAnimation();
            _flipMidpointAction = midpointAction;
            _flipAnimation = Sequence.Create()
                .Chain(Tween.ScaleX(transform, 0f, FlipHalfDuration))
                .ChainCallback(this, cardModel => cardModel.ApplyFlipMidpoint(), false)
                .Chain(Tween.ScaleX(transform, 1f, FlipHalfDuration));
        }

        private void ApplyFlipMidpoint()
        {
            var midpointAction = _flipMidpointAction;
            _flipMidpointAction = null;
            midpointAction?.Invoke();
        }

        // Interrupted flips must still apply their pending display swap, or the shown face desyncs from state
        private void FinishFlipAnimation()
        {
            if (_flipAnimation.isAlive)
                _flipAnimation.Stop();
            ApplyFlipMidpoint();
        }

        public override void PromptDelete()
        {
            CardGameManager.Instance.Messenger.Prompt(LocalizedDeletePrompt, RequestDelete);
        }

        public override void OnDestroy()
        {
            if (CardGameManager.IsQuitting)
                return;

            FinishArriving();
            FinishFlipAnimation();
            Value.UnregisterDisplay(this, false);
            if (PlaceHolder != null)
                Destroy(PlaceHolder.gameObject);

            base.OnDestroy();
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.ViewerZoom).performed -= InputZoom;
        }
    }
}
