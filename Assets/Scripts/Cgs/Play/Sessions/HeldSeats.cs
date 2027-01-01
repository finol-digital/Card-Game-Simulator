/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Multiplayer;

namespace Cgs.Play.Sessions
{
    /// <summary>A seat that is kept for a player who is not here, with what was theirs.</summary>
    public sealed class HeldSeat
    {
        private readonly SessionSeat _seat;

        public HeldSeat(SessionSeat seat, CardStack currentDeck)
        {
            _seat = seat;
            CurrentDeck = currentDeck;
        }

        public int Index => _seat.Index;
        public string PlayerKey => _seat.PlayerKey;
        public string Name => _seat.Name;

        /// <summary>The deck that the player used, unless it is gone.</summary>
        public CardStack CurrentDeck { get; }

        /// <returns>What is kept, which the caller may change.</returns>
        public SessionSeat Describe() => _seat.Copy();
    }

    /// <summary>
    /// The seats of players who are not here. No one else gets these seats unless the host gives them one, so a player
    /// who comes back never finds someone in their place.
    /// </summary>
    public sealed class HeldSeats
    {
        private readonly List<HeldSeat> _seats = new();

        public IReadOnlyList<HeldSeat> Seats => _seats;

        public void Hold(HeldSeat seat)
        {
            _seats.RemoveAll(held => held.Index == seat.Index);
            _seats.Add(seat);
            _seats.Sort((a, b) => a.Index.CompareTo(b.Index));
        }

        public bool IsHeld(int index) => _seats.Any(seat => seat.Index == index);

        public HeldSeat Find(string playerKey) => string.IsNullOrEmpty(playerKey)
            ? null
            : _seats.FirstOrDefault(seat => seat.PlayerKey == playerKey);

        /// <returns>Whether the seat was still held.</returns>
        public bool Release(HeldSeat seat) => _seats.Remove(seat);

        public void Clear() => _seats.Clear();
    }
}
