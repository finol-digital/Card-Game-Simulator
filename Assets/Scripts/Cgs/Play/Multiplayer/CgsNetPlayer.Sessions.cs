/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Drawer;
using Cgs.Play.Sessions;
using Unity.Netcode;

namespace Cgs.Play.Multiplayer
{
    // What the server keeps about each player so that a saved session has every card exactly once
    public partial class CgsNetPlayer
    {
        // A card that a guest lifted. It is nowhere on the table until the guest drops it, so if the table is saved or
        // the guest leaves before that, it goes back to where it was.
        private sealed class HeldCard
        {
            public string CardId;
            // In the hand, stack or zone that it was lifted from, if it was not directly on the mat
            public HeldPlace Place;
            // Only one of these is set, for where it was lifted from
            public int? Hand;
            public CardStack Stack;
            public SessionCard TableCard;
            // For a card from the table, among all that is on it
            public HeldPlace Layer;

            public SessionCard DescribeTableCard()
            {
                var card = TableCard.Copy();
                card.Order = Layer.Index;
                if (card.Zone != null)
                    card.Zone.Place = Place.Index;
                return card;
            }
        }

        // Server-only, in the order that the cards were lifted
        private readonly List<HeldCard> _heldCards = new();

        // Guest-only: the server has been told of lifted cards, but not yet that none are held
        private bool _hasLiftedCards;

        // Counts restarts, so that the server can ignore a hand edit that was made before the last one
        private int _restartCount;

        /// <summary>Whether this player is holding a card, which is then not on the table.</summary>
        public static bool IsHoldingCard
        {
            get
            {
                foreach (var canvas in CardGameManager.Instance.CardCanvases)
                {
                    if (canvas == null)
                        continue;
                    var canvasTransform = canvas.transform;
                    for (var i = 0; i < canvasTransform.childCount; i++)
                        if (canvasTransform.GetChild(i).TryGetComponent<CardModel>(out _))
                            return true;
                }

                return false;
            }
        }

        /// <summary>Whether this player's hands or cards are shown differently from how the server has them.</summary>
        public bool HasUnfinishedMoves => HasUnconfirmedHandEdits || _pendingMoves.Count > 0;

        /// <summary>The players that have joined, which only the server knows.</summary>
        internal static IEnumerable<CgsNetPlayer> GetServerPlayers(NetworkManager networkManager) =>
            networkManager.ConnectedClientsList.Select(client => client.PlayerObject)
                .Where(playerObject => playerObject != null && playerObject.IsSpawned)
                .Select(playerObject => playerObject.GetComponent<CgsNetPlayer>())
                .Where(player => player != null);

        /// <returns>The seat of the guest who owns this, or for whom it is kept, if any.</returns>
        internal static int? FindOwnerSeat(CgsNetPlayable playable)
        {
            if (playable.IsSpawned && playable.OwnerClientId != NetworkManager.ServerClientId &&
                playable.NetworkManager.IsServer &&
                playable.NetworkManager.ConnectedClients.TryGetValue(playable.OwnerClientId, out var client) &&
                client.PlayerObject != null && client.PlayerObject.TryGetComponent<CgsNetPlayer>(out var player))
                return player.SeatIndex;
            return playable.KeptForSeat;
        }

        protected void LateUpdate()
        {
            if (!_hasLiftedCards || !IsSpawned || !IsOwner || IsHoldingCard)
                return;
            // Sent after what the drop itself sent
            _hasLiftedCards = false;
            ReleaseHeldCardsServerRpc();
        }

        /// <summary>Tells this guest to report when they no longer hold any card.</summary>
        internal void OnLiftedCard()
        {
            _hasLiftedCards = !IsServer;
        }

        [ServerRpc]
        private void ReleaseHeldCardsServerRpc()
        {
            _heldCards.Clear();
        }

        // The server's own player can only lift cards while the table is not saved
        private void Hold(HeldCard card)
        {
            if (OwnerClientId != NetworkManager.ServerClientId)
                _heldCards.Add(card);
        }

        private static HeldCard FromHand(string cardId, int hand, int index) =>
            new() { CardId = cardId, Hand = hand, Place = new HeldPlace(hand, index) };

        private static HeldCard FromStack(string cardId, CardStack stack, int index) =>
            new() { CardId = cardId, Stack = stack, Place = new HeldPlace(stack, index) };

        private static HeldCard FromTable(string cardId, CardModel card)
        {
            var tableCard = GameSessionCapture.Describe(Table, card);
            return new HeldCard
            {
                CardId = cardId, TableCard = tableCard, Layer = new HeldPlace(Table, tableCard.Order),
                Place = tableCard.Zone == null ? null : new HeldPlace(card.ParentCardZone, tableCard.Zone.Place)
            };
        }

        // A guest can hold several cards and drop them one by one. All that a guest sends arrives in order, so a card
        // is always lifted before it lands. Netcode only documents that for messages to the same object, but sends all
        // reliable messages in one sequence, so check it when updating. Cards with the same ID are the same to a session.
        private void OnHeldCardLanded(string cardId, HeldCard destination = null)
        {
            var index = _heldCards.FindIndex(held => held.CardId == cardId);
            if (index < 0)
                return;
            var origin = _heldCards[index];
            _heldCards.RemoveAt(index);
            HeldPlace.Land(_heldCards.ConvertAll(held => held.Place), index, origin.Place, destination?.Place);
            HeldPlace.Land(_heldCards.ConvertAll(held => held.Layer), index, origin.Layer, destination?.Layer);
        }

        private void OnHeldCardLandedOnTable(string cardId, CardModel card)
        {
            if (_heldCards.Count > 0)
                OnHeldCardLanded(cardId, FromTable(cardId, card));
        }

        /// <summary>Remembers a card that this guest lifts from the table, just before the server removes it.</summary>
        internal void HoldTableCard(CardModel card)
        {
            Hold(FromTable(card.Id, card));
        }

        internal SessionSeat DescribeSeat()
        {
            var seat = new SessionSeat
            {
                Index = SeatIndex, PlayerKey = _playerKey, Name = Name, Points = Points, CurrentHand = CurrentHand,
                IsDeckShared = IsDeckShared
            };
            for (var i = 0; i < _handCards.Count; i++)
                seat.Hands.Add(new SessionHand
                {
                    Name = i < _handNames.Count ? _handNames[i] : CardDrawer.DefaultDrawerName,
                    Cards = _handCards[i].ToListString()
                });
            return seat;
        }

        /// <summary>Puts the cards that this guest holds back to where they were lifted from, in a saved session.</summary>
        internal void PutBackHeldCards(SessionSeat seat, GameSession session,
            IReadOnlyDictionary<CardStack, SessionStack> stacks)
        {
            for (var i = _heldCards.Count - 1; i >= 0; i--)
            {
                var held = _heldCards[i];
                if (held.TableCard != null)
                    session.Insert(held.DescribeTableCard());
                else if (held.Stack != null && stacks.TryGetValue(held.Stack, out var stack))
                    Insert(stack.Cards, held);
                else
                    PutBackInHand(seat, held);
            }
        }

        private static void PutBackInHand(SessionSeat seat, HeldCard held)
        {
            if (seat.Hands.Count == 0)
                seat.Hands.Add(new SessionHand { Name = CardDrawer.DefaultHandName });
            var hand = held.Hand is { } index && index < seat.Hands.Count ? index : 0;
            Insert(seat.Hands[hand].Cards, held);
        }

        private static void Insert(List<string> cardIds, HeldCard held) =>
            cardIds.Insert(Math.Clamp(held.Place.Index, 0, cardIds.Count), held.CardId);

        // Puts the cards that this guest held as they left back on the table, or in the hand that is kept for them
        private void ReturnHeldCards(SessionSeat seat)
        {
            for (var i = _heldCards.Count - 1; i >= 0; i--)
            {
                var held = _heldCards[i];
                if (held.TableCard != null)
                    GameSessionRestore.CreateCard(Table, held.DescribeTableCard());
                else if (held.Stack != null && held.Stack.IsSpawned && !held.Stack.ToDelete)
                    held.Stack.OwnerInsert(Math.Clamp(held.Place.Index, 0, held.Stack.Cards.Count), held.CardId);
                else
                    PutBackInHand(seat, held);
            }

            _heldCards.Clear();
        }

        // Each player keeps as many hands as they have tabs
        private void ResetForNewGame(int restartCount)
        {
            _restartCount = restartCount;
            _heldCards.Clear();
            for (var i = 0; i < _handCards.Count; i++)
                _handCards[i] = new CgsNetStringList();
            CurrentHand = 0;
            CurrentDeck = null;
            IsDeckShared = false;
            _cardStacks.Clear();
            Points = CardGameManager.Current.GameStartPointsCount;
        }
    }
}
