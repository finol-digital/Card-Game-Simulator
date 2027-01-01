/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Drawer;
using Cgs.Play.Sessions;
using Unity.Netcode;
using UnityEngine;

namespace Cgs.Play.Multiplayer
{
    // Keeps the seats of guests who leave, and gives a seat to each guest who joins
    public partial class CgsNetPlayer
    {
        // Server-only: how this player is recognized at this table. Other guests must not learn it, since it would let
        // them take this player's seat.
        private string _playerKey;

        // Server-only, until the seat of this guest is decided
        private bool _isJoining;

        internal bool IsJoining => _isJoining;

        // Guest-only
        private string _tableId = string.Empty;

        internal void RequestSeat()
        {
            DecideSeatServerRpc(PlayerKey.For(_tableId));
        }

        [ServerRpc]
        private void DecideSeatServerRpc(string playerKey)
        {
            if (!_isJoining || _playerKey != null)
                return;
            _playerKey = playerKey ?? string.Empty;
            StartCoroutine(DecideSeat());
        }

        private IEnumerator DecideSeat()
        {
            var heldSeats = Table.HeldSeats;
            var seat = heldSeats.Find(_playerKey);
            if (seat == null && heldSeats.Seats.Count > 0)
            {
                WaitForSeatClientRpc(OwnerClientRpcParams);
                yield return AskForSeat(chosen => seat = chosen);
                if (!IsSpawned)
                    yield break;
            }

            _isJoining = false;
            var hasSeat = seat != null && heldSeats.Release(seat);
            if (hasSeat)
                TakeSeat(seat);
            StartPlayingClientRpc(hasSeat, _handCards.Count, _restartCount, OwnerClientRpcParams);
        }

        // Asks the host about each held seat in turn. Closing a question means that this is a new player.
        private IEnumerator AskForSeat(Action<HeldSeat> onChosen)
        {
            var messenger = CardGameManager.Instance.Messenger;
            while (Table.SeatAsker != null || messenger.IsShowing)
                yield return null;
            Table.SeatAsker = this;

            var heldSeats = Table.HeldSeats;
            foreach (var seat in heldSeats.Seats.ToList())
            {
                // Someone else may have got it, or the game may have been restarted, while the host was deciding
                if (!heldSeats.Seats.Contains(seat))
                    continue;

                bool? isGiven = null;
                var isClosed = false;
                messenger.Ask(SessionMessages.GiveSeat(seat.Name, Name), () => isGiven = false, () => isGiven = true,
                    false, () => isClosed = true);
                while (!isClosed)
                    yield return null;
                if (isGiven == null)
                    break;
                if (isGiven.Value && heldSeats.Seats.Contains(seat))
                {
                    onChosen(seat);
                    break;
                }
            }

            Table.SeatAsker = null;
        }

        // The question is about this guest, who is gone
        private void StopAskingForSeat()
        {
            if (Table == null || Table.SeatAsker != this)
                return;
            Table.SeatAsker = null;
            CardGameManager.Instance.Messenger.Dismiss(SessionMessages.GiveSeatKey);
        }

        private void TakeSeat(HeldSeat heldSeat)
        {
            var seat = heldSeat.Describe();
            _seatIndex.Value = seat.Index;
            Points = seat.Points;
            IsDeckShared = seat.IsDeckShared;
            CurrentDeck = heldSeat.CurrentDeck != null && heldSeat.CurrentDeck.IsSpawned
                ? heldSeat.CurrentDeck.MyNetworkObject
                : null;

            if (seat.Hands.Count == 0)
                seat.Hands.Add(new SessionHand { Name = CardDrawer.DefaultHandName });
            _handCards.Clear();
            _handNames.Clear();
            foreach (var hand in seat.Hands)
            {
                _handCards.Add(CgsNetStringList.Of(hand.Cards.Select(cardId => (CgsNetString)cardId)));
                _handNames.Add(hand.Name);
            }

            CurrentHand = Mathf.Clamp(seat.CurrentHand, 0, seat.Hands.Count - 1);

            foreach (var playable in Table.PlayAreaCardZone.GetComponentsInChildren<CgsNetPlayable>()
                         .Where(playable => playable.KeptForSeat == seat.Index))
            {
                playable.KeptForSeat = null;
                // Another player may have taken it meanwhile
                if (playable.IsSpawned && playable.OwnerClientId == NetworkManager.ServerClientId)
                    playable.MyNetworkObject.ChangeOwnership(OwnerClientId);
            }
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void WaitForSeatClientRpc(ClientRpcParams clientRpcParams = default)
        {
            ShowSeatWait();
        }

        // Tests replace these two, since their guest shares the screen with the host
        internal virtual void ShowSeatWait()
        {
            CardGameManager.Instance.Messenger.Show(SessionMessages.WaitForHost());
        }

        [ClientRpc]
        // ReSharper disable once UnusedParameter.Local
        private void StartPlayingClientRpc(bool hasSeat, int handCount, int restartCount,
            // ReSharper disable once UnusedParameter.Local
            ClientRpcParams clientRpcParams = default)
        {
            _restartCount = restartCount;
            StartPlaying(hasSeat, handCount);
        }

        internal virtual void StartPlaying(bool hasSeat, int handCount)
        {
            CardGameManager.Instance.Messenger.Dismiss(SessionMessages.WaitForHostKey);
            // The player's side of the table depends on their seat
            ApplyPlayerRotationServerRpc();
            if (hasSeat)
                StartCoroutine(ContinueInSeat(handCount));
            else
                StartAsNewPlayer();
        }

        private IEnumerator ContinueInSeat(int handCount)
        {
            // The hands can arrive after the message that they are this player's
            while (_handCards.Count < handCount)
                yield return null;

            var table = PlayController.Instance;
            table.Drawer.SetTabCount(handCount);
            table.Scoreboard.ChangePoints(Points.ToString());
            table.Drawer.SelectTab(CurrentHand);
        }

        // Called on the server when a guest leaves, before the host gets what they owned
        private void KeepSeat()
        {
            var seat = DescribeSeat();
            ReturnHeldCards(seat);
            if (_isJoining)
                return;

            var pieces = Table.PlayAreaCardZone.GetComponentsInChildren<CgsNetPlayable>().Where(playable =>
                playable is not CardZone and not DiceZone && !playable.ToDelete &&
                (playable.IsSpawned && playable.OwnerClientId == OwnerClientId ||
                 playable.KeptForSeat == seat.Index)).ToList();
            // A guest who never played leaves nothing to come back to
            if (pieces.Count == 0 && seat.Hands.All(hand => hand.Cards.Count == 0) &&
                seat.Points == CardGameManager.Current.GameStartPointsCount)
                return;

            foreach (var piece in pieces)
                piece.KeptForSeat = seat.Index;
            Table.HeldSeats.Hold(new HeldSeat(seat,
                CurrentDeck != null ? CurrentDeck.GetComponent<CardStack>() : null));
        }
    }
}
