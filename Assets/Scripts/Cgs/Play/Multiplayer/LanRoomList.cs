/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;

namespace Cgs.Play.Multiplayer
{
    /// <summary>The native LAN games that answer searches; a game that stops answering is dropped.</summary>
    public sealed class LanRoomList
    {
        /// <summary>How many searches in a row a room may miss, since a network can lose a request or reply.</summary>
        public const int MaxMissedSearches = 3;

        private readonly Dictionary<string, int> _missedSearches = new();

        public Dictionary<string, DiscoveryResponseData> Rooms { get; } = new();

        public void Clear()
        {
            Rooms.Clear();
            _missedSearches.Clear();
        }

        /// <summary>Records a room's answer to a search.</summary>
        public void Found(string address, DiscoveryResponseData room)
        {
            Rooms[address] = room;
            _missedSearches[address] = 0;
        }

        /// <summary>Call before each search, to drop the rooms that did not answer the previous ones.</summary>
        /// <returns>The addresses of the dropped rooms.</returns>
        public IReadOnlyList<string> BeginSearch()
        {
            var dropped = new List<string>();
            foreach (var address in Rooms.Keys.ToList())
            {
                // Counts the coming search too, until the room answers it
                var missedSearches = _missedSearches.GetValueOrDefault(address);
                if (missedSearches < MaxMissedSearches)
                {
                    _missedSearches[address] = missedSearches + 1;
                    continue;
                }

                Rooms.Remove(address);
                _missedSearches.Remove(address);
                dropped.Add(address);
            }

            return dropped;
        }
    }
}
