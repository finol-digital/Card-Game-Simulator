/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Matches the cards that the server creates with where they came from. Either can be known first.
    /// </summary>
    public sealed class CardArrivals
    {
        /// <summary>How long another player's card can take to appear before it is shown moving without it.</summary>
        public const float OthersWaitSeconds = 1f;

        /// <summary>How long this player's own card can take to appear.</summary>
        public const float OwnWaitSeconds = 5f;

        private sealed class Origin
        {
            public CardFlightEnd From;
            public CardFace Face;
            public float Delay;
            // Only set for other players' cards, which keep showing the same face, and move here if there is no card
            public CardFlightEnd Fallback;
            public float ExpiryTime;
        }

        private readonly Dictionary<(NetworkManager, CardOperation), Origin> _origins = new();
        private readonly Dictionary<(NetworkManager, CardOperation), (CardModel Card, float ExpiryTime)> _cards = new();
        private readonly Dictionary<(NetworkManager, CardOperation), (CardArt Art, float ExpiryTime)> _standIns = new();

        // Cards of other players that are shown moving without the card itself, which can still appear
        private readonly Dictionary<(NetworkManager, CardOperation), CardFlight> _fallbacks = new();

        /// <summary>Shows a card that this player moves coming from here, once the server creates it.</summary>
        public void ExpectOwn(NetworkManager network, CardOperation operation, CardFlightEnd from, CardFace face,
            float delay = 0)
        {
            Expect((network, operation), new Origin
            {
                From = from, Face = face, Delay = delay, ExpiryTime = Time.unscaledTime + OwnWaitSeconds
            });
        }

        /// <summary>Shows a card that another player moved, even if the card itself does not appear in time.</summary>
        public void ExpectOther(NetworkManager network, CardOperation operation, CardFlightEnd from, CardFace face,
            CardFlightEnd fallback, float delay)
        {
            Expect((network, operation), new Origin
            {
                From = from, Face = face, Delay = delay, Fallback = fallback,
                ExpiryTime = Time.unscaledTime + OthersWaitSeconds
            });
        }

        private void Expect((NetworkManager, CardOperation) key, Origin origin)
        {
            if (_cards.Remove(key, out var ready) && ready.Card != null)
                Launch(origin, ready.Card);
            else
                _origins[key] = origin;
        }

        public void StopExpecting(NetworkManager network, CardOperation operation)
        {
            _origins.Remove((network, operation));
        }

        /// <summary>Keeps showing a dropped card until the server creates the card that replaces it.</summary>
        public void AddStandIn(NetworkManager network, CardOperation operation, CardArt art)
        {
            _standIns[(network, operation)] = (art, Time.unscaledTime + OwnWaitSeconds);
        }

        public bool HasStandIn(NetworkManager network, CardOperation operation)
        {
            return _standIns.ContainsKey((network, operation));
        }

        /// <summary>Reports a created card once it can be shown where it belongs.</summary>
        public void OnCardReady(CardModel card, CardOperation operation)
        {
            var key = (card.NetworkManager, operation);
            if (_standIns.Remove(key, out var standIn))
                DestroyArt(standIn.Art);
            else if (_origins.Remove(key, out var origin))
                Launch(origin, card);
            else if (_fallbacks.Remove(key, out var fallback))
                fallback.RedirectTo(card);
            else
                _cards[key] = (card, Time.unscaledTime + OthersWaitSeconds);
        }

        private static void Launch(Origin origin, CardModel card)
        {
            CardFlight.Launch(origin.From, CardFlightEnd.AtCard(card), origin.Face,
                origin.Fallback != null ? origin.Face : CardFace.Of(card.Value, card.IsFacedown), origin.Delay);
        }

        public void RemoveExpired()
        {
            var now = Time.unscaledTime;
            if (_cards.Count > 0)
                foreach (var key in _cards.Where(pair => pair.Value.ExpiryTime < now).Select(pair => pair.Key).ToList())
                    _cards.Remove(key);

            if (_standIns.Count > 0)
                foreach (var key in _standIns.Where(pair => pair.Value.ExpiryTime < now).Select(pair => pair.Key)
                             .ToList())
                {
                    DestroyArt(_standIns[key].Art);
                    _standIns.Remove(key);
                }

            if (_fallbacks.Count > 0)
                foreach (var key in _fallbacks.Where(pair => pair.Value == null).Select(pair => pair.Key).ToList())
                    _fallbacks.Remove(key);

            if (_origins.Count == 0)
                return;
            foreach (var key in _origins.Where(pair => pair.Value.ExpiryTime < now).Select(pair => pair.Key).ToList())
            {
                _origins.Remove(key, out var origin);
                if (origin.Fallback == null)
                    continue;
                var flight = CardFlight.Launch(origin.From, origin.Fallback, origin.Face, origin.Face, origin.Delay);
                if (flight != null)
                    _fallbacks[key] = flight;
            }
        }

        public void Clear()
        {
            foreach (var standIn in _standIns.Values)
                DestroyArt(standIn.Art);
            _standIns.Clear();
            _origins.Clear();
            _cards.Clear();
            _fallbacks.Clear();
        }

        private static void DestroyArt(CardArt art)
        {
            if (art == null)
                return;
            // Destroy waits until the end of the frame, and the row must close the gap now
            art.gameObject.SetActive(false);
            art.transform.SetParent(null);
            Object.Destroy(art.gameObject);
        }
    }
}
