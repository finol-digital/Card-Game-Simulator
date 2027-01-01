/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using Cgs.GameContent;
using JetBrains.Annotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Unity.Scripting.LifecycleManagement;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// A saved table, in the same form for single-player and multiplayer. Positions are in inches on the play mat and
    /// rotations are in degrees, so they do not depend on the screen that the session was saved on.
    /// </summary>
    [NoAutoStaticsCleanup]
    public sealed class GameSession
    {
        public const int CurrentVersion = 1;

        public int Version { get; set; } = CurrentVersion;
        public string Id { get; set; }

        /// <summary>Shared by every session that follows from the same new game, such as by restarting it.</summary>
        public string TableId { get; set; }

        /// <summary>The session that this continues without what its game no longer has, if any.</summary>
        public string OriginalId { get; set; }

        /// <summary>Increases with every save, so that the newest save of a session is known without a clock.</summary>
        public long Sequence { get; set; }

        // For whoever reads the file, since the folder decides the game
        [UsedImplicitly] public string GameId { get; set; }
        public DateTime SavedAt { get; set; }
        [UsedImplicitly] public string AppVersion { get; set; }

        /// <summary>How many decks were loaded before hosting, which decides where the next one goes.</summary>
        public int SoloDeckLoads { get; set; }

        public List<SessionSeat> Seats { get; set; } = new();
        public List<SessionBoard> Boards { get; set; } = new();
        public List<SessionStack> Stacks { get; set; } = new();
        public List<SessionCard> Cards { get; set; } = new();
        public List<SessionDie> Dice { get; set; } = new();
        public List<SessionCounter> Counters { get; set; } = new();

        [JsonIgnore]
        public IEnumerable<SessionPiece> Pieces => Boards.Cast<SessionPiece>()
            .Concat(Stacks).Concat(Cards).Concat(Dice).Concat(Counters);

        /// <summary>Whether there is nothing to come back to.</summary>
        [JsonIgnore]
        public bool IsEmpty => Stacks.Count == 0 && Cards.Count == 0 && Dice.Count == 0 && Counters.Count == 0 &&
                               !Seats.Any(seat => seat.Hands.Any(hand => hand.Cards.Count > 0));

        private static readonly JsonSerializerSettings SerializerSettings = new()
        {
            ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy() },
            NullValueHandling = NullValueHandling.Ignore,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            DateTimeZoneHandling = DateTimeZoneHandling.Utc
        };

        public string ToJson() => JsonConvert.SerializeObject(this, SerializerSettings);

        /// <summary>Reads a saved session.</summary>
        /// <exception cref="NotSupportedException">It was saved by a newer version of CGS.</exception>
        /// <exception cref="JsonException">It is not a complete session.</exception>
        public static GameSession FromJson(string json)
        {
            // A newer version can have any form, so check the version before reading the rest
            var version = (int?)JObject.Parse(json)["version"] ?? 0;
            if (version > CurrentVersion)
                throw new NotSupportedException($"Session version {version} is newer than {CurrentVersion}.");

            var session = JsonConvert.DeserializeObject<GameSession>(json, SerializerSettings);
            if (version < 1 || session == null || string.IsNullOrEmpty(session.Id))
                throw new JsonSerializationException("This is not a saved session.");
            session.RemoveMissingParts();
            return session;
        }

        /// <summary>Puts a card back at its order, below what came to be there since.</summary>
        public void Insert(SessionCard card)
        {
            foreach (var piece in Pieces.Where(piece => piece.Order >= card.Order))
                piece.Order++;
            if (card.Zone != null)
                foreach (var other in Cards.Where(other =>
                             other.Zone?.Index == card.Zone.Index && other.Zone.Place >= card.Zone.Place))
                    other.Zone.Place++;
            // This session changes its pieces when others are put back, and the next one gets this card again
            Cards.Add(card.Copy());
        }

        private void RemoveMissingParts()
        {
            // Without it, the decks of the players would be others
            if (Stacks != null && Stacks.Contains(null))
                throw new JsonSerializationException("A stack is missing.");
            Seats = WithoutNulls(Seats);
            Boards = WithoutNulls(Boards);
            Stacks = WithoutNulls(Stacks);
            Cards = WithoutNulls(Cards);
            Dice = WithoutNulls(Dice);
            Counters = WithoutNulls(Counters);
            foreach (var stack in Stacks)
                stack.Cards = WithoutNulls(stack.Cards);
            foreach (var seat in Seats)
            {
                seat.Hands = WithoutNulls(seat.Hands);
                foreach (var hand in seat.Hands)
                    hand.Cards = WithoutNulls(hand.Cards);
            }
        }

        private static List<T> WithoutNulls<T>(IEnumerable<T> items) where T : class =>
            items?.Where(item => item != null).ToList() ?? new List<T>();
    }

    public sealed class SessionSeat
    {
        public int Index { get; set; }

        /// <summary>Recognizes the player at this table only; null for the host.</summary>
        public string PlayerKey { get; set; }

        public string Name { get; set; }
        public int Points { get; set; }

        /// <summary>The index of this player's current deck in the session's stacks.</summary>
        public int? CurrentDeck { get; set; }

        public int CurrentHand { get; set; }
        public bool IsDeckShared { get; set; }
        public List<SessionHand> Hands { get; set; } = new();

        public SessionSeat Copy()
        {
            var copy = (SessionSeat)MemberwiseClone();
            copy.Hands = Hands.Select(hand => new SessionHand { Name = hand.Name, Cards = hand.Cards.ToList() }).ToList();
            return copy;
        }
    }

    public sealed class SessionHand
    {
        public string Name { get; set; }
        public List<string> Cards { get; set; } = new();
    }

    /// <summary>What every piece on the play mat has.</summary>
    public abstract class SessionPiece
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Rotation { get; set; }

        /// <summary>The rank among the pieces of every type on the mat, from the bottom up.</summary>
        public int Order { get; set; }

        /// <summary>The seat of the player who owns this, or null if no seat does.</summary>
        public int? OwnerSeat { get; set; }
    }

    public sealed class SessionBoard : SessionPiece
    {
        public string Id { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
    }

    public sealed class SessionStack : SessionPiece
    {
        public string Name { get; set; }

        /// <summary>Where the name comes from in the game, so that it can be shown translated.</summary>
        public GameContentLabel Label { get; set; }

        /// <summary>From the bottom of the stack to its top.</summary>
        public List<string> Cards { get; set; } = new();

        public bool IsTopFaceup { get; set; }
        public bool IsDeckShared { get; set; }
    }

    public sealed class SessionCard : SessionPiece
    {
        public string Id { get; set; }
        public bool IsFacedown { get; set; }
        public bool IsShared { get; set; }

        /// <summary>The row that has this card, or null if it is directly on the mat.</summary>
        public SessionZonePlace Zone { get; set; }

        public SessionCard Copy()
        {
            var copy = (SessionCard)MemberwiseClone();
            copy.Zone = Zone?.Copy();
            return copy;
        }
    }

    /// <summary>A card's place in one of the rows that the game defines.</summary>
    public sealed class SessionZonePlace
    {
        /// <summary>The index of the row among the game's zones.</summary>
        public int Index { get; set; }

        public string Type { get; set; }
        public string Name { get; set; }

        /// <summary>The card's place in the row.</summary>
        public int Place { get; set; }

        /// <summary>The card's rotation within the row.</summary>
        public float Rotation { get; set; }

        public SessionZonePlace Copy() => (SessionZonePlace)MemberwiseClone();
    }

    public sealed class SessionDie : SessionPiece
    {
        public int Max { get; set; }
        public int Value { get; set; }
        public string Color { get; set; }
    }

    public sealed class SessionCounter : SessionPiece
    {
        public int Value { get; set; }
        public string Color { get; set; }
    }
}
