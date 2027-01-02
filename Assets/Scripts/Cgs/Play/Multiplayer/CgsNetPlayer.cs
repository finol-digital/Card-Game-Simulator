/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using Cgs.GameContent;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Drawer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using Unity.Netcode;
using UnityEngine;

namespace Cgs.Play.Multiplayer
{
    public struct GamePlayZoneParams : INetworkSerializable
    {
        // Public mutable fields are required so Netcode can (de)serialize them by ref,
        // matching the existing DiscoveryResponseData DTO; hence S1104 is not applicable.
#pragma warning disable S1104
        public string Type;
        public string Name;
        public Vector2 Position;
        public Quaternion Rotation;
        public Vector2 Size;
        public string Face;
        public string Action;
        public float DefaultCardRotation;
#pragma warning restore S1104

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Type);
            serializer.SerializeValue(ref Name);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
            serializer.SerializeValue(ref Size);
            serializer.SerializeValue(ref Face);
            serializer.SerializeValue(ref Action);
            serializer.SerializeValue(ref DefaultCardRotation);
        }
    }

    public struct CardSpawnParams : INetworkSerializable
    {
        // Public mutable fields are required so Netcode can (de)serialize them by ref,
        // matching the existing DiscoveryResponseData DTO; hence S1104 is not applicable.
#pragma warning disable S1104
        public string CardId;
        public Vector3 Position;
        public Quaternion Rotation;
        public bool IsFacedown;
        public bool IsCardShared;
        public int SiblingIndex;
        public int Operation;
#pragma warning restore S1104

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref CardId);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
            serializer.SerializeValue(ref IsFacedown);
            serializer.SerializeValue(ref IsCardShared);
            serializer.SerializeValue(ref SiblingIndex);
            serializer.SerializeValue(ref Operation);
        }
    }

    public partial class CgsNetPlayer : NetworkBehaviour
    {
        public const string GameSelectionErrorMessage = "The host has selected a game that is not available!";
        public const string ShareDeckRequest = "Would you like to share the host's deck?";

        public ClientRpcParams OwnerClientRpcParams => new()
        {
            Send = new ClientRpcSendParams
            {
                TargetClientIds = new[] { OwnerClientId }
            }
        };

        public string Name
        {
            get => _name.Value;
            private set => _name.Value = value;
        }

        private NetworkVariable<CgsNetString> _name;

        public int Points
        {
            get => _points.Value;
            private set => _points.Value = value;
        }

        private NetworkVariable<int> _points;

        public NetworkObject CurrentDeck
        {
            get => _currentDeck.Value;
            private set => _currentDeck.Value = value;
        }

        private NetworkVariable<NetworkObjectReference> _currentDeck;

        // True when a current deck reference is set, but its card stack has not (yet) spawned locally
        public bool HasUnresolvedCurrentDeck
        {
            get
            {
                var currentDeckId = _currentDeck.Value.NetworkObjectId;
                return currentDeckId != 0 && currentDeckId != ulong.MaxValue && CurrentDeck == null;
            }
        }

        public bool IsDeckShared
        {
            get => _isDeckShared.Value;
            private set => _isDeckShared.Value = value;
        }

        private NetworkVariable<bool> _isDeckShared;

        private IReadOnlyList<CardStack> CardStacks
        {
            get
            {
                var cardStacks = new List<CardStack>();
                foreach (var cardStack in _cardStacks)
                {
                    var networkObject = (NetworkObject) cardStack;
                    if (networkObject == null)
                        continue;
                    var cardStackObject = networkObject.GetComponent<CardStack>();
                    if (cardStackObject != null)
                        cardStacks.Add(cardStackObject);
                }
                return cardStacks;
            }
        }

        private NetworkList<NetworkObjectReference> _cardStacks;

        public int CurrentHand
        {
            get => _currentHand.Value;
            private set => _currentHand.Value = value;
        }

        private NetworkVariable<int> _currentHand;

        public int SeatIndex => _seatIndex.Value;

        private NetworkVariable<int> _seatIndex;

        // Server-only: lowest seat index that no other player has and that is not kept for a player who left
        private int NextAvailableSeatIndex
        {
            get
            {
                var occupiedSeats = NetworkManager.ConnectedClientsList
                    .Where(client => client.ClientId != OwnerClientId)
                    .Select(client => client.PlayerObject)
                    .Where(playerObject => playerObject != null && playerObject.IsSpawned)
                    .Select(playerObject => playerObject.GetComponent<CgsNetPlayer>())
                    .Where(player => player != null)
                    .Select(player => player.SeatIndex)
                    .ToHashSet();
                var heldSeats = Table != null ? Table.HeldSeats : null;
                var seatIndex = 0;
                while (occupiedSeats.Contains(seatIndex) || (heldSeats?.IsHeld(seatIndex) ?? false))
                    seatIndex++;
                return seatIndex;
            }
        }

        public float DefaultZRotation { get; private set; }

        public Quaternion DefaultRotation => Quaternion.Euler(new Vector3(0, 0, DefaultZRotation));

        /// <summary>How many cards are in the player's current hand.</summary>
        public int HandCount => CurrentHand >= 0 && CurrentHand < _handCards.Count
            ? _handCards[CurrentHand].ToListString().Count
            : 0;

        public string GetHandCount()
        {
            var handCards = HandCards;
            return handCards.Count > 0 && CurrentHand >= 0 && CurrentHand < handCards.Count
                ? handCards[CurrentHand].Count.ToString()
                : string.Empty;
        }

        public IReadOnlyList<IReadOnlyList<UnityCard>> HandCards
        {
            // This getter is slow, so it should be cached when appropriate
            get
            {
                List<IReadOnlyList<UnityCard>> handCards = new();
                foreach (var stringList in _handCards)
                {
                    var cardList = stringList.ToListString().Select(cardId => CardGameManager.Current.Cards[cardId])
                        .ToList();
                    handCards.Add(cardList);
                }

                return handCards;
            }
        }

        private NetworkList<CgsNetStringList> _handCards;

        private NetworkList<CgsNetString> _handNames;

        // A hand changes for its owner before the server knows. The count of those changes that the server has seen
        // arrives together with the hands, so that the owner can tell whether the hands include them.
        private NetworkVariable<int> _seenHandEdits;
        private int _sentHandEdits;

        public bool HasUnconfirmedHandEdits => _sentHandEdits != _seenHandEdits.Value;

        // Written by the owner, since it only shows the other players what the owner is dragging
        private NetworkVariable<CardPlaceHolderState> _placeHolder;

        private CardPlaceHolder _sharedPlaceHolder;
        private CardPlaceHolder _remotePlaceHolder;

        protected void Awake()
        {
            _name = new NetworkVariable<CgsNetString>();
            _points = new NetworkVariable<int>();
            _seatIndex = new NetworkVariable<int>();
            _currentDeck = new NetworkVariable<NetworkObjectReference>();
            _isDeckShared = new NetworkVariable<bool>();
            _cardStacks = new NetworkList<NetworkObjectReference>();
            _currentHand = new NetworkVariable<int>();
            _handCards = new NetworkList<CgsNetStringList>();
            _handNames = new NetworkList<CgsNetString>();
            _seenHandEdits = new NetworkVariable<int>();
            _placeHolder = new NetworkVariable<CardPlaceHolderState>(default, NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Owner);
        }

        protected void Update()
        {
            // A joining player may still be loading the host's game, which changes the available art and resets the
            // play area, so keep a placeholder up to date even while it is held still
            if (IsSpawned && !IsOwner && _placeHolder.Value.IsVisible)
                ShowRemotePlaceHolder(_placeHolder.Value);
        }

        #region StartGame

        public override void OnNetworkSpawn()
        {
            CgsNetDiagnostics.Record("player-spawn", this);
            if (IsServer)
            {
                _seatIndex.Value = NextAvailableSeatIndex;
                _isJoining = !IsOwner;
                Debug.Log($"[CgsNet Player] Assigned seatIndex {_seatIndex.Value} to client {OwnerClientId}");
            }

            if (!GetComponent<NetworkObject>().IsOwner)
            {
                _placeHolder.OnValueChanged += OnPlaceHolderChanged;
                ShowRemotePlaceHolder(_placeHolder.Value);
                return;
            }

            Debug.Log("[CgsNet Player] Starting local player...");
            CgsNetManager.Instance.LocalPlayer = this;
            _currentDeck.OnValueChanged += OnCurrentDeckChanged;
            _handCards.OnListChanged += OnHandCardsChanged;
            _seenHandEdits.OnValueChanged += OnSeenHandEditsChanged;

            if (IsServer)
            {
                AdoptLocalTable();
                RequestNameUpdate(Scoreboard.SavedPlayerName);
                ApplyPlayerTranslationServerRpc();
            }
            else
            {
                PlayController.Instance.DestroyUnspawnedZones();
                RequestCardGameSelection();
            }

            Debug.Log("[CgsNet Player] Started local player!");
        }

        // Hosting can start after the solo player has already used the table, so the host keeps what is on it:
        // the table objects, the current deck, the hands, and the points
        private void AdoptLocalTable()
        {
            var playController = PlayController.Instance;
            foreach (var cardStack in playController.SpawnLocalTable())
                _cardStacks.Add(cardStack.gameObject);
            var currentDeckStack = playController.CurrentDeckStack;
            if (currentDeckStack != null && currentDeckStack.IsSpawned)
                CurrentDeck = currentDeckStack.MyNetworkObject;

            Points = playController.Scoreboard.LocalPoints;

            var hands = playController.Drawer.GetLocalHandCardIds();
            if (hands.Count == 0)
            {
                RequestNewHand(CardDrawer.DefaultHandName);
                return;
            }

            for (var i = 0; i < hands.Count; i++)
            {
                _handCards.Add(CgsNetStringList.Of(hands[i].Select(cardId => (CgsNetString)cardId)));
                _handNames.Add(playController.Drawer.GetLocalHandName(i));
            }

            CurrentHand = Mathf.Clamp(playController.Drawer.SelectedHandIndex, 0, hands.Count - 1);
            // As when a new hand is added, so the drawer syncs later changes to this hand
            playController.Drawer.SelectTab(CurrentHand);
        }

        private void RequestCardGameSelection()
        {
            CgsNetDiagnostics.Record("game-selection-request", this);
            Debug.Log("[CgsNet Player] Requesting game id...");
            SelectCardGameServerRpc();
        }

        [ServerRpc]
        private void SelectCardGameServerRpc()
        {
            Debug.Log("[CgsNet Player] Sending game id...");
            SelectCardGameOwnerClientRpc(CardGameManager.Current.Id,
                CardGameManager.Current.AutoUpdateUrl?.OriginalString, PlayController.Instance.Recorder.TableId,
                OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void SelectCardGameOwnerClientRpc(string gameId, string autoUpdateUrl, string tableId,
            // ReSharper disable once UnusedParameter.Local
            ClientRpcParams clientRpcParams = default)
        {
            Debug.Log($"[CgsNet Player] Game id is {gameId}! Loading game details...");
            _tableId = tableId;
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("game-selection-received", this,
                    $"id={gameId} installed={CardGameManager.Instance.AllCardGames.ContainsKey(gameId)}");
            if (!CardGameManager.Instance.AllCardGames.ContainsKey(gameId))
            {
                if (!Uri.IsWellFormedUriString(autoUpdateUrl, UriKind.Absolute))
                {
                    Debug.LogError(GameSelectionErrorMessage);
                    CardGameManager.Instance.Messenger.Show(new UiMessage("network.game.unavailable", GameSelectionErrorMessage));
                    return;
                }

                StartCoroutine(DownloadGame(autoUpdateUrl));
            }
            else
            {
                CardGameManager.Instance.Select(gameId);
                StartCoroutine(WaitToStartGame());
            }

            RequestNameUpdate(Scoreboard.SavedPlayerName);
        }

        [ServerRpc]
        private void ApplyPlayerRotationServerRpc()
        {
            ApplyPlayerRotationOwnerClientRpc(SeatIndex, OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void ApplyPlayerRotationOwnerClientRpc(int seatIndex, ClientRpcParams clientRpcParams = default)
        {
            DefaultZRotation = CardGameManager.Current.GamePlayPlayerRotations.Count > 0
                ? CardGameManager.Current.GamePlayPlayerRotations[
                    seatIndex % CardGameManager.Current.GamePlayPlayerRotations.Count]
                : 0;
            Debug.Log("[CgsNet Player] Set PlayMat rotation based off seat index: " + DefaultZRotation);
            PlayController.Instance.PlayArea.CurrentRotation = DefaultZRotation;

            ApplyPlayerTranslationServerRpc();
        }

        [ServerRpc]
        private void ApplyPlayerTranslationServerRpc()
        {
            ApplyPlayerTranslationOwnerClientRpc(OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void ApplyPlayerTranslationOwnerClientRpc(ClientRpcParams clientRpcParams = default)
        {
            // A zoomed-in table starts at the player's own edge; otherwise all of it is already in view
            var playArea = PlayController.Instance.PlayArea;
            if (!playArea.IsFitted)
                playArea.verticalNormalizedPosition = 0;
        }

        private IEnumerator DownloadGame(string url)
        {
            Debug.Log($"[CgsNet Player] Downloading game from {url}...");
            yield return CardGameManager.Instance.GetCardGame(url);
            yield return WaitToStartGame();
        }

        private IEnumerator WaitToStartGame()
        {
            // The start decks need the game's cards, which may still be loading
            while (CardGameManager.Current.IsDownloading || !CardGameManager.IsCurrentContentSettled)
                yield return null;

            Debug.Log("[CgsNet Player] Game loaded and ready!");
            CgsNetDiagnostics.Record("game-ready", this);
            RequestSeat();
        }

        private void StartAsNewPlayer()
        {
            // A table that was loaded before joining can have left more
            PlayController.Instance.Drawer.SetTabCount(1);
            switch (CardGameManager.Current.DeckSharePreference)
            {
                case SharePreference.Individual:
                    PlayController.Instance.StartDecks();
                    break;
                case SharePreference.Share:
                    RequestSharedDeck();
                    break;
                case SharePreference.Ask:
                default:
                    CardGameManager.Instance.Messenger.Ask(new UiMessage("network.share.deck", ShareDeckRequest),
                        PlayController.Instance.StartDecks, RequestSharedDeck);
                    break;
            }

            RequestPointsUpdate(CardGameManager.Current.GameStartPointsCount);
            RequestNewHand(CardDrawer.DefaultHandName);
        }

        #endregion

        #region Score

        public void RequestNameUpdate(string playerName)
        {
            UpdateNameServerRpc(playerName);
        }

        [ServerRpc]
        private void UpdateNameServerRpc(string playerName)
        {
            Name = playerName;
        }

        public void RequestPointsUpdate(int points)
        {
            UpdatePointsServerRpc(points);
        }

        [ServerRpc]
        private void UpdatePointsServerRpc(int points)
        {
            Points = points;
        }

        #endregion

        #region Boards

        public void RequestNewBoard(string gameBoardId, Vector2 size, Vector2 position)
        {
            CreateBoardServerRpc(gameBoardId, size, position);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void CreateBoardServerRpc(string gameBoardId, Vector2 size, Vector2 position)
        {
            PlayController.Instance.CreateBoard(gameBoardId, size, position);
        }

        #endregion

        #region CardStacks

        public void RequestNewDeck(string deckName, IEnumerable<UnityCard> cards, Vector2 position, bool isFaceup, GameContentLabel label = null)
        {
            Debug.Log($"[CgsNet Player] Requesting new deck {deckName}...");
            var ids = cards.Select(card => (CgsNetString)card.Id).ToArray();
            if (GameContentNetwork.Current?.TryCreate(this, deckName, ids, true, position, DefaultRotation,
                    new CardStackCreationOptions
                    {
                        IsFaceup = isFaceup, AutoStackCards = PlaySettings.AutoStackCards, Label = label
                    }) == true)
                return;
            CreateCardStackServerRpc(deckName, ids, true, position, DefaultRotation, isFaceup, PlaySettings.AutoStackCards);
        }

        public void RequestSetCurrentDeck(NetworkObject deck)
        {
            // Drawing the last card can remove a stack before its dropdown refreshes.
            // A null reference remains valid for explicitly clearing the selection.
            if (deck != null && !deck.IsSpawned)
                return;

            Debug.Log("[CgsNet Player] Requesting set current deck...");
            SetCurrentDeckServerRpc(deck);
        }

        [ServerRpc]
        private void SetCurrentDeckServerRpc(NetworkObjectReference deck)
        {
            Debug.Log("[CgsNet Player] Setting current deck!");
            CurrentDeck = deck;
        }

#pragma warning disable S2325
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void OnCurrentDeckChanged(NetworkObjectReference previousValue, NetworkObjectReference newValue)
#pragma warning restore S2325
        {
            if (PlayController.Instance != null && PlayController.Instance.Drawer != null)
                PlayController.Instance.Drawer.RefreshCardStackDropdown();
        }

        // Server-only: un-references a despawning card stack, so the current deck does not go permanently stale
        public void ClearCurrentDeck(ulong despawnedNetworkObjectId)
        {
            if (IsServer && _currentDeck.Value.NetworkObjectId == despawnedNetworkObjectId)
                CurrentDeck = null;
        }

        public void RequestNewCardStack(string stackName, IEnumerable<UnityCard> cards, Vector2 position,
            Quaternion rotation, bool isFaceup, GameContentLabel label = null)
        {
            Debug.Log($"[CgsNet Player] Requesting new card stack {stackName}...");
            var ids = cards.Select(card => (CgsNetString)card.Id).ToArray();
            if (GameContentNetwork.Current?.TryCreate(this, stackName, ids, false, position, rotation,
                    new CardStackCreationOptions
                    {
                        IsFaceup = isFaceup, AutoStackCards = PlaySettings.AutoStackCards, Label = label
                    }) == true)
                return;
            CreateCardStackServerRpc(stackName, ids, false, position, rotation, isFaceup, PlaySettings.AutoStackCards);
        }

        [ServerRpc]
        // ReSharper disable once ParameterTypeCanBeEnumerable.Local
        private void CreateCardStackServerRpc(string stackName, CgsNetString[] cardIds, bool isDeck, Vector2 position,
            Quaternion rotation, bool isFaceup, bool autoStackCards)
        {
            CreateCanonicalStack(stackName, cardIds, isDeck, position, rotation,
                new CardStackCreationOptions { IsFaceup = isFaceup, AutoStackCards = autoStackCards });
        }

        internal CardStack CreateCanonicalStack(string stackName, CgsNetString[] cardIds, bool isDeck, Vector2 position,
            Quaternion rotation, CardStackCreationOptions options)
        {
            if (!IsServer)
                throw new InvalidOperationException("Only the server creates replicated stacks.");
            Debug.Log($"[CgsNet Player] Creating new card stack {stackName}...");
            // This owner-only RPC can only be requested by this player's OwnerClientId.
            var cardStack = PlayController.Instance.CreateCardStack(stackName,
                cardIds.Select(cardId => CardGameManager.Current.Cards[cardId]).ToList(), position, rotation,
                new CardStackCreationOptions
                {
                    IsFaceup = options.IsFaceup, AutoStackCards = options.AutoStackCards,
                    OwnerClientId = OwnerClientId, Label = options.Label
                });
            if (isDeck)
                CurrentDeck = cardStack.GetComponent<NetworkObject>();
            else
                foreach (var cardId in cardIds)
                    OnHeldCardLanded(cardId);
            _cardStacks.Add(cardStack.gameObject);
            Debug.Log($"[CgsNet Player] Created new card stack {stackName}!");
            return cardStack;
        }

        private void RequestSharedDeck()
        {
            Debug.Log("[CgsNet Player] Requesting shared deck..");
            ShareDeckServerRpc();
        }

        [ServerRpc]
        private void ShareDeckServerRpc()
        {
            Debug.Log("[CgsNet Player] Sending shared deck...");
            CurrentDeck = CgsNetManager.Instance.LocalPlayer.CurrentDeck;
            IsDeckShared = true;
            var sharedStack = CurrentDeck?.GetComponent<CardStack>();
            if (sharedStack != null)
                sharedStack.IsDeckShared = true;
            _cardStacks.Add(CurrentDeck);
            ShareDeckOwnerClientRpc(SeatIndex + 1, OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void ShareDeckOwnerClientRpc(int playerSeat, ClientRpcParams clientRpcParams = default)
        {
            Debug.Log($"[CgsNet Player] Received share deck callback for playerSeat {playerSeat}!");
            PlayController.Instance.DecksCallback(CardStacks, playerSeat);
        }

        public void RequestDecks(int deckCount)
        {
            Debug.Log($"[CgsNet Player] Requesting decks {deckCount}...");
            StartDecksServerRpc(deckCount);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void StartDecksServerRpc(int deckCount)
        {
            Debug.Log($"[CgsNet Player] Waiting for decks {deckCount}...");
            StartCoroutine(WaitForDecks(deckCount));
        }

        private IEnumerator WaitForDecks(int deckCount)
        {
            while (CardStacks.Count < deckCount)
                yield return null;
            DecksCallbackOwnerClientRpc(SeatIndex + 1, OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void DecksCallbackOwnerClientRpc(int playerSeat, ClientRpcParams clientRpcParams = default)
        {
            Debug.Log($"[CgsNet Player] Received decks callback for playerSeat {playerSeat}!");
            PlayController.Instance.DecksCallback(CardStacks, playerSeat);
        }

        public void RequestShuffle(GameObject toShuffle)
        {
            Debug.Log("[CgsNet Player] Requesting shuffle...");
            ShuffleServerRpc(toShuffle);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void ShuffleServerRpc(NetworkObjectReference toShuffle)
        {
            Debug.Log("[CgsNet Player] Shuffling!");
            var cardStack = ((NetworkObject) toShuffle).GetComponent<CardStack>();
            cardStack.DoShuffle();
        }

        public void RequestInsert(GameObject stack, int index, string cardId)
        {
            Debug.Log($"[CgsNet Player] Requesting insert {cardId} at {index}...");
            InsertServerRpc(stack, index, cardId);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void InsertServerRpc(NetworkObjectReference stack, int index, string cardId)
        {
            Debug.Log($"[CgsNet Player] Insert {cardId} at {index}!");
            var cardStack = ((NetworkObject) stack).GetComponent<CardStack>();
            cardStack.OwnerInsert(index, cardId);
            OnHeldCardLanded(cardId, FromStack(cardId, cardStack, index));
        }

        private enum MoveDestination : byte { Play, Hand, Container }

        private struct MoveTarget : INetworkSerializable
        {
            private MoveDestination _kind;
            private NetworkObjectReference _container;
            private int _hand;
            private int _operation;
            private bool _useBackFace;

            public int Operation => _operation;
            public bool UseBackFace => _useBackFace;

            public void SetOperation(int operation, bool useBackFace)
            {
                _operation = operation;
                _useBackFace = useBackFace;
            }

            public MoveDestination Kind => _kind;
            public NetworkObjectReference Container => _container;
            public int Hand => _hand;

            public MoveTarget(MoveDestination kind, NetworkObjectReference container = default, int hand = -1)
            {
                _kind = kind;
                _container = container;
                _hand = hand;
                _operation = 0;
                _useBackFace = false;
            }

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref _kind);
                serializer.SerializeValue(ref _container);
                serializer.SerializeValue(ref _hand);
                serializer.SerializeValue(ref _operation);
                serializer.SerializeValue(ref _useBackFace);
            }
        }

        public void RequestStackMove(CardStack stack, int index, string cardId, bool facedown,
            ICardContainer destination, CardModel model = null)
        {
            if (!stack.IsSpawned || !TryGetDestination(destination, out var target) ||
                !BeginMove(model, model != null ? model.transform : stack.transform, cardId, facedown, destination,
                    ref target))
                return;

            MoveStackCardServerRpc(stack.NetworkObject, index, cardId, stack.ContentsVersion, facedown, target);
        }

        private static bool TryGetDestination(ICardContainer destination, out MoveTarget target)
        {
            switch (destination)
            {
                case CardDrawer drawer:
                    target = new MoveTarget(MoveDestination.Hand, hand: drawer.SelectedHandIndex);
                    return true;
                case PlayController:
                case CardZone { IsSpawned: false }:
                    target = new MoveTarget(MoveDestination.Play);
                    return true;
                case NetworkBehaviour { IsSpawned: true } container:
                    target = new MoveTarget(MoveDestination.Container, container.NetworkObject);
                    return true;
                default:
                    target = default;
                    return false;
            }
        }

        public void RequestHandMove(int hand, int index, string cardId, bool facedown, ICardContainer destination,
            CardModel model = null)
        {
            if (hand < 0 || hand >= _handCards.Count || index < 0 ||
                !TryGetDestination(destination, out var target) ||
                !BeginMove(model, model != null ? model.transform : null, cardId, facedown, destination, ref target))
                return;

            var version = Hash128.Compute(_handCards[hand].ToString()).ToString();
            MoveHandCardServerRpc(hand, index, cardId, version, facedown, target);
        }

        [ServerRpc]
        private void MoveHandCardServerRpc(int hand, int index, string cardId, string version, bool facedown,
            MoveTarget destination)
        {
            var accepted = TryMoveHandCard(hand, index, cardId, version, facedown, destination);
            MoveResultClientRpc(destination.Operation, accepted, OwnerClientRpcParams);
        }

        private bool TryMoveHandCard(int hand, int index, string cardId, string version, bool facedown,
            MoveTarget destination)
        {
            if (destination.Kind == MoveDestination.Hand || hand != CurrentHand || hand < 0 || hand >= _handCards.Count ||
                Hash128.Compute(_handCards[hand].ToString()).ToString() != version)
                return false;

            var ids = _handCards[hand].ToListString();
            if (index < 0 || index >= ids.Count || ids[index] != cardId ||
                !CardGameManager.Current.Cards.TryGetValue(cardId, out var card))
                return false;

            if (!AddToDestination(null, card, facedown, destination, CardMotionEnd.Hand, false))
                return false;

            ids.RemoveAt(index);
            _handCards[hand] = CgsNetStringList.Of(ids.Select(id => (CgsNetString)id));
            return true;
        }

        [ServerRpc]
        private void MoveStackCardServerRpc(NetworkObjectReference source, int index, string cardId, string version,
            bool facedown, MoveTarget destination)
        {
            var accepted = source.TryGet(out var obj, NetworkManager) && obj.TryGetComponent<CardStack>(out var stack) &&
                stack.TryMoveCard(index, cardId, version, card => AddToDestination(stack, card, facedown, destination,
                    CardMotionEnd.Of(stack), stack.IsTopFaceup && index == stack.Cards.Count - 1));
            MoveResultClientRpc(destination.Operation, accepted, OwnerClientRpcParams);
        }

        // Also shows the other players where the card moves
        private bool AddToDestination(CardStack source, UnityCard card, bool facedown, MoveTarget destination,
            CardMotionEnd from, bool isPublic)
        {
            // The face that the player chose may not be the one that the others see
            isPublic &= !destination.UseBackFace;
            if (destination.UseBackFace && (!card.IsBackFaceCard || string.IsNullOrEmpty(card.BackFaceId) ||
                !CardGameManager.Current.Cards.TryGetValue(card.BackFaceId, out card)))
                return false;

            if (destination.Kind == MoveDestination.Hand)
            {
                var hand = destination.Hand;
                if (hand < 0 || hand >= _handCards.Count || hand != CurrentHand)
                    return false;

                var ids = _handCards[hand].ToListString();
                ids.Insert(0, card.Id);
                var updated = ids.Select(id => (CgsNetString)id).ToArray();
                _handCards[hand] = CgsNetStringList.Of(updated);
                AnnounceMotionsClientRpc(new[] { CardMotion.Of(card, false, from, CardMotionEnd.Hand) });
                return true;
            }

            CardZone zone = null;
            if (destination.Kind == MoveDestination.Container)
            {
                if (!destination.Container.TryGet(out var target, NetworkManager) ||
                    (source != null && target == source.NetworkObject))
                    return false;
                if (target.TryGetComponent<CardStack>(out var stack))
                {
                    stack.OwnerInsert(stack.Cards.Count, card.Id);
                    AnnounceMotionsClientRpc(new[]
                    {
                        CardMotion.Of(card, isPublic && stack.IsTopFaceup, from, CardMotionEnd.Of(stack))
                    });
                    return true;
                }

                if (!target.TryGetComponent(out zone))
                    return false;
            }
            else if (destination.Kind != MoveDestination.Play)
                return false;

            var controller = PlayController.Instance;
            var isCardShared = CardGameManager.Current.DeckSharePreference == SharePreference.Share;
            var operation = new CardOperation(OwnerClientId, destination.Operation);
            var cardModel = zone == null
                ? controller.CreateCardAt(card, Vector2.zero, Quaternion.identity, facedown, isCardShared,
                    OwnerClientId, operation)
                : controller.CreateCardModel(zone.gameObject, card.Id, Vector2.zero,
                    Quaternion.Euler(0, 0, zone.DefaultCardRotation), zone.GetFacedown(card, facedown), isCardShared,
                    new PlayController.CardModelCreationOptions(zone.DefaultAction.ToString(), OwnerClientId,
                        operation: operation));
            if (cardModel == null)
                return false;

            AnnounceCreatedCard(card, isPublic, from, cardModel);
            return true;
        }

        // Refresh from the replicated value so reselecting a tab before the update arrives cannot restore a moved card.
        private void OnHandCardsChanged(NetworkListEvent<CgsNetStringList> change)
        {
            if (change.Type != NetworkListEvent<CgsNetStringList>.EventType.Value ||
                PlayController.Instance == null || PlayController.Instance.Drawer == null)
                return;

            PlayController.Instance.Drawer.RefreshHand(change.Index,
                change.Value.ToListString().Select(id => (CgsNetString)id).ToArray());
        }

        private void OnSeenHandEditsChanged(int oldValue, int newValue)
        {
            // The server can refuse a change that the hand already shows, without changing its hands
            if (PlayController.Instance != null && PlayController.Instance.Drawer != null)
                PlayController.Instance.Drawer.RefreshShownHand();
        }

        public void RequestRemoveAt(GameObject stack, int index)
        {
            Debug.Log($"[CgsNet Player] Requesting remove at {index}...");
            OnLiftedCard();
            RemoveAtServerRpc(stack, index);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void RemoveAtServerRpc(NetworkObjectReference stack, int index)
        {
            Debug.Log($"[CgsNet Player] Remove at {index}!");
            var cardStack = ((NetworkObject) stack).GetComponent<CardStack>();
            if (index >= 0 && index < cardStack.Cards.Count)
                Hold(FromStack(cardStack.OwnerRemoveAt(index), cardStack, index));
        }

        public void RequestDeal(NetworkObject stack, int count)
        {
            Debug.Log($"[CgsNet Player] Requesting deal {count}...");
            DealServerRpc(stack, count);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void DealServerRpc(NetworkObjectReference stack, int count)
        {
            Debug.Log($"[CgsNet Player] Dealing {count}!");
            if (_handCards.Count == 0)
            {
                Debug.LogWarning("[CgsNet Player] Rejected a deal to a player without a hand.");
                return;
            }

            var cardStack = ((NetworkObject) stack).GetComponent<CardStack>();
            // The stack is gone once it is empty
            var from = CardMotionEnd.Of(cardStack);
            var isFacedown = !cardStack.IsTopFaceup;
            var cardIds = new List<CgsNetString>();
            while (cardIds.Count < count && cardStack.Cards.Count > 0)
                cardIds.Add(cardStack.OwnerPopCard());

            // In the same step, so that the cards are always either in the deck or in the hand
            var hand = _handCards[0].ToListString();
            foreach (var cardId in cardIds.Where(IsPlayingCard))
                hand.Insert(0, cardId);
            _handCards[0] = CgsNetStringList.Of(hand.Select(cardId => (CgsNetString)cardId));
            CurrentHand = 0;
            DealClientRpc(cardIds.ToArray(), from, isFacedown, OwnerClientRpcParams);
            AnnounceDeal(cardIds, from);
        }

        [ClientRpc]
        // ReSharper disable once ParameterTypeCanBeEnumerable.Local
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void DealClientRpc(CgsNetString[] cardIds, CardMotionEnd from, bool isFacedown,
            // ReSharper disable once UnusedParameter.Local
            ClientRpcParams clientRpcParams = default)
        {
            Debug.Log($"[CgsNet Player] Dealt {cardIds.Length} cards!");
            PlayController.Instance.ShowDealtCards(
                cardIds.Where(IsPlayingCard).Select(cardId => CardGameManager.Current.Cards[cardId]).ToList(),
                from.ToFlightEnd(this), isFacedown);
        }

        private static bool IsPlayingCard(CgsNetString cardId) =>
            !string.IsNullOrEmpty(cardId) && !UnityCard.Blank.Id.Equals(cardId);

        #endregion

        #region Hands

        public void RequestNewHand(string handName)
        {
            Debug.Log($"[CgsNet Player] Requesting new hand {handName}...");
            AddHandServerRpc(handName);
        }

        [ServerRpc]
        private void AddHandServerRpc(string handName)
        {
            Debug.Log($"[CgsNet Player] Add hand {handName}!");
            _handCards.Add(new CgsNetStringList());
            _handNames.Add(handName);
            CurrentHand = _handNames.Count - 1;
            UseHandClientRpc(CurrentHand, OwnerClientRpcParams);
        }

        [ClientRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        // ReSharper disable once UnusedParameter.Local
        private void UseHandClientRpc(int handIndex, ClientRpcParams clientRpcParams = default)
        {
            PlayController.Instance.Drawer.SelectTab(handIndex);
        }

        public void RequestUseHand(int handIndex)
        {
            Debug.Log($"[CgsNet Player] Requesting use hand {handIndex}...");
            UseHandServerRpc(handIndex);
        }

        [ServerRpc]
        private void UseHandServerRpc(int handIndex)
        {
            Debug.Log($"[CgsNet Player] Use hand {handIndex}!");
            CurrentHand = handIndex;
        }

        // A negative index means the card was absent on that side of the edit.
        public void RequestHandEdit(int handIndex, string cardId, int previousIndex, int newIndex,
            IEnumerable<string> priorOrder = null)
        {
            if (handIndex < 0 || handIndex >= _handCards.Count)
                return;

            _sentHandEdits++;
            if (newIndex < 0)
                OnLiftedCard();
            var order = priorOrder ?? _handCards[handIndex].ToListString();
            EditHandServerRpc(handIndex, cardId, previousIndex, newIndex, string.Join("|", order), _restartCount);
        }

        [ServerRpc]
        private void EditHandServerRpc(int handIndex, string cardId, int previousIndex, int newIndex,
            string priorOrder, int restartCount)
        {
            // The cards of the game before the restart are gone
            if (restartCount == _restartCount)
                EditHand(handIndex, cardId, previousIndex, newIndex, priorOrder);
            _seenHandEdits.Value++;
        }

        private void EditHand(int handIndex, string cardId, int previousIndex, int newIndex, string priorOrder)
        {
            if (handIndex < 0 || handIndex >= _handCards.Count || previousIndex == newIndex ||
                string.IsNullOrEmpty(cardId) || !CardGameManager.Current.Cards.ContainsKey(cardId))
                return;

            var ids = _handCards[handIndex].ToListString();
            if (previousIndex >= 0)
            {
                var before = priorOrder.Split('|', StringSplitOptions.RemoveEmptyEntries);
                if (previousIndex >= before.Length || before[previousIndex] != cardId ||
                    !TryRebaseHandEdit(ids, before, ref previousIndex, ref newIndex))
                    return;
                ids.RemoveAt(previousIndex);
                if (newIndex < 0)
                    Hold(FromHand(cardId, handIndex, previousIndex));
            }

            // A card that is added to a hand that is not shown is sent without its place, as the last one
            newIndex = Math.Min(newIndex, ids.Count);
            if (newIndex >= 0)
                ids.Insert(newIndex, cardId);
            if (previousIndex < 0)
                OnHeldCardLanded(cardId, FromHand(cardId, handIndex, newIndex));
            _handCards[handIndex] = CgsNetStringList.Of(ids.Select(id => (CgsNetString)id));
        }

        private static bool TryRebaseHandEdit(List<string> ids, string[] before, ref int previous, ref int next)
        {
            // Transfers prepend cards. Match from the end to keep the original occurrence of a duplicate.
            var positions = new int[before.Length];
            var cursor = ids.Count;
            for (var i = before.Length - 1; i >= 0; i--)
            {
                cursor = cursor == 0 ? -1 : ids.LastIndexOf(before[i], cursor - 1);
                if (cursor < 0)
                    return false;
                positions[i] = cursor;
            }

            if (next >= positions.Length)
                return false;
            previous = positions[previous];
            if (next >= 0)
                next = positions[next];
            return true;
        }

        public void RequestRemoveHand(int handIndex)
        {
            Debug.Log($"[CgsNet Player] Requesting remove hand {handIndex}...");
            RemoveHandServerRpc(handIndex);
        }

        [ServerRpc]
        private void RemoveHandServerRpc(int handIndex)
        {
            Debug.Log($"[CgsNet Player] Remove hand {handIndex}!");
            if (handIndex < 1 || handIndex >= _handCards.Count)
            {
                Debug.LogError($"[CgsNet Player] {handIndex} is out of bounds of {_handCards.Count}");
                return;
            }

            _handCards.RemoveAt(handIndex);
            if (handIndex < _handNames.Count)
                _handNames.RemoveAt(handIndex);

            CurrentHand = 0;
            UseHandClientRpc(CurrentHand, OwnerClientRpcParams);
        }

        #endregion

        #region Cards

        public void RequestNewCard(string cardId, Vector2 position, Quaternion rotation, bool isFacedown,
            bool isCardShared)
        {
            SpawnCardInPlayAreaServerRpc(cardId, position, rotation, isFacedown, isCardShared);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void SpawnCardInPlayAreaServerRpc(string cardId, Vector3 position, Quaternion rotation,
            bool isFacedown, bool isCardShared, int operation = 0, ServerRpcParams rpcParams = default)
        {
            var card = PlayController.Instance.CreateCardModel(PlayController.Instance.PlayAreaCardZone.gameObject,
                cardId, position, rotation, isFacedown, isCardShared,
                new PlayController.CardModelCreationOptions(ownerClientId: rpcParams.Receive.SenderClientId,
                    operation: new CardOperation(OwnerClientId, operation)));
            OnHeldCardLandedOnTable(cardId, card);
        }

        public void MoveCardToServer(CardZone cardZone, CardModel cardModel)
        {
            var cardModelTransform = cardModel.transform;
            cardModelTransform.SetParent(cardZone.transform);
            // Vertical and Horizontal zones order their cards by sibling index,
            // which the local card got from its placeholder, so preserve it through the respawn
            var siblingIndex = cardZone.Type is CardZoneType.Vertical or CardZoneType.Horizontal
                ? cardModelTransform.GetSiblingIndex()
                : -1;
            cardModel.SnapToGrid();
            // Snapping may auto-stack this card into an overlapping card or stack, which consumes it
            if (cardModel.ToDelete)
                return;

            Vector3 position = cardModel.SettledLocalPosition;
            var rotation = cardModelTransform.localRotation;
            var isFacedown = cardModel.IsFacedown && !cardModel.Value.IsBackFaceCard;
            var isCardShared = cardModel.IsCardShared;
            var operation = ShowUntilReplaced(cardModel, cardZone, position, rotation);

            if (cardZone.IsSpawned)
                SpawnCardInZoneServerRpc(cardZone.gameObject, new CardSpawnParams
                {
                    CardId = cardModel.Id,
                    Position = position,
                    Rotation = rotation,
                    IsFacedown = isFacedown,
                    IsCardShared = isCardShared,
                    SiblingIndex = siblingIndex,
                    Operation = operation
                });
            else
            {
                // An unspawned zone cannot be referenced on the server,
                // so spawn in the play area at the equivalent position
                var playAreaTransform = PlayController.Instance.PlayAreaCardZone.transform;
                if (cardZone.transform != playAreaTransform)
                {
                    position = playAreaTransform.InverseTransformPoint(
                        cardZone.transform.TransformPoint(position));
                    rotation = Quaternion.Inverse(playAreaTransform.rotation) * cardModelTransform.rotation;
                }

                SpawnCardInPlayAreaServerRpc(cardModel.Id, position, rotation, isFacedown, isCardShared, operation);
            }

            if (cardModel.IsSpawned)
                DespawnCardServerRpc(cardModel.gameObject);
            else
            {
                // Destroy waits until the end of the frame, and only one of these may take up room in a row
                cardModel.gameObject.SetActive(false);
                Destroy(cardModel.gameObject);
            }
        }

        public void RequestNewCardInZone(CardZone cardZone, string cardId, Vector2 position, Quaternion rotation,
            bool isFacedown, bool isCardShared)
        {
            if (cardZone.IsSpawned)
                SpawnCardInZoneServerRpc(cardZone.gameObject, new CardSpawnParams
                {
                    CardId = cardId,
                    Position = position,
                    Rotation = rotation,
                    IsFacedown = isFacedown,
                    IsCardShared = isCardShared,
                    SiblingIndex = -1
                });
            else
            {
                // An unspawned zone cannot be referenced on the server, so spawn in the play area
                SpawnCardInPlayAreaServerRpc(cardId, position, rotation, isFacedown, isCardShared);
            }
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void SpawnCardInZoneServerRpc(NetworkObjectReference container, CardSpawnParams cardSpawnParams,
            ServerRpcParams rpcParams = default)
        {
            if (!container.TryGet(out var containerObject))
            {
                Debug.LogError(
                    $"[CgsNet Player] Failed to spawn {cardSpawnParams.CardId}: Card zone container could not be resolved.");
                return;
            }

            var defaultAction = string.Empty;
            if (containerObject.TryGetComponent<CardZone>(out var cardZone))
                defaultAction = cardZone.DefaultAction.ToString();

            var card = PlayController.Instance.CreateCardModel(containerObject.gameObject, cardSpawnParams.CardId,
                cardSpawnParams.Position, cardSpawnParams.Rotation, cardSpawnParams.IsFacedown,
                cardSpawnParams.IsCardShared, new PlayController.CardModelCreationOptions(defaultAction,
                    rpcParams.Receive.SenderClientId, cardSpawnParams.SiblingIndex,
                    new CardOperation(OwnerClientId, cardSpawnParams.Operation)));
            OnHeldCardLandedOnTable(cardSpawnParams.CardId, card);
        }

        /// <summary>
        /// Shows this local player's placeholder to the other players. Only one is shared at a time, so while
        /// multiple cards are dragged at once, the first keeps being shared until it is dropped.
        /// </summary>
        /// <returns>Whether the other players see this placeholder.</returns>
        public bool SharePlaceHolder(CardPlaceHolder placeHolder, CardPlaceHolderState state)
        {
            if (!IsSpawned || !IsOwner || (_sharedPlaceHolder != null && _sharedPlaceHolder != placeHolder))
                return false;

            _sharedPlaceHolder = placeHolder;
            _placeHolder.Value = state;
            return true;
        }

        public void StopSharingPlaceHolder(CardPlaceHolder placeHolder)
        {
            if (_sharedPlaceHolder != placeHolder)
                return;

            _sharedPlaceHolder = null;
            if (IsSpawned && IsOwner)
                _placeHolder.Value = default;
        }

        private void OnPlaceHolderChanged(CardPlaceHolderState previousValue, CardPlaceHolderState newValue)
        {
            ShowRemotePlaceHolder(newValue);
        }

        private void ShowRemotePlaceHolder(CardPlaceHolderState state)
        {
            if (!state.IsVisible || PlayController.Instance == null)
            {
                DestroyRemotePlaceHolder();
                return;
            }

            if (_remotePlaceHolder == null)
                _remotePlaceHolder = CardPlaceHolder.CreateRemote(PlayController.Instance.PlayAreaCardZone);
            _remotePlaceHolder.ShowRemote(state);
        }

        private void DestroyRemotePlaceHolder()
        {
            if (_remotePlaceHolder != null)
                Destroy(_remotePlaceHolder.gameObject);
            _remotePlaceHolder = null;
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void DespawnCardServerRpc(NetworkObjectReference toDespawn)
        {
            var go = ((NetworkObject) toDespawn).gameObject;
            go.GetComponent<NetworkObject>().Despawn();
            Destroy(go);
        }

        #endregion

        #region Dice

        public void RequestNewDie(Vector2 position, Quaternion rotation, int max, int value, Vector3 color)
        {
            CreateDieServerRpc(position, rotation, max, value, color);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void CreateDieServerRpc(Vector2 position, Quaternion rotation, int max, int value, Vector3 color,
            ServerRpcParams rpcParams = default)
        {
            PlayController.Instance.CreateDie(position, rotation, max, value, new Color(color.x, color.y, color.z),
                rpcParams.Receive.SenderClientId);
        }

        #endregion

        #region Counters

        public void RequestNewCounter(Vector2 position, Quaternion rotation, int value, Vector3 color)
        {
            CreateCounterServerRpc(position, rotation, value, color);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void CreateCounterServerRpc(Vector2 position, Quaternion rotation, int value, Vector3 color,
            ServerRpcParams rpcParams = default)
        {
            PlayController.Instance.CreateCounter(position, rotation, value, new Color(color.x, color.y, color.z),
                rpcParams.Receive.SenderClientId);
        }

        #endregion

        #region Zones

        public void RequestNewZone(GamePlayZoneParams zone)
        {
            CreateZoneServerRpc(zone);
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void CreateZoneServerRpc(GamePlayZoneParams zone, ServerRpcParams rpcParams = default)
        {
            PlayController.Instance.CreateZone(zone, rpcParams.Receive.SenderClientId);
        }

        #endregion

        #region RestartGame

        public void RequestRestart()
        {
            Debug.Log("[CgsNet Player] Requesting restart!...");
            RestartServerRpc();
        }

        [ServerRpc]
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private void RestartServerRpc()
        {
            Debug.Log("[CgsNet Player] Game server to restart!...");
            var recorder = PlayController.Instance.Recorder;
            recorder.Close();
            foreach (var cardStack in PlayController.Instance.PlayAreaCardZone.GetComponentsInChildren<CardStack>())
                cardStack.MyNetworkObject.Despawn();
            foreach (var cardModel in PlayController.Instance.PlayAreaCardZone.GetComponentsInChildren<CardModel>())
                cardModel.MyNetworkObject.Despawn();
            foreach (var die in PlayController.Instance.PlayAreaCardZone.GetComponentsInChildren<Die>())
                die.MyNetworkObject.Despawn();
            foreach (var counter in PlayController.Instance.PlayAreaCardZone.GetComponentsInChildren<Counter>())
                counter.MyNetworkObject.Despawn();

            var players = GetServerPlayers(NetworkManager).Append(this).Distinct().ToList();
            var restartCount = players.Max(player => player._restartCount) + 1;
            foreach (var player in players)
                player.ResetForNewGame(restartCount);
            PlayController.Instance.HeldSeats.Clear();
            recorder.BeginNew(recorder.TableId);
            foreach (var player in players)
            {
                // A guest without a seat yet starts once they have one
                if (!player.IsJoining)
                    player.RestartClientRpc(restartCount, player.OwnerClientRpcParams);
            }
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void RestartClientRpc(int restartCount, ClientRpcParams clientRpcParams = default)
        {
            Debug.Log("[CgsNet Player] Game is restarting!...");
            _restartCount = restartCount;
            PlayController.Instance.ResetPlayArea();
            PlayController.Instance.Drawer.Clear();
            StartCoroutine(WaitToRestartGame());
        }

        private IEnumerator WaitToRestartGame()
        {
            if (IsServer || CardGameManager.Current.DeckSharePreference == SharePreference.Individual)
            {
                PlayController.Instance.StartDecks();
                Debug.Log("[CgsNet Player] Game restarted!");
                yield break;
            }

            yield return null;

            Debug.Log("[CgsNet Player] Game restarted!");

            switch (CardGameManager.Current.DeckSharePreference)
            {
                case SharePreference.Individual:
                    PlayController.Instance.StartDecks();
                    break;
                case SharePreference.Share:
                    RequestSharedDeck();
                    break;
                case SharePreference.Ask:
                default:
                    CardGameManager.Instance.Messenger.Ask(new UiMessage("network.share.deck", ShareDeckRequest),
                        PlayController.Instance.StartDecks, RequestSharedDeck);
                    break;
            }
        }

        #endregion

        public override void OnNetworkDespawn()
        {
            // Every player is despawned when the game ends, but otherwise only one who left
            var isLeaving = !IsOwner && NetworkManager == CgsNetManager.Instance && !NetworkManager.ShutdownInProgress;
            if (isLeaving && PlayController.Instance != null)
            {
                PlayController.Instance.PlayerNameplates.ShowLeft(Name);
                if (IsServer)
                    KeepSeat();
            }

            if (IsServer)
            {
                // The guests are removed one by one before hosting stops, so save while all of them are still here
                if (NetworkManager.ShutdownInProgress && PlayController.Instance != null)
                    PlayController.Instance.Recorder.Close(true);
                StopAskingForSeat();
            }

            _currentDeck.OnValueChanged -= OnCurrentDeckChanged;
            _handCards.OnListChanged -= OnHandCardsChanged;
            _seenHandEdits.OnValueChanged -= OnSeenHandEditsChanged;
            _placeHolder.OnValueChanged -= OnPlaceHolderChanged;
            DestroyRemotePlaceHolder();
            EndMotions();
        }
    }
}
