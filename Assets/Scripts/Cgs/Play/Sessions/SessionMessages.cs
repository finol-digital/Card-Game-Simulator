/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Globalization;
using System.Linq;
using Cgs.Localization;

namespace Cgs.Play.Sessions
{
    internal static class SessionMessages
    {
        public const string LoadLastKey = "play.session.load.last";
        public const string GiveSeatKey = "network.seat.give";
        public const string WaitForHostKey = "network.seat.wait";
        public const string LoadError = "The saved session could not be loaded: ";

        public static string SavedAt(GameSession session) => session.SavedAt.ToLocalTime()
            .ToString("g", CultureInfo.CurrentCulture);

        public static string PlayerNames(GameSession session) => string.Join(", ", session.Seats
            .OrderBy(seat => seat.Index).Select(seat => seat.Name).Where(name => !string.IsNullOrWhiteSpace(name)));

        public static UiMessage LoadLast(GameSession session) => UiMessage.With(LoadLastKey,
            $"Load your last session, saved {SavedAt(session)}?", ("time", SavedAt(session)));

        public static UiMessage LoadFailed(string detail) =>
            UiMessage.With("play.session.load.error", LoadError + detail, ("detail", detail));

        public static UiMessage MissingCards(int count) => UiMessage.With("play.session.missing.cards",
            $"The game has changed since this was saved. Missing cards: {count}", ("count", count));

        public static UiMessage GiveSeat(string seatName, string playerName) => UiMessage.With(GiveSeatKey,
            $"Does {playerName} continue for {seatName}, who is not here?", ("seat", seatName), ("player", playerName));

        public static UiMessage WaitForHost() =>
            new(WaitForHostKey, "Waiting for the host to choose your seat...");
    }
}
