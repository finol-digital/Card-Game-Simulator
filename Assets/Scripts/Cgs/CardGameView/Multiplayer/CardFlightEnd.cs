/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Play;
using Cgs.Play.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Where a card moves from or to. The table, the hands and the stack viewers can all move while the card does, so
    /// the pose is found again each frame.
    /// </summary>
    public sealed class CardFlightEnd
    {
        // The part of a card's height that has to be on the screen for a slot to count as visible
        private const float MinVisibleHeight = 0.2f;

        private readonly Vector3[] _corners = new Vector3[4];

        private Transform _space;
        private Vector3 _position;
        private Quaternion _rotation;
        private float _scale;
        private CardModel _card;
        private RectTransform _rect;
        private CgsNetPlayable _stack;
        private CgsNetPlayer _player;

        /// <summary>Whether cards here cannot be seen, so that they fade as they come and go.</summary>
        public bool IsHidden => _player is not null;

        /// <summary>The card that arrives here, if any.</summary>
        public CardModel Card => _card;

        private CardFlightEnd()
        {
        }

        /// <summary>Remembers where the transform is now, on the table if it is there, even once it is gone.</summary>
        public static CardFlightEnd At(Transform transform)
        {
            var pose = new CardPose(transform);
            var table = Table;
            return table != null && transform.IsChildOf(table)
                ? OnTable(table.InverseTransformPoint(pose.Position), Quaternion.Inverse(table.rotation) * pose.Rotation)
                : At(pose);
        }

        public static CardFlightEnd At(CardPose pose) =>
            new() { _position = pose.Position, _rotation = pose.Rotation, _scale = pose.Scale };

        public static CardFlightEnd OnTable(Vector2 position, Quaternion rotation) =>
            new() { _space = Table, _position = position, _rotation = rotation, _scale = 1 };

        public static CardFlightEnd AtCard(CardModel card) => new() { _card = card };

        /// <summary>A control that stands for cards that are not shown, such as the tab of a hand.</summary>
        public static CardFlightEnd AtRect(RectTransform rect) => new() { _rect = rect };

        /// <summary>The pose that a card has once it joins the stack, which can still be on its way there itself.</summary>
        public static CardFlightEnd OnStack(CgsNetPlayable stack) => new() { _stack = stack };

        /// <summary>Another player's hand, which is somewhere past their side of the table.</summary>
        public static CardFlightEnd AtHandOf(CgsNetPlayer player) => new() { _player = player };

        private static Transform Table =>
            PlayController.Instance != null ? PlayController.Instance.PlayAreaCardZone.transform : null;

        /// <summary>Returns false once this place no longer exists.</summary>
        public bool TryGetPose(out CardPose pose)
        {
            pose = default;
            if (_card is not null)
                return _card != null && !_card.ToDelete && TryGetCardPose(out pose);
            if (_rect is not null)
                return _rect != null && TryGetRectPose(_rect, out pose);

            if (_stack is not null)
                return _stack != null && !_stack.ToDelete && TryGetStackPose(_stack, out pose);
            if (_player is not null)
                return _player != null && Table != null && TryGetHandPose(out pose);

            if (_space is null)
                pose = new CardPose(_position, _rotation, _scale);
            else if (_space != null)
                pose = new CardPose(_space.TransformPoint(_position), _space.rotation * _rotation,
                    _space.lossyScale.y * _scale);
            else
                return false;
            return true;
        }

        private static bool TryGetStackPose(CgsNetPlayable stack, out CardPose pose)
        {
            var parent = stack.transform.parent;
            // The stack can still be moving and turning, so use where it moves and turns to
            pose = parent != null && parent == Table
                ? new CardPose(parent.TransformPoint(stack.SettledLocalPosition), parent.rotation * stack.Rotation,
                    parent.lossyScale.y)
                : new CardPose(stack.transform);
            return true;
        }

        private bool TryGetHandPose(out CardPose pose)
        {
            var rotations = CardGameManager.Current.GamePlayPlayerRotations;
            var seatRotation = rotations.Count > 0 ? rotations[_player.SeatIndex % rotations.Count] : 0;
            // Each player's table is turned so that their side is at the bottom of their screen
            var rotation = Quaternion.Euler(0, 0, -seatRotation);
            var direction = (Vector2)(rotation * Vector3.down);
            var halfSize = CardGameManager.PixelsPerInch * 0.5f *
                           new Vector2(CardGameManager.Current.PlayMatSize.X, CardGameManager.Current.PlayMatSize.Y);
            var distance = Mathf.Min(DistanceToEdge(halfSize.x, direction.x), DistanceToEdge(halfSize.y, direction.y));
            pose = new CardPose(Table.TransformPoint(distance * direction), Table.rotation * rotation,
                Table.lossyScale.y);
            return true;
        }

        private static float DistanceToEdge(float halfSize, float direction) =>
            Mathf.Approximately(direction, 0) ? float.MaxValue : halfSize / Mathf.Abs(direction);

        private bool TryGetCardPose(out CardPose pose)
        {
            pose = new CardPose(_card.transform);
            var drawer = PlayController.Instance != null ? PlayController.Instance.Drawer : null;
            if (drawer == null || _card.ParentCardZone == null ||
                !drawer.TryGetTab(_card.ParentCardZone, out var tab) || IsVisibleInRow())
                return true;
            return TryGetRectPose(tab, out pose);
        }

        private bool IsVisibleInRow()
        {
            if (!_card.gameObject.activeInHierarchy)
                return false;

            ((RectTransform)_card.transform).GetWorldCorners(_corners);
            var top = _corners[1].y;
            var height = top - _corners[0].y;
            var center = (_corners[0].x + _corners[2].x) / 2;
            var scrollRect = _card.GetComponentInParent<ScrollRect>();
            if (scrollRect == null)
                return true;
            ((RectTransform)scrollRect.transform).GetWorldCorners(_corners);
            return center >= _corners[0].x && center <= _corners[2].x && top >= MinVisibleHeight * height;
        }

        private bool TryGetRectPose(RectTransform rect, out CardPose pose)
        {
            rect.GetWorldCorners(_corners);
            var scale = Mathf.Abs(_corners[1].y - _corners[0].y) / CardArt.CardSize.y;
            pose = new CardPose((_corners[0] + _corners[2]) / 2, Quaternion.identity, scale);
            return true;
        }
    }
}
