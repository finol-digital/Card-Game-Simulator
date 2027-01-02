/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using Cgs;
using Cgs.Play.Multiplayer;

namespace Tests.PlayMode
{
    /// <summary>A guest in the same process as the host, so it does not use the host's screen as its own.</summary>
    public class SeatTestPlayer : CgsNetPlayer
    {
        /// <summary>Whether the seat was kept for this guest, once that is decided.</summary>
        public bool? HasKeptSeat { get; private set; }

        public bool IsWaiting { get; private set; }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
                base.OnNetworkSpawn();
        }

        internal override void ShowSeatWait()
        {
            IsWaiting = true;
        }

        internal override void StartPlaying(bool hasSeat, int handCount)
        {
            IsWaiting = false;
            HasKeptSeat = hasSeat;
            if (hasSeat)
                return;
            RequestPointsUpdate(CardGameManager.Current.GameStartPointsCount);
            RequestNewHand("Hand");
        }
    }
}
