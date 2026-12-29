/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using Cgs.Play;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Shows a card moving to a place that it already belongs to. This is only a picture: the card itself is at its
    /// destination from the start, where it is see-through until this arrives.
    /// </summary>
    [NoAutoStaticsCleanup]
    public sealed class CardFlight : MonoBehaviour
    {
        /// <summary>How long a card takes to move to its place, however far that is.</summary>
        public const float Duration = 0.3f;

        private const float Stagger = 0.06f;
        private const float MaxTotalStagger = 0.6f;

        private static readonly List<CardFlight> Flights = new();

        public static IReadOnlyList<CardFlight> Active => Flights;

        private CardArt _art;
        private CardFlightEnd _from;
        private CardFlightEnd _to;
        private CardFace _fromFace;
        private CardFace _toFace;
        private CardPose _start;
        private float _delay;
        private float _progress;

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Flights.Clear();
        }

        /// <summary>When a card starts to move if it is one of several that move together.</summary>
        public static float GetDelay(int index, int count) =>
            count < 2 ? 0 : index * Mathf.Min(Stagger, MaxTotalStagger / (count - 1));

        public static CardFlight Launch(CardFlightEnd from, CardFlightEnd to, CardFace fromFace, CardFace toFace,
            float delay = 0)
        {
            // The same canvas that dragged cards are on
            if (from == null || PlayController.Instance == null || !PlayController.Instance.isActiveAndEnabled ||
                !PlayController.Instance.TryGetComponent<Canvas>(out var canvas) || !from.TryGetPose(out var start))
                return null;

            var art = CardArt.Create("Card Flight", canvas.transform, CardArt.CardSize);
            var flight = art.gameObject.AddComponent<CardFlight>();
            flight._art = art;
            flight._from = from;
            flight._to = to;
            flight._fromFace = fromFace;
            flight._toFace = toFace;
            flight._start = start;
            flight._delay = delay;
            art.Show(fromFace);
            // Cards that wait for their turn have not left yet
            art.SetOpacity(delay > 0 || from.IsHidden ? 0 : 1);
            start.ApplyTo(art.transform);
            Flights.Add(flight);
            if (to.Card != null)
                to.Card.StartArriving(flight);
            return flight;
        }

        /// <summary>Brings a card that was not there yet when this started, unless this has ended.</summary>
        public void RedirectTo(CardModel card)
        {
            if (!Flights.Contains(this))
                return;

            _to = CardFlightEnd.AtCard(card);
            card.StartArriving(this);
        }

        public static void EndAll()
        {
            for (var i = Flights.Count - 1; i >= 0; i--)
                Flights[i].End();
        }

        // After layouts and drags have moved the destination
        private void LateUpdate()
        {
            if (!_to.TryGetPose(out var end))
            {
                End();
                return;
            }

            if (_delay > 0)
            {
                _delay -= Time.deltaTime;
                if (_delay > 0)
                    return;
                if (_from.TryGetPose(out var start))
                    _start = start;
                _art.SetOpacity(_from.IsHidden ? 0 : 1);
            }

            _progress += Time.deltaTime / Duration;
            if (_progress >= 1 || _start.IsSameAs(end) && _fromFace.IsSameAs(_toFace))
            {
                End();
                return;
            }

            var pose = _start.EaseTo(end, _progress);
            pose.ApplyTo(transform);
            if (_from.IsHidden || _to.IsHidden)
                _art.SetOpacity(Mathf.Clamp01(2 * (_from.IsHidden ? _progress : 1 - _progress)));
            if (_fromFace.IsSameAs(_toFace))
                return;

            // Turn the card over halfway
            _art.Show(_progress < 0.5f ? _fromFace : _toFace);
            var scale = transform.localScale;
            scale.x *= Mathf.Abs(Mathf.Cos(Mathf.PI * _progress));
            transform.localScale = scale;
        }

        /// <summary>Ends this at once, which shows the card that it brings.</summary>
        public void End()
        {
            if (!Flights.Remove(this))
                return;

            if (_to.Card != null)
                _to.Card.StopArriving(this);
            // Destroy waits until the end of the frame
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (Flights.Remove(this) && _to.Card != null)
                _to.Card.StopArriving(this);
        }
    }
}
