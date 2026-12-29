/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Drawer;
using FinolDigital.Cgs.Json.Unity;
using Unity.Netcode;
using UnityEngine;

namespace Cgs.Play.Multiplayer
{
    // Shows where cards come from when the server moves them, to this player and to the others
    public partial class CgsNetPlayer
    {
        private sealed class PendingMove
        {
            // The card that waits for the result, if it is shown as a card
            public CardModel Model;
            public CardFlightEnd From;
            public CardFace FromFace;
            // Only set if the card moves to a stack, which then shows the result
            public CardStack Stack;
        }

        private readonly Dictionary<int, PendingMove> _pendingMoves = new();
        private int _lastOperation;

        private static PlayController Table => PlayController.Instance;

        private bool BeginMove(CardModel model, Transform from, string sourceId, bool isFacedown,
            ICardContainer destination, ref MoveTarget target)
        {
            if (model != null && model.IsMovePending)
                return false;

            var operation = ++_lastOperation;
            target.SetOperation(operation, model != null && model.Id != sourceId);
            var card = CardGameManager.Current.Cards.GetValueOrDefault(model != null ? model.Id : sourceId);
            var move = new PendingMove
            {
                Model = model,
                From = from != null ? CardFlightEnd.At(from) : null,
                FromFace = CardFace.Of(card, isFacedown),
                Stack = destination as CardStack
            };
            _pendingMoves.Add(operation, move);
            if (model != null)
                model.SetMovePending(true);
            if (move.From == null || Table == null)
                return true;

            if (destination is CardDrawer drawer)
                drawer.ExpectCard(card?.Id, move.From, move.FromFace);
            else if (move.Stack == null)
                Table.Arrivals.ExpectOwn(NetworkManager, new CardOperation(OwnerClientId, operation), move.From,
                    move.FromFace);
            return true;
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void MoveResultClientRpc(int operation, bool accepted, ClientRpcParams clientRpcParams = default)
        {
            if (!_pendingMoves.Remove(operation, out var move))
                return;

            if (accepted)
                CompleteMove(move);
            else
                CancelMove(operation, move);
        }

        private static void CompleteMove(PendingMove move)
        {
            if (move.From != null && move.Stack != null)
                CardFlight.Launch(move.From, CardFlightEnd.OnStack(move.Stack), move.FromFace,
                    move.Stack.IsTopFaceup ? move.FromFace : CardFace.Back(move.FromFace.BackFaceId));

            // The server removes its own cards
            if (move.Model == null || move.Model.IsSpawned)
                return;

            // The hand or stack can hold copies of this card, and may arrive before or after this
            move.Model.transform.SetParent(null, false);
            Destroy(move.Model.gameObject);
            if (Table != null && Table.Drawer != null)
                Table.Drawer.OnMovedAway(move.Model);
        }

        private void CancelMove(int operation, PendingMove move)
        {
            if (Table != null)
            {
                Table.Arrivals.StopExpecting(NetworkManager, new CardOperation(OwnerClientId, operation));
                if (Table.Drawer != null)
                    Table.Drawer.StopExpectingCard(move.From);
            }

            if (move.Model != null)
                move.Model.SetMovePending(false);
        }

        /// <summary>Moves a card that is on the table, which the server does as a whole or not at all.</summary>
        public void RequestTableMove(CardModel model, ICardContainer destination)
        {
            if (!TryGetDestination(destination, out var target) ||
                !BeginMove(model, model.transform, model.Id, model.IsFacedown, destination, ref target))
                return;

            MoveTableCardServerRpc(model.NetworkObject, target);
        }

        [ServerRpc]
        private void MoveTableCardServerRpc(NetworkObjectReference source, MoveTarget destination)
        {
            var accepted = source.TryGet(out var sourceObject, NetworkManager) &&
                           sourceObject.TryGetComponent<CardModel>(out var model) && !model.ToDelete &&
                           model.CanBeMovedBy(OwnerClientId) &&
                           CardGameManager.Current.Cards.TryGetValue(model.Id, out var card) &&
                           AddToDestination(null, card, model.IsFacedown, destination, CardMotionEnd.Of(model),
                               !model.IsFacedown);
            MoveResultClientRpc(destination.Operation, accepted, OwnerClientRpcParams);
            if (!accepted)
                return;

            sourceObject.Despawn();
            Destroy(sourceObject.gameObject);
        }

        /// <summary>
        /// Plays several cards of a stack. The server does this at once, since playing one would change the places of
        /// the others.
        /// </summary>
        public void RequestPlayStackCards(CardStack stack, StackCardPlay[] plays)
        {
            if (!stack.IsSpawned || plays.Length == 0)
                return;

            var from = CardFlightEnd.At(stack.transform);
            var topIndex = stack.IsTopFaceup ? stack.Cards.Count - 1 : -1;
            for (var i = 0; i < plays.Length; i++)
            {
                plays[i].Operation = ++_lastOperation;
                Table.Arrivals.ExpectOwn(NetworkManager, new CardOperation(OwnerClientId, plays[i].Operation), from,
                    CardFace.Of(CardGameManager.Current.Cards[plays[i].CardId], plays[i].Index != topIndex),
                    CardFlight.GetDelay(i, plays.Length));
            }

            PlayStackCardsServerRpc(stack.NetworkObject, plays);
        }

        [ServerRpc]
        private void PlayStackCardsServerRpc(NetworkObjectReference source, StackCardPlay[] plays)
        {
            if (!source.TryGet(out var sourceObject, NetworkManager) ||
                !sourceObject.TryGetComponent<CardStack>(out var stack) || !TryLocatePlays(stack.Cards, plays))
            {
                Debug.LogWarning("[CgsNet Player] Rejected cards to play, since they are not in their stack.");
                CancelPlaysClientRpc(plays.Select(play => play.Operation).ToArray(), OwnerClientRpcParams);
                return;
            }

            var from = CardMotionEnd.Of(stack);
            var topIndex = stack.IsTopFaceup ? stack.Cards.Count - 1 : -1;
            var isCardShared = stack.IsDeckShared;
            var motions = new CardMotion[plays.Length];
            for (var i = 0; i < plays.Length; i++)
            {
                var play = plays[i];
                var card = CardGameManager.Current.Cards[play.CardId];
                var cardModel = Table.CreateCardAt(card, play.Position, Quaternion.Euler(0, 0, play.Rotation), false,
                    isCardShared, OwnerClientId, new CardOperation(OwnerClientId, play.Operation));
                motions[i] = DescribeCreatedCard(card, play.Index == topIndex, from, cardModel);
                motions[i].Delay = CardFlight.GetDelay(i, plays.Length);
            }

            // From the top down, so that the places of the other cards stay the same
            foreach (var play in plays.OrderByDescending(play => play.Index))
                stack.OwnerRemoveAt(play.Index);
            AnnounceMotionsClientRpc(motions);
        }

        // Another player can change the stack before the request arrives, so find the cards again if they have moved
        private static bool TryLocatePlays(IReadOnlyList<UnityCard> cards, StackCardPlay[] plays)
        {
            var located = new HashSet<int>();
            for (var i = 0; i < plays.Length; i++)
            {
                var play = plays[i];
                string id = play.CardId;
                if (!CardGameManager.Current.Cards.ContainsKey(id) || !float.IsFinite(play.Position.x) ||
                    !float.IsFinite(play.Position.y) || !float.IsFinite(play.Rotation))
                    return false;

                if (play.Index < 0 || play.Index >= cards.Count || cards[play.Index].Id != id ||
                    located.Contains(play.Index))
                    plays[i].Index = Enumerable.Range(0, cards.Count)
                        .Where(index => cards[index].Id == id && !located.Contains(index)).DefaultIfEmpty(-1).First();
                if (!located.Add(plays[i].Index) || plays[i].Index < 0)
                    return false;
            }

            return plays.Length > 0;
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void CancelPlaysClientRpc(int[] operations, ClientRpcParams clientRpcParams = default)
        {
            if (Table == null)
                return;
            foreach (var operation in operations)
                Table.Arrivals.StopExpecting(NetworkManager, new CardOperation(OwnerClientId, operation));
        }

        private static CardMotion DescribeCreatedCard(UnityCard card, bool isPublic, CardMotionEnd from,
            CardModel cardModel)
        {
            var motion = CardMotion.Of(card, isPublic && !cardModel.IsFacedown, from, CardMotionEnd.Of(cardModel));
            motion.Operation = cardModel.Operation.Id;
            return motion;
        }

        private void AnnounceCreatedCard(UnityCard card, bool isPublic, CardMotionEnd from, CardModel cardModel)
        {
            AnnounceMotionsClientRpc(new[] { DescribeCreatedCard(card, isPublic, from, cardModel) });
        }

        private void AnnounceDeal(IReadOnlyList<CgsNetString> cardIds, CardMotionEnd from)
        {
            if (cardIds.Count == 0)
                return;

            var motions = new CardMotion[cardIds.Count];
            for (var i = 0; i < cardIds.Count; i++)
            {
                motions[i] = CardMotion.Of(CardGameManager.Current.Cards.GetValueOrDefault(cardIds[i]), false, from,
                    CardMotionEnd.Hand);
                motions[i].Delay = CardFlight.GetDelay(i, cardIds.Count);
            }

            AnnounceMotionsClientRpc(motions);
        }

        /// <summary>Keeps showing a dropped card where it lands until the server creates the one that replaces it.</summary>
        private int ShowUntilReplaced(CardModel cardModel, CardZone cardZone, Vector3 position, Quaternion rotation)
        {
            var operation = ++_lastOperation;
            var art = CardArt.Create("Dropped Card", cardZone.transform,
                ((RectTransform)cardModel.transform).sizeDelta);
            art.transform.localPosition = position;
            art.transform.localRotation = rotation;
            art.transform.SetSiblingIndex(cardModel.transform.GetSiblingIndex());
            art.Show(CardFace.Of(cardModel.Value, cardModel.IsFacedown));
            Table.Arrivals.AddStandIn(NetworkManager, new CardOperation(OwnerClientId, operation), art);
            return operation;
        }

        /// <summary>
        /// Shows the other players a card or stack that this player moved to a stack or their hand. This only
        /// describes the movement: the server decides what the others may see of the card, and changes nothing.
        /// </summary>
        public void AnnounceMotion(CgsNetPlayable source, CardMotionEnd from, CardMotionEnd to, CgsNetPlayable target)
        {
            if (!IsSpawned || from.IsSameAs(to))
                return;

            AnnounceMotionServerRpc(ReferTo(source), from, to, ReferTo(target));
        }

        private static NetworkObjectReference ReferTo(CgsNetPlayable playable) =>
            playable != null && playable.IsSpawned ? playable.NetworkObject : default(NetworkObjectReference);

        [ServerRpc]
        private void AnnounceMotionServerRpc(NetworkObjectReference source, CardMotionEnd from, CardMotionEnd to,
            NetworkObjectReference target)
        {
            if (!IsOnTable(from) || !IsOnTable(to) || from.IsHand && to.IsHand)
            {
                Debug.LogWarning("[CgsNet Player] Rejected a card movement that is not on the table.");
                return;
            }

            var isSourcePublic = TryGetVisibleCard(source, out var card);
            var isPublic = isSourcePublic && TryGetVisibleCard(target, out _) && !from.IsHand && !to.IsHand;
            AnnounceMotionsClientRpc(new[] { CardMotion.Of(card, isPublic, from, to) });
        }

        private static bool IsOnTable(CardMotionEnd end)
        {
            // Pieces can be partly past the edge of the table
            var size = ((RectTransform)Table.PlayAreaCardZone.transform).rect.size;
            return end.IsValid && (end.IsHand || new Rect(-size, 2 * size).Contains(end.Position));
        }

        // Finds the card that a card or stack on the table shows, and tells whether it is faceup
        private bool TryGetVisibleCard(NetworkObjectReference reference, out UnityCard card)
        {
            card = null;
            if (!reference.TryGet(out var networkObject, NetworkManager))
                return false;

            if (networkObject.TryGetComponent<CardStack>(out var stack))
            {
                card = stack.Cards.LastOrDefault();
                return card != null && stack.IsTopFaceup;
            }

            if (!networkObject.TryGetComponent<CardModel>(out var cardModel))
                return false;
            card = cardModel.Value;
            return !cardModel.IsFacedown;
        }

        [ClientRpc]
        private void AnnounceMotionsClientRpc(CardMotion[] motions)
        {
            // This player already sees the cards that they move
            if (IsOwner || Table == null)
                return;

            foreach (var motion in motions)
            {
                var from = motion.From.ToFlightEnd(this);
                var to = motion.To.ToFlightEnd(this);
                if (motion.Operation == 0)
                    CardFlight.Launch(from, to, motion.Face, motion.Face, motion.Delay);
                else
                    Table.Arrivals.ExpectOther(NetworkManager, new CardOperation(OwnerClientId, motion.Operation), from,
                        motion.Face, to, motion.Delay);
            }
        }

        private void EndMotions()
        {
            foreach (var model in _pendingMoves.Values.Select(move => move.Model).Where(model => model != null))
                model.SetMovePending(false);
            _pendingMoves.Clear();
            if (IsOwner && Table != null)
                Table.EndCardMovement();
        }
    }
}
