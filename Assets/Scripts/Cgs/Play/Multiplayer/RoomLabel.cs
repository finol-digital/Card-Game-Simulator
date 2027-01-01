/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Linq;

namespace Cgs.Play.Multiplayer
{
    /// <summary>Describes a game in the list of rooms to join.</summary>
    public static class RoomLabel
    {
        /// <summary>The player limit of a room that takes any number of players.</summary>
        public const int NoPlayerLimit = 0;

        private const string Separator = " · ";
        private const string NoLimitSymbol = "∞";

        /// <summary>The game, with its host and player count on a second line, as far as they are known.</summary>
        public static string Format(string gameName, string hostName, int playerCount, int maxPlayers)
        {
            var details = new[]
            {
                GetKnownHostName(hostName),
                // Hosts from before v1.176 do not say how many players they have
                playerCount > 0 ? $"{playerCount} / {GetLimit(maxPlayers)}" : null
            }.Where(detail => !string.IsNullOrEmpty(detail)).ToList();
            return details.Count > 0 ? $"{gameName}\n{string.Join(Separator, details)}" : gameName;
        }

        private static string GetLimit(int maxPlayers) =>
            maxPlayers > NoPlayerLimit ? maxPlayers.ToString() : NoLimitSymbol;

        /// <summary>The game and its host on one line, for services that list rooms by a plain name.</summary>
        public static string FormatName(string gameName, string hostName)
        {
            var knownHostName = GetKnownHostName(hostName);
            return string.IsNullOrEmpty(knownHostName) ? gameName : gameName + Separator + knownHostName;
        }

        // The default name says nothing about who is hosting
        private static string GetKnownHostName(string hostName) =>
            string.IsNullOrWhiteSpace(hostName) || hostName.Trim() == Scoreboard.DefaultPlayerName
                ? null
                : hostName.Trim();
    }
}
