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

        private enum Place
        {
            World,
            Table,
            Card,
            Rect,
            Stack,
            Hand
        }

        private Place _place;
        private Vector3 _position;
        private Quaternion _rotation;
        private float _scale;
        private CardModel _card;
        private RectTransform _rect;
        private CgsNetPlayable _stack;
        private CgsNetPlayer _player;

        /// <summary>Whether cards here cannot be seen, so that they fade as they come and go.</summary>
        public bool IsHidden => _place == Place.Hand;

        /// <summary>The card that arrives here, if any.</summary>
        public CardModel Card => _card;

        private CardFlightEnd()
        {
        }

        /// <summary>Remembers where the transform is now, on the table if it is there, even once it is gone.</summary>
        public static CardFlightEnd At(Transform transform)
        {
            var pose = new CardPose(transform);
            return HasTable && transform.IsChildOf(Table)
                ? OnTable(Table.InverseTransformPoint(pose.Position), Quaternion.Inverse(Table.rotation) * pose.Rotation)
                : At(pose);
        }

        public static CardFlightEnd At(CardPose pose) =>
            new() { _place = Place.World, _position = pose.Position, _rotation = pose.Rotation, _scale = pose.Scale };

        public static CardFlightEnd OnTable(Vector2 position, Quaternion rotation) =>
            new() { _place = Place.Table, _position = position, _rotation = rotation, _scale = 1 };

        public static CardFlightEnd AtCard(CardModel card) => new() { _place = Place.Card, _card = card };

        /// <summary>A control that stands for cards that are not shown, such as the tab of a hand.</summary>
        public static CardFlightEnd AtRect(RectTransform rect) => new() { _place = Place.Rect, _rect = rect };

        /// <summary>The pose that a card has once it joins the stack, which can still be on its way there itself.</summary>
        public static CardFlightEnd OnStack(CgsNetPlayable stack) => new() { _place = Place.Stack, _stack = stack };

        /// <summary>Another player's hand, which is somewhere past their side of the table.</summary>
        public static CardFlightEnd AtHandOf(CgsNetPlayer player) => new() { _place = Place.Hand, _player = player };

        private static bool HasTable => PlayController.Instance != null;

        private static Transform Table => PlayController.Instance.PlayAreaCardZone.transform;

        /// <summary>Returns false once this place no longer exists.</summary>
        public bool TryGetPose(out CardPose pose)
        {
            pose = default;
            switch (_place)
            {
                case Place.Card:
                    return _card != null && !_card.ToDelete && TryGetCardPose(out pose);
                case Place.Rect:
                    return _rect != null && TryGetRectPose(_rect, out pose);
                case Place.Stack:
                    return _stack != null && !_stack.ToDelete && TryGetStackPose(_stack, out pose);
                case Place.Hand:
                    return _player != null && HasTable && TryGetHandPose(out pose);
                case Place.Table:
                    if (!HasTable)
                        return false;
                    pose = new CardPose(Table.TransformPoint(_position), Table.rotation * _rotation,
                        Table.lossyScale.y * _scale);
                    return true;
                default:
                    pose = new CardPose(_position, _rotation, _scale);
                    return true;
            }
        }

        private static bool TryGetStackPose(CgsNetPlayable stack, out CardPose pose)
        {
            var parent = stack.transform.parent;
            // The stack can still be moving and turning, so use where it moves and turns to
            pose = parent != null && HasTable && parent == Table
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
