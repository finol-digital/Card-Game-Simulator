/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using Cgs.GameContent;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cgs.CardGameView.Viewer;
using Cgs.Decks;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityExtensionMethods;
using Random = System.Random;

namespace Cgs.CardGameView.Multiplayer
{
    [NoAutoStaticsCleanup]
    public static class ThreadSafeRandom
    {
        [ThreadStatic] private static Random _local;

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _local = null;
#if CGS_DEMO || UNITY_EDITOR
            ShuffleIndex = null;
#endif
        }

#if CGS_DEMO || UNITY_EDITOR
        [field: ThreadStatic]
        public static Func<int, int> ShuffleIndex { get; set; }
#endif

        private static Random ThisThreadsRandom => _local ??= new Random(
            unchecked(Environment.TickCount * 31 + Thread
                .CurrentThread.ManagedThreadId));

        public static void Shuffle<T>(this IList<T> list)
        {
            var n = list.Count;
            while (n > 1)
            {
                n--;
#if CGS_DEMO || UNITY_EDITOR
                var k = ShuffleIndex?.Invoke(n + 1) ?? ThisThreadsRandom.Next(n + 1);
#else
                var k = ThisThreadsRandom.Next(n + 1);
#endif
                (list[k], list[n]) = (list[n], list[k]);
            }
        }
    }

    public class CardStack : CgsNetPlayable, ICardDisplay, ICardPresentationDisplay, ICardDropHandler, IStackDropHandler, ICardContainer
    {
        private const float DragHoldTime = 0.5f;
        public const string ShuffleText = "Shuffled!";
        public const string SaveText = "Saved";

        private const string SaveDelimiter = "_";

        public string ShufflePrompt => $"Shuffle {deckLabel.text}?";
        public string SavePrompt => $"Save {deckLabel.text}?";
        public override string DeletePrompt => $"Delete {deckLabel.text}?";
        protected override UiMessage LocalizedDeletePrompt => GameContentMessage.Create(CardGameManager.Current,
            display => UiMessage.With("play.delete.named", "Delete " + ResolveDisplayName(display) + "?",
                ("name", ResolveDisplayName(display))));

        private bool IsDraggingCard => HoldTime < DragHoldTime && PointerPositions.Count == 1 &&
                                       CurrentPointerEventData != null &&
                                       CurrentPointerEventData.button != PointerEventData.InputButton.Middle &&
                                       CurrentPointerEventData.button != PointerEventData.InputButton.Right
                                       || PointerPositions.Count > 1;

        private bool IsDraggingStack => HoldTime >= DragHoldTime || CurrentPointerEventData is
            {button: PointerEventData.InputButton.Middle};

        protected override bool IsProcessingSecondaryDragAction =>
            !IsDraggingStack && base.IsProcessingSecondaryDragAction;

        protected override bool CanClientRequestOwnedObject => true;

        protected override bool IsAdditionalClientAuthorized(ulong clientId) => true;

        // Offline (single-player) stacks keep all of their state locally, since there is nothing to sync
        private static bool IsOnline => CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline;

        // Only a spawned stack can be referenced on the server; any other stack is acted on locally
        private bool CanRequestFromServer => IsSpawned && IsOnline && CgsNetManager.Instance.LocalPlayer != null;

        [SerializeField] GameObject stackViewerPrefab;
        [SerializeField] GameObject cardModelPrefab;

        [SerializeField] Text deckLabel;
        [SerializeField] Text countLabel;
        [SerializeField] Text actionLabel;
        [SerializeField] Image topCard;

        public Text DeckLabel => deckLabel;

        public string Name
        {
            get => IsSpawned ? _nameNetworkVariable.Value : _name;
            set
            {
                var oldValue = Name;
                _name = value;
                if (IsSpawned)
                    _nameNetworkVariable.Value = value;
                if (!IsSpawned || oldValue == value)
                    OnChangeName(oldValue, _name);
            }
        }

        private string _name = string.Empty;
        private NetworkVariable<CgsNetString> _nameNetworkVariable;

        private GameContentLabel _contentLabel;
        private UnityCardGame _contentLabelGame;
        private long _contentLabelGeneration;
        public GameContentLabel ContentLabel
        {
            get
            {
                if (_contentLabelGame != CardGameManager.Current || _contentLabelGame == null)
                    return null;
                if (_contentLabel != null && _contentLabelGeneration != _contentLabelGame.DefinitionGeneration)
                {
                    _contentLabelGeneration = _contentLabelGame.DefinitionGeneration;
                    if (!_contentLabel.IsValid(_contentLabelGame, Name))
                        _contentLabel = null;
                }
                return _contentLabel;
            }
        }
        public string DisplayName => ResolveDisplayName(GameContentPresentation.Context(CardGameManager.Current));
        public string ResolveDisplayName(LocalizationContext context) =>
            ContentLabel != null && ContentLabel.Key == Name ? ContentLabel.Resolve(context, Name) : Name;
        public override string ViewValue => DisplayName;

        public void SetContentLabel(GameContentLabel label)
        {
            _contentLabelGame = CardGameManager.Current;
            _contentLabelGeneration = _contentLabelGame?.DefinitionGeneration ?? -1;
            _contentLabel = label?.IsValid(_contentLabelGame, Name) == true
                ? new GameContentLabel { Kind = label.Kind, Key = label.Key } : null;
            GameContentText.Set(deckLabel, CardGameManager.Current, ResolveDisplayName);
        }

        [NotNull]
        public IReadOnlyList<UnityCard> Cards
        {
            get
            {
                if (!IsOnline)
                    return _cards;

                _cards = new List<UnityCard>();
                foreach (var cardId in _cardIds)
                    _cards.Add(LookupCard(cardId));
                return _cards;
            }
            set
            {
                _cards = new List<UnityCard>();
                foreach (var unityCard in value)
                    _cards.Add(unityCard);

                if (!IsOnline)
                    return;

                if (!CgsNetManager.Instance.IsConnectedClient || IsOwner)
                {
                    _cardIds.Clear();
                    foreach (var card in value.Select(card => card.Id).ToArray())
                        _cardIds.Add(card);
                }
                else
                    UpdateCardsServerRpc(value.Select(card => (CgsNetString) card.Id).ToArray());
            }
        }

        /// <returns>The IDs of the cards from the bottom up, even of cards that this game does not have.</returns>
        public List<string> GetCardIds()
        {
            if (!IsOnline)
                return _cards.Select(card => card.Id).ToList();

            var cardIds = new List<string>(_cardIds.Count);
            foreach (var cardId in _cardIds)
                cardIds.Add(cardId);
            return cardIds;
        }

        // Cards rebuilds its list while online, so this is the cheaper check
        public bool HasCards => IsOnline ? _cardIds.Count > 0 : _cards.Count > 0;

        private List<UnityCard> _cards = new();
        private NetworkList<CgsNetString> _cardIds;

        private NetworkVariable<CgsNetString> _actionText;
        private string _presentedAction;
        private NetworkVariable<float> _actionTime;

        public bool IsDeckShared
        {
            get => IsSpawned ? _isDeckSharedNetworkVariable.Value : _isDeckShared;
            set
            {
                _isDeckShared = value;
                if (IsSpawned && IsServer)
                    _isDeckSharedNetworkVariable.Value = value;
            }
        }

        private bool _isDeckShared;
        private NetworkVariable<bool> _isDeckSharedNetworkVariable;

        private UnityCard TopCard
        {
            get
            {
                var cards = Cards;
                return cards.Count > 0 ? cards[^1] : null;
            }
        }

        public UnityCard FaceupTopCard => IsTopFaceup ? TopCard : null;

        public Image TopCardImage => topCard;

        public bool IsTopFaceup
        {
            get => _isTopFaceup;
            set
            {
                var oldValue = _isTopFaceup;
                _isTopFaceup = value;
                if (IsSpawned)
                {
                    CgsNetDiagnostics.Record("stack-flip-send", this);
                    SetIsTopFaceupServerRpc(_isTopFaceup);
                }
                else if (oldValue != _isTopFaceup)
                    OnChangeIsTopFaceup(oldValue, _isTopFaceup);
            }
        }

        private bool _isTopFaceup;
        private NetworkVariable<bool> _isTopFaceupNetworkVariable;

        private Sprite CardBackImageSprite
        {
            get
            {
                var backFaceId = Cards.LastOrDefault()?.BackFaceId;
                if (!string.IsNullOrEmpty(backFaceId) &&
                    CardGameManager.Current.CardBackFaceImageSprites.TryGetValue(backFaceId,
                        out var backFaceImageSprite))
                    return backFaceImageSprite;
                return CardGameManager.Current.CardBackImageSprite;
            }
        }

        public StackViewer Viewer { get; private set; }

        protected override void OnAwakePlayable()
        {
            _nameNetworkVariable = new NetworkVariable<CgsNetString>();
            _nameNetworkVariable.OnValueChanged += OnChangeName;

            _cardIds = new NetworkList<CgsNetString>();
            _cardIds.OnListChanged += OnCardsUpdated;

            _actionText = new NetworkVariable<CgsNetString>();
            _actionTime = new NetworkVariable<float>();

            _isDeckSharedNetworkVariable = new NetworkVariable<bool>();

            _isTopFaceupNetworkVariable = new NetworkVariable<bool>();
            _isTopFaceupNetworkVariable.OnValueChanged += OnChangeIsTopFaceup;
        }

        protected override void SeedNetworkStateFromLocal()
        {
            // The stack already shows this state, so seed it without the change callbacks
            _nameNetworkVariable.OnValueChanged -= OnChangeName;
            _nameNetworkVariable.Value = _name;
            _nameNetworkVariable.OnValueChanged += OnChangeName;

            _cardIds.OnListChanged -= OnCardsUpdated;
            _cardIds.Clear();
            foreach (var card in _cards)
                _cardIds.Add(card.Id);
            _cardIds.OnListChanged += OnCardsUpdated;

            _isTopFaceupNetworkVariable.OnValueChanged -= OnChangeIsTopFaceup;
            _isTopFaceupNetworkVariable.Value = _isTopFaceup;
            _isTopFaceupNetworkVariable.OnValueChanged += OnChangeIsTopFaceup;
        }

        protected override void OnNetworkSpawnPlayable()
        {
            _name = _nameNetworkVariable.Value;
            _cards = new List<UnityCard>();
            foreach (var cardId in _cardIds)
                _cards.Add(LookupCard(cardId));
            if (HasUnresolvedCardIds)
                StartCoroutine(WaitToResolveCardIds());
            if (IsServer)
                _isDeckSharedNetworkVariable.Value = _isDeckShared;
            _isDeckShared = _isDeckSharedNetworkVariable.Value;
            _isTopFaceup = _isTopFaceupNetworkVariable.Value;
            GameContentNetwork.For(NetworkManager)?.Observe(this);
        }

        protected override void OnOwnershipChanged(ulong previous, ulong current)
        {
            base.OnOwnershipChanged(previous, current);
            GameContentNetwork.For(NetworkManager)?.Changed(this);
        }

        // A joining client may spawn card stacks before it finishes downloading and loading the host's card game,
        // in which case card ids will temporarily fail to resolve and should be resolved later
        private static UnityCard LookupCard(string cardId)
        {
            return CardGameManager.Current.Cards.TryGetValue(cardId, out var unityCard) && unityCard != null
                ? unityCard
                : UnityCard.Blank;
        }

        private bool HasUnresolvedCardIds
        {
            get
            {
                foreach (var cardId in _cardIds)
                    if (!CardGameManager.Current.Cards.ContainsKey(cardId))
                        return true;
                return false;
            }
        }

        private IEnumerator WaitToResolveCardIds()
        {
            if (_isResolvingCardIds)
                yield break;

            _isResolvingCardIds = true;
            while (IsSpawned && HasUnresolvedCardIds)
                yield return null;
            _isResolvingCardIds = false;

            if (!IsSpawned)
                yield break;

            Debug.Log($"CardStack: {name} resolved its card ids");
            UnityCard.Blank.UnregisterDisplay(this);
            _cards = new List<UnityCard>();
            foreach (var cardId in _cardIds)
                _cards.Add(LookupCard(cardId));
            SetBackImage();
            if (IsTopFaceup)
                TopCard?.RegisterDisplay(this);
            SyncView();
        }

        private bool _isResolvingCardIds;

        protected override void OnStartPlayable()
        {
            gameObject.GetOrAddComponent<CardDropArea>().DropHandler = this;
            gameObject.GetOrAddComponent<StackDropArea>().DropHandler = this;

            var rectTransform = (RectTransform) transform;
            var cardSize = new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);
            rectTransform.sizeDelta = CardGameManager.PixelsPerInch * cardSize;
            rectTransform.localScale = Vector3.one;
            gameObject.GetOrAddComponent<BoxCollider2D>().size = CardGameManager.PixelsPerInch * cardSize;

            GameContentText.Set(deckLabel, CardGameManager.Current, ResolveDisplayName);
            LocalizedUiText.SetNumber(countLabel, Cards.Count);

            SetBackImage();
            if (IsTopFaceup)
                TopCard?.RegisterDisplay(this);

            // Empty stacks should not persist, but only the authority can delete them
            if (Cards.Count == 0 && (!IsOnline || IsServer))
                RequestDelete();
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
            GameContentImage.Set(topCard, _imageCard.Game, imageSprite != null ? imageSprite : CardBackImageSprite,
                true, "cardImages", _imageCard.Id);
        }

        private void RemoveImageSprite()
        {
            SetBackImage();
        }

        private void SetBackImage()
        {
            var backId = TopCard?.BackFaceId;
            var path = !string.IsNullOrEmpty(backId) ? new[] { "cardBacks", backId } : new[] { "cardBackImageUrl" };
            GameContentImage.Set(topCard, CardGameManager.Current, CardBackImageSprite, true, path);
        }

        protected override void OnUpdatePlayable()
        {
            var isAction = _actionTime.Value > 0;
            if (actionLabel.gameObject.activeSelf != isAction)
            {
                actionLabel.gameObject.SetActive(isAction);
            }
            string action = _actionText.Value;
            if (isAction && _presentedAction != action)
            {
                _presentedAction = action;
                // These existing network tokens remain unchanged on the wire.
                if (action == ShuffleText)
                    LocalizedUiText.Set(actionLabel, new UiMessage("play.stack.shuffled", action));
                else if (action == SaveText)
                    LocalizedUiText.Set(actionLabel, new UiMessage("play.stack.saved", action));
                else
                    LocalizedUiText.SetLiteral(actionLabel, action);
            }

            if (isAction && (!IsOnline || !CgsNetManager.Instance.IsConnectedClient || IsServer))
                _actionTime.Value -= Time.deltaTime;

            if (HoldTime > DragHoldTime)
                HighlightMode = HighlightMode.Authorized;
        }

        protected override void OnPointerEnterPlayable(PointerEventData eventData)
        {
            var cardViewer = CardViewer.Instance;
            if (cardViewer != null && FaceupTopCard != null && cardViewer.CanPreviewOnHover && !cardViewer.IsVisible
                && !(PlayableViewer.Instance != null && PlayableViewer.Instance.IsVisible)
                && !cardViewer.Zoom && !IsAnyDragging)
            {
                cardViewer.PreviewCardStack = this;
                return;
            }

            base.OnPointerEnterPlayable(eventData);
        }

        protected override void OnPointerExitPlayable(PointerEventData eventData)
        {
            base.OnPointerExitPlayable(eventData);
            if (CardViewer.Instance != null && CardViewer.Instance.PreviewCardStack == this)
                CardViewer.Instance.HidePreview();
        }

        protected override void OnPointerUpSelectPlayable(PointerEventData eventData)
        {
            if (CurrentPointerEventData == null || CurrentPointerEventData.pointerId != eventData.pointerId ||
                eventData.dragging ||
                eventData.button is PointerEventData.InputButton.Middle or PointerEventData.InputButton.Right)
                return;

            if (PlaySettings.DoubleClickToViewStacks && EventSystem.current.currentSelectedGameObject == gameObject)
                View();
            else if (!EventSystem.current.alreadySelecting &&
                     EventSystem.current.currentSelectedGameObject != gameObject)
                EventSystem.current.SetSelectedGameObject(gameObject, eventData);
        }

        protected override void OnBeginDragPlayable(PointerEventData eventData)
        {
            if (IsDraggingCard)
                DragCard(eventData);
            else if (LacksOwnership)
            {
                if (CanRequestOwnership)
                    RequestChangeOwnership();
            }
            else
                ActOnDrag();
        }

        protected override void OnDragPlayable(PointerEventData eventData)
        {
            if (IsDraggingCard)
                return;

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
            if (!IsDraggingCard && !LacksOwnership)
                ActOnDrag();
            Visibility.blocksRaycasts = true;
        }

        public static CardStack GetPointerDrag(PointerEventData eventData)
        {
            return eventData.pointerDrag == null ? null : eventData.pointerDrag.GetComponent<CardStack>();
        }

        private void DragCard(PointerEventData eventData)
        {
            var cards = Cards;
            if (cards.Count < 1)
            {
                Debug.LogWarning("Attempted to remove from an empty card stack");
                return;
            }

            var unityCard = cards[^1];
            CardModel.CreateDrag(eventData, cardModelPrefab, transform, unityCard, !IsTopFaceup,
                IsDeckShared, PlayController.Instance.PlayAreaCardZone);
            RemovePointer(eventData);

            if (CanRequestFromServer)
                CgsNetManager.Instance.LocalPlayer.RequestRemoveAt(gameObject, cards.Count - 1);
            else
                OwnerPopCard();
        }

        [PublicAPI]
        public void OnChangeName(CgsNetString oldName, CgsNetString newName)
        {
            _name = newName;
            SetContentLabel(null);
            GameContentNetwork.For(NetworkManager)?.Changed(this);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        // ReSharper disable once ParameterTypeCanBeEnumerable.Local
        private void UpdateCardsServerRpc(CgsNetString[] cardIds, RpcParams rpcParams = default)
        {
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CardStack: Rejecting cards change for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            _cards = new List<UnityCard>();
            _cardIds.Clear();
            foreach (var cardId in cardIds)
            {
                _cards.Add(LookupCard(cardId));
                _cardIds.Add(cardId);
            }

            if (_cardIds.Count == 0)
                RequestDelete();
        }

        private void OnCardsUpdated(NetworkListEvent<CgsNetString> changeEvent)
        {
            _cards = new List<UnityCard>();
            foreach (var cardId in _cardIds)
                _cards.Add(LookupCard(cardId));
            if (HasUnresolvedCardIds)
                StartCoroutine(WaitToResolveCardIds());

            if (IsTopFaceup)
            {
                // Should this be part of SyncView()?
                if (changeEvent.Type.Equals(NetworkListEvent<CgsNetString>.EventType.RemoveAt) &&
                    changeEvent.Index == _cardIds.Count)
                {
                    if (CardGameManager.Current.Cards.TryGetValue(changeEvent.PreviousValue, out var previous))
                        previous.UnregisterDisplay(this);
                    if (_cardIds.Count > 0 &&
                        CardGameManager.Current.Cards.TryGetValue(_cardIds[^1], out var current))
                        current.RegisterDisplay(this);
                }

                if (changeEvent.Type.Equals(NetworkListEvent<CgsNetString>.EventType.Insert) &&
                    changeEvent.Index == _cardIds.Count - 1)
                {
                    if (_cardIds.Count > 1 &&
                        CardGameManager.Current.Cards.TryGetValue(_cardIds[^2], out var previous))
                        previous.UnregisterDisplay(this);
                    if (CardGameManager.Current.Cards.TryGetValue(changeEvent.Value, out var current))
                        current.RegisterDisplay(this);
                }
            }

            SyncView();
        }

        private void SyncView()
        {
            LocalizedUiText.SetNumber(countLabel, Cards.Count);
            if (Viewer != null)
                Viewer.Sync(this);
        }

        public void OnDrop(CardModel cardModel)
        {
            // The event system and PostDragPlayable can both deliver the same drop,
            // so a card that has already been added to a stack must not be added again
            if (ToDelete || cardModel.ToDelete)
                return;

            cardModel.ShowStacking(this, CardFlightEnd.OnStack(this), CardMotionEnd.Of(this));
            cardModel.PlaceHolderCardZone = null;
            RequestInsert(Cards.Count, cardModel.Id);
            cardModel.RequestDelete();
        }

        public void OnDrop(CardStack cardStack)
        {
            if (ToDelete || cardStack.ToDelete)
                return;

            var cards = Cards;
            ShowJoining(cardStack);
            for (var i = cards.Count - 1; i >= 0; i--)
                cardStack.RequestInsert(0, cards[i].Id);
            RequestDelete();
        }

        // One image stands for all of the cards
        private void ShowJoining(CardStack cardStack)
        {
            var face = CardFace.Of(TopCard, !IsTopFaceup);
            CardFlight.Launch(CardFlightEnd.At(transform), CardFlightEnd.OnStack(cardStack), face, face);
            if (IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.AnnounceMotion(this, CardMotionEnd.Of(this),
                    CardMotionEnd.Of(cardStack), cardStack);
        }

        public void AddCard(Card card)
        {
            RequestInsert(Cards.Count, card.Id);
        }

        public void RequestInsert(int index, string cardId)
        {
            if ((LacksOwnership || !IsServer) && CanRequestFromServer)
                CgsNetManager.Instance.LocalPlayer.RequestInsert(gameObject, index, cardId);
            else
                OwnerInsert(index, cardId);
        }

        public void OwnerInsert(int index, string cardId)
        {
            Debug.Log($"CardStack: {name} insert {cardId} at {index} of {Cards.Count}");
            var previousTopCard = TopCard;
            _cards.Insert(index, LookupCard(cardId));
            if (IsOnline)
                _cardIds.Insert(index, cardId);
            else
            {
                if (IsTopFaceup && previousTopCard != TopCard)
                {
                    previousTopCard?.UnregisterDisplay(this);
                    TopCard?.RegisterDisplay(this);
                }
                SyncView();
            }
        }

        // A move can arrive after another player has reordered the stack, including duplicate cards.
        public string ContentsVersion => Hash128.Compute(string.Join("|", Cards.Select(card => card.Id))).ToString();

        public bool TryMoveCard(int index, string cardId, string version, Func<UnityCard, bool> addToDestination)
        {
            var cards = Cards;
            if (index < 0 || index >= cards.Count || cards[index].Id != cardId || ContentsVersion != version)
                return false;

            if (!addToDestination(cards[index]))
                return false;

            OwnerRemoveAt(index);
            return true;
        }

        public void RequestRemoveAt(int index)
        {
            if (!IsServer && CanRequestFromServer)
                CgsNetManager.Instance.LocalPlayer.RequestRemoveAt(gameObject, index);
            else
                OwnerRemoveAt(index);
        }

        public string OwnerRemoveAt(int index)
        {
            if (index < 0 || index >= Cards.Count)
                return UnityCard.Blank.Id;
            var previousTopCard = TopCard;
            var cardId = _cards[index].Id;
            _cards.RemoveAt(index);
            if (IsOnline)
                _cardIds.RemoveAt(index);
            else
            {
                if (IsTopFaceup && previousTopCard != TopCard)
                {
                    previousTopCard?.UnregisterDisplay(this);
                    TopCard?.RegisterDisplay(this);
                }
                SyncView();
            }

            if (Cards.Count == 0)
                RequestDelete();

            return cardId;
        }

        public string OwnerPopCard()
        {
            return OwnerRemoveAt(Cards.Count - 1);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SetIsTopFaceupServerRpc(bool isTopFaceup, RpcParams rpcParams = default)
        {
            TraceServerAction("stack-flip-received", rpcParams.Receive.SenderClientId);
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CardStack: Rejecting face-up change for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            _isTopFaceupNetworkVariable.Value = isTopFaceup;
        }

        [PublicAPI]
        public void OnChangeIsTopFaceup(bool oldValue, bool newValue)
        {
            _isTopFaceup = newValue;
            if (IsTopFaceup)
                TopCard?.RegisterDisplay(this);
            else
                TopCard?.UnregisterDisplay(this);
        }

        [UsedImplicitly]
        public void View()
        {
            if (Viewer == null)
                Viewer = Instantiate(stackViewerPrefab, PlayController.Instance.StackViewers)
                    .GetComponent<StackViewer>();
            Viewer.Show(this);
        }

        [UsedImplicitly]
        public void PromptShuffle()
        {
            CardGameManager.Instance.Messenger.Prompt(GameContentMessage.Create(CardGameManager.Current, display => UiMessage.With("play.stack.shuffle",
                "Shuffle " + ResolveDisplayName(display) + "?", ("name", ResolveDisplayName(display)))), Shuffle);
        }

        private void Shuffle()
        {
            if (CanRequestFromServer)
                CgsNetManager.Instance.LocalPlayer.RequestShuffle(gameObject);
            else
                DoShuffle();
        }

        public void DoShuffle()
        {
            if (IsSpawned && !IsServer)
            {
                Debug.LogError("Attempted to shuffle on client!");
                return;
            }

            var cards = Cards.Select(card => card.Id).ToList();
            cards.Shuffle();

            var previousTopCard = TopCard;
            _cards = cards.Select(LookupCard).ToList();

            if (IsOnline)
            {
                // Syncing the card ids updates every client's view of this stack
                _cardIds.Clear();
                foreach (var card in cards)
                    _cardIds.Add(card);
            }
            else
            {
                // Offline stacks have no card ids to sync, so the shuffled result is applied here
                var topCardValue = TopCard;
                if (IsTopFaceup && previousTopCard != topCardValue)
                {
                    previousTopCard?.UnregisterDisplay(this);
                    topCardValue?.RegisterDisplay(this);
                }

                SyncView();
            }

            _actionText.Value = ShuffleText;
            _actionTime.Value = 1;
        }

        [UsedImplicitly]
        public void PromptSave()
        {
            CardGameManager.Instance.Messenger.Prompt(GameContentMessage.Create(CardGameManager.Current, display => UiMessage.With("play.stack.save",
                "Save " + ResolveDisplayName(display) + "?", ("name", ResolveDisplayName(display)))), Save);
        }

        private void Save()
        {
            var unityDeck = new UnityDeck(CardGameManager.Current, Name + SaveDelimiter + DateTime.Now,
                CardGameManager.Current.DeckFileType, Cards);
            try
            {
                if (!Directory.Exists(CardGameManager.Current.DecksDirectoryPath))
                    Directory.CreateDirectory(CardGameManager.Current.DecksDirectoryPath);
                AuthoredDeckFiles.WriteUserFile(CardGameManager.Current, unityDeck.FilePath, unityDeck.ToString());

                _actionText.Value = SaveText;
                _actionTime.Value = 1;
            }
            catch (Exception e)
            {
                Debug.LogError(DeckLoadMenu.DeckSaveErrorMessage + e.Message);
            }
        }

        [UsedImplicitly]
        public void FlipTopFace()
        {
            IsTopFaceup = !IsTopFaceup;
        }

        public override void OnNetworkDespawn()
        {
            GameContentNetwork.For(NetworkManager)?.Despawned(this);
            if (IsServer)
                foreach (var player in FindObjectsByType<CgsNetPlayer>())
                    player.ClearCurrentDeck(NetworkObjectId);
            base.OnNetworkDespawn();
        }

        public override void OnDestroy()
        {
            TopCard?.UnregisterDisplay(this, false);

            if (Viewer != null)
                Viewer.CloseWithoutStack();

            base.OnDestroy();
        }
    }
}
