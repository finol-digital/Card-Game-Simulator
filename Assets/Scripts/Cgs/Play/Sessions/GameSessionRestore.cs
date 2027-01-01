/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Viewer;
using Cgs.CardGameView.Multiplayer;
using UnityEngine;

namespace Cgs.Play.Sessions
{
    /// <summary>What can be restored of a session, as the game may have changed since it was saved.</summary>
    public sealed class RestorableSession
    {
        /// <summary>The session without what the game no longer has.</summary>
        public GameSession Session { get; private set; }

        public int MissingCardCount { get; private set; }

        /// <summary>Whether saving over the original would lose something that an earlier version of the game has.</summary>
        public bool IsIncomplete { get; private set; }

        private RestorableSession()
        {
        }

        /// <summary>Compares the session with the current game, which must be loaded.</summary>
        public static RestorableSession Of(GameSession original)
        {
            var result = new RestorableSession { Session = GameSession.FromJson(original.ToJson()) };
            var session = result.Session;

            result.RemoveMissing(session.Cards, card => card.Id);
            foreach (var hand in session.Seats.SelectMany(seat => seat.Hands))
                result.RemoveMissing(hand.Cards, cardId => cardId);
            result.RemoveMissingFromStacks();

            var boardIds = CardGameManager.Current.GameBoardCards.SelectMany(boardCard => boardCard.Boards)
                .Select(board => board.Id).ToHashSet();
            if (session.Boards.RemoveAll(board => !boardIds.Contains(board.Id)) > 0)
                result.IsIncomplete = true;

            var zones = CardGameManager.Current.GamePlayZones;
            foreach (var card in session.Cards.Where(card => card.Zone != null))
            {
                var zone = card.Zone;
                if (zone.Index >= 0 && zone.Index < zones.Count && zones[zone.Index].Type.ToString() == zone.Type &&
                    zones[zone.Index].Name == (zone.Name ?? string.Empty))
                    continue;
                card.Zone = null;
                result.IsIncomplete = true;
            }

            return result;
        }

        private void RemoveMissing<T>(List<T> cards, System.Func<T, string> getId)
        {
            var missing = cards.RemoveAll(card => !CardGameManager.Current.Cards.ContainsKey(getId(card) ?? string.Empty));
            MissingCardCount += missing;
            IsIncomplete |= missing > 0;
        }

        private void RemoveMissingFromStacks()
        {
            var stacks = Session.Stacks.ToList();
            foreach (var stack in stacks)
                RemoveMissing(stack.Cards, cardId => cardId);
            Session.Stacks = stacks.Where(stack => stack.Cards.Count > 0).ToList();
            foreach (var seat in Session.Seats)
            {
                if (seat.CurrentDeck is not { } deck)
                    continue;
                var index = deck >= 0 && deck < stacks.Count ? Session.Stacks.IndexOf(stacks[deck]) : -1;
                seat.CurrentDeck = index >= 0 ? index : null;
            }
        }
    }

    /// <summary>
    /// Replaces a table that is not hosted with a saved one. Hosting then shares it like any other table, so a session
    /// is restored in the same way for single-player and multiplayer.
    /// </summary>
    public static class GameSessionRestore
    {
        /// <param name="table">The table, which must not be hosted.</param>
        /// <param name="session">Only what the current game has; see <see cref="RestorableSession"/>.</param>
        public static void Restore(PlayController table, GameSession session)
        {
            table.ResetPlayArea();
            table.HeldSeats.Clear();
            table.SoloDeckLoadCount = session.SoloDeckLoads;

            var stacks = new CardStack[session.Stacks.Count];
            foreach (var piece in PiecesOf(session).OrderBy(piece => piece.Order)
                         .ThenBy(piece => (piece as SessionCard)?.Zone?.Place ?? 0))
            {
                var created = Create(table, piece);
                if (created is CardStack stack)
                    stacks[session.Stacks.IndexOf((SessionStack)piece)] = stack;
            }

            // Seat 0 is the host's. The other players are not here yet.
            var hostSeat = session.Seats.FirstOrDefault(seat => seat.Index == 0) ?? new SessionSeat
            {
                Points = CardGameManager.Current.GameStartPointsCount
            };
            table.Drawer.SetLocalHands(hostSeat.Hands, hostSeat.CurrentHand);
            table.Scoreboard.ChangePoints(hostSeat.Points.ToString());
            table.CurrentDeckStack = DeckOf(hostSeat);
            foreach (var seat in session.Seats.Where(seat => seat.Index > 0))
                table.HeldSeats.Hold(new HeldSeat(seat, DeckOf(seat)));
            return;

            CardStack DeckOf(SessionSeat seat) =>
                seat.CurrentDeck is { } index && index >= 0 && index < stacks.Length ? stacks[index] : null;
        }

        private static IEnumerable<SessionPiece> PiecesOf(GameSession session) => session.Boards.Cast<SessionPiece>()
            .Concat(session.Stacks).Concat(session.Cards).Concat(session.Dice).Concat(session.Counters);

        private static CgsNetPlayable Create(PlayController table, SessionPiece piece)
        {
            var position = new Vector2(piece.X, piece.Y) * CardGameManager.PixelsPerInch;
            var rotation = Quaternion.Euler(0, 0, piece.Rotation);
            CgsNetPlayable created = piece switch
            {
                SessionBoard board => table.CreateBoard(board.Id, new Vector2(board.Width, board.Height), position),
                SessionStack stack => CreateStack(table, stack, position, rotation),
                SessionCard card => CreateCard(table, card),
                SessionDie die => table.CreateDie(position, rotation, die.Max, die.Value, ParseColor(die.Color)),
                SessionCounter counter => table.CreateCounter(position, rotation, counter.Value,
                    ParseColor(counter.Color)),
                _ => null
            };
            if (created == null)
                return null;
            created.IsRestored = true;
            created.KeptForSeat = piece.OwnerSeat;
            return created;
        }

        private static CardStack CreateStack(PlayController table, SessionStack stack, Vector2 position,
            Quaternion rotation)
        {
            var created = table.CreateCardStack(stack.Name,
                stack.Cards.Select(cardId => CardGameManager.Current.Cards[cardId]).ToList(), position, rotation,
                new CardStackCreationOptions
                {
                    IsFaceup = stack.IsTopFaceup, AutoStackCards = false, Label = stack.Label
                });
            created.IsDeckShared = stack.IsDeckShared;
            return created;
        }

        /// <summary>Creates a saved card in its zone, or on the mat, exactly as it was.</summary>
        internal static CardModel CreateCard(PlayController table, SessionCard card)
        {
            var mat = table.PlayAreaCardZone;
            var zone = card.Zone != null ? table.FindCardZone(card.Zone.Index) : null;
            CardModel created;
            if (zone != null)
            {
                created = table.CreateCardModel(zone.gameObject, card.Id, Vector2.zero,
                    Quaternion.Euler(0, 0, card.Zone.Rotation), card.IsFacedown, card.IsShared,
                    new PlayController.CardModelCreationOptions(zone.DefaultAction.ToString(),
                        siblingIndex: card.Zone.Place));
                created.DefaultAction = CardActionPanel.CardActionDictionary[zone.DefaultAction];
                created.SecondaryDragAction = created.UpdateParentCardZoneScrollRect;
            }
            else
            {
                created = table.CreateCardModel(mat.gameObject, card.Id,
                    new Vector2(card.X, card.Y) * CardGameManager.PixelsPerInch, Quaternion.Euler(0, 0, card.Rotation),
                    card.IsFacedown, card.IsShared);
                PlayController.SetPlayAreaActions(created);
            }

            created.IsRestored = true;
            created.KeptForSeat = card.OwnerSeat;
            return created;
        }

        private static Color ParseColor(string color) =>
            ColorUtility.TryParseHtmlString("#" + color, out var parsed) ? parsed : Color.white;
    }
}
