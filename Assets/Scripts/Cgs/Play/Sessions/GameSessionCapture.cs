/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Multiplayer;
using UnityEngine;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// Describes the table as a session, whether it is hosted or not. Only the host of a hosted table can do this, since
    /// only the host has every hand.
    /// </summary>
    public sealed class GameSessionCapture
    {
        // Rounding hides differences that come only from converting between places on the screen
        private const int InchDigits = 2;
        private const int DegreeDigits = 2;

        private readonly PlayController _table;
        private readonly GameSession _session = new();
        private readonly Dictionary<CardStack, SessionStack> _stacks = new();
        private int _order;

        private GameSessionCapture(PlayController table)
        {
            _table = table;
        }

        /// <summary>
        /// Whether every card of this player is somewhere on the table now. Cards are nowhere while this player holds
        /// them, or while the hands that are shown differ from the ones that are shared.
        /// </summary>
        /// <param name="table">The table to describe.</param>
        /// <param name="isShuttingDown">Whether the network may be stopping, as long as the table is still whole.</param>
        public static bool IsPossible(PlayController table, bool isShuttingDown = false)
        {
            var netManager = CgsNetManager.Instance;
            if (table == null || netManager == null || CardGameManager.Current == null)
                return false;
            if (CgsNetPlayable.IsAnyDragging || CgsNetPlayer.IsHoldingCard)
                return false;
            if (!netManager.IsOnline)
                return !netManager.IsListening;
            return netManager.IsServer && (isShuttingDown || !netManager.ShutdownInProgress) && netManager.LocalPlayer != null &&
                   netManager.LocalPlayer.IsSpawned && !netManager.LocalPlayer.HasUnfinishedMoves;
        }

        /// <summary>Describes everything on the table and in the hands. Check <see cref="IsPossible"/> first.</summary>
        public static GameSession Capture(PlayController table)
        {
            var capture = new GameSessionCapture(table);
            capture.AddPieces();
            if (CgsNetManager.Instance.IsOnline)
                capture.AddPlayers();
            else
                capture.AddLocalPlayer();
            return capture._session;
        }

        private void AddPieces()
        {
            _session.GameId = CardGameManager.Current.Id;
            _session.AppVersion = Application.version;
            _session.SoloDeckLoads = _table.SoloDeckLoadCount;

            var zoneIndex = 0;
            foreach (Transform child in _table.PlayAreaCardZone.transform)
            {
                if (!child.TryGetComponent<CgsNetPlayable>(out var playable) || playable.ToDelete)
                    continue;

                switch (playable)
                {
                    case Board board:
                        _session.Boards.Add(Describe(board));
                        break;
                    case CardStack stack:
                        // It is deleted once it is empty
                        if (stack.HasCards)
                            AddStack(stack);
                        break;
                    case CardModel card:
                        _session.Cards.Add(Describe(card, _order++));
                        break;
                    case Die die:
                        _session.Dice.Add(Place(new SessionDie
                        {
                            Max = die.Max, Value = die.Value, Color = ColorUtility.ToHtmlStringRGB(die.DieColor)
                        }, die, _order++));
                        break;
                    case Counter counter:
                        _session.Counters.Add(Place(new SessionCounter
                        {
                            Value = counter.Value, Color = ColorUtility.ToHtmlStringRGB(counter.CounterColor)
                        }, counter, _order++));
                        break;
                    case CardZone zone:
                        AddZoneCards(zone, zoneIndex++);
                        break;
                    case DiceZone:
                        zoneIndex++;
                        break;
                }
            }
        }

        private SessionBoard Describe(Board board)
        {
            var position = board.Position / CardGameManager.PixelsPerInch;
            return new SessionBoard
            {
                Id = board.GameBoardId, X = Round(position.x), Y = Round(position.y),
                Width = Round(board.Size.x), Height = Round(board.Size.y), Order = _order++
            };
        }

        private void AddStack(CardStack stack)
        {
            var label = stack.ContentLabel;
            var saved = Place(new SessionStack
            {
                Name = stack.Name, Cards = stack.GetCardIds(), IsTopFaceup = stack.IsTopFaceup,
                IsDeckShared = stack.IsDeckShared,
                Label = label == null ? null : new GameContent.GameContentLabel { Kind = label.Kind, Key = label.Key }
            }, stack, _order++);
            _stacks.Add(stack, saved);
            _session.Stacks.Add(saved);
        }

        private void AddZoneCards(CardZone zone, int zoneIndex)
        {
            var place = 0;
            foreach (Transform child in zone.transform)
                if (child.TryGetComponent<CardModel>(out var card) && !card.ToDelete)
                    _session.Cards.Add(DescribeInZone(card, zone, zoneIndex, place++, _order++));
        }

        /// <summary>Describes a card on the table, wherever it is there.</summary>
        internal static SessionCard Describe(PlayController table, CardModel card)
        {
            var mat = table.PlayAreaCardZone.transform;
            var zone = card.ParentCardZone;
            var order = OrderOf(mat, card);
            if (zone == null || zone.transform == mat)
                return Describe(card, order);

            var zones = mat.Cast<Transform>().Where(child =>
                child.TryGetComponent<CardZone>(out _) || child.TryGetComponent<DiceZone>(out _)).ToList();
            var place = zone.transform.Cast<Transform>().Where(child => child.TryGetComponent<CardModel>(out _))
                .ToList().IndexOf(card.transform);
            return DescribeInZone(card, zone, zones.IndexOf(zone.transform), place, order);
        }

        // The same as if the whole table was captured now
        private static int OrderOf(Transform mat, CardModel card)
        {
            var order = 0;
            foreach (Transform child in mat)
            {
                if (child == card.transform)
                    break;
                if (!child.TryGetComponent<CgsNetPlayable>(out var playable) || playable.ToDelete)
                    continue;
                if (playable is not CardZone zone)
                {
                    if (playable is not DiceZone && playable is not CardStack { HasCards: false })
                        order++;
                    continue;
                }

                foreach (Transform zoneChild in zone.transform)
                {
                    if (zoneChild == card.transform)
                        return order;
                    if (zoneChild.TryGetComponent<CardModel>(out var zoneCard) && !zoneCard.ToDelete)
                        order++;
                }
            }

            return order;
        }

        private static SessionCard Describe(CardModel card, int order) => Place(new SessionCard
        {
            Id = card.Id, IsFacedown = card.IsFacedown, IsShared = card.IsCardShared
        }, card, order);

        private static SessionCard DescribeInZone(CardModel card, CardZone zone, int zoneIndex, int place, int order)
        {
            var saved = Describe(card, order);
            // Where it would be on the mat, in case the game no longer has this zone
            var zoneTransform = zone.transform;
            var position = (zoneTransform.localPosition +
                            zoneTransform.localRotation * card.SettledLocalPosition) /
                           CardGameManager.PixelsPerInch;
            saved.X = Round(position.x);
            saved.Y = Round(position.y);
            saved.Zone = new SessionZonePlace
            {
                Index = zoneIndex, Type = zone.Type.ToString(), Name = zone.Name, Place = place,
                Rotation = saved.Rotation
            };
            saved.Rotation = RoundDegrees(saved.Rotation + zone.Rotation.eulerAngles.z);
            return saved;
        }

        private static T Place<T>(T saved, CgsNetPlayable playable, int order) where T : SessionPiece
        {
            var position = playable.SettledLocalPosition / CardGameManager.PixelsPerInch;
            saved.X = Round(position.x);
            saved.Y = Round(position.y);
            saved.Rotation = RoundDegrees(playable.Rotation.eulerAngles.z);
            saved.Order = order;
            saved.OwnerSeat = CgsNetPlayer.FindOwnerSeat(playable);
            return saved;
        }

        private void AddLocalPlayer()
        {
            var drawer = _table.Drawer;
            var hands = drawer.GetLocalHandCardIds();
            _session.Seats.Add(new SessionSeat
            {
                Name = Scoreboard.SavedPlayerName,
                Points = _table.Scoreboard.LocalPoints,
                CurrentDeck = IndexOf(_table.CurrentDeckStack),
                CurrentHand = drawer.SelectedHandIndex,
                Hands = hands.Select((cards, i) => new SessionHand
                {
                    Name = drawer.GetLocalHandName(i), Cards = cards.ToList()
                }).ToList()
            });
            AddHeldSeats();
        }

        private void AddPlayers()
        {
            foreach (var player in CgsNetPlayer.GetServerPlayers(CgsNetManager.Instance)
                         .Where(player => !player.IsJoining))
            {
                var seat = player.DescribeSeat();
                player.PutBackHeldCards(seat, _session, _stacks);
                // Only now are the stacks complete, and they stay in this order
                seat.CurrentDeck = IndexOf(player.CurrentDeck != null
                    ? player.CurrentDeck.GetComponent<CardStack>()
                    : null);
                _session.Seats.Add(seat);
            }

            AddHeldSeats();
            _session.Seats.Sort((a, b) => a.Index.CompareTo(b.Index));
        }

        private void AddHeldSeats()
        {
            foreach (var held in _table.HeldSeats.Seats)
            {
                var seat = held.Describe();
                seat.CurrentDeck = IndexOf(held.CurrentDeck);
                _session.Seats.Add(seat);
            }
        }

        private int? IndexOf(CardStack stack)
        {
            if (stack == null || !_stacks.TryGetValue(stack, out var saved))
                return null;
            return _session.Stacks.IndexOf(saved);
        }

        private static float Round(float inches) => (float)Math.Round(inches, InchDigits) + 0f;

        private static float RoundDegrees(float degrees)
        {
            var rounded = (float)Math.Round(Mathf.Repeat(degrees, 360), DegreeDigits);
            return rounded >= 360 ? 0 : rounded;
        }
    }
}
