/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using UnityEngine;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>Where and how large a card is shown, in the world.</summary>
    public readonly struct CardPose
    {
        private const float PositionTolerance = 1f;
        private const float RotationTolerance = 0.5f;
        private const float ScaleTolerance = 0.01f;

        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public float Scale { get; }

        public CardPose(Vector3 position, Quaternion rotation, float scale)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        // The y scale, since turning a card over animates its x scale
        public CardPose(Transform transform) : this(transform.position, transform.rotation, transform.lossyScale.y)
        {
        }

        public bool IsSameAs(CardPose other)
        {
            return Vector2.Distance(Position, other.Position) <= PositionTolerance &&
                   Quaternion.Angle(Rotation, other.Rotation) <= RotationTolerance &&
                   Mathf.Abs(Scale - other.Scale) <= ScaleTolerance;
        }

        /// <summary>The pose part of the way to another, starting fast and slowing down as it arrives.</summary>
        public CardPose EaseTo(CardPose target, float progress)
        {
            var remaining = 1 - Mathf.Clamp01(progress);
            var eased = 1 - remaining * remaining * remaining;
            return new CardPose(Vector3.LerpUnclamped(Position, target.Position, eased),
                Quaternion.SlerpUnclamped(Rotation, target.Rotation, eased),
                Mathf.LerpUnclamped(Scale, target.Scale, eased));
        }

        public void ApplyTo(Transform transform)
        {
            transform.SetPositionAndRotation(Position, Rotation);
            var parentScale = transform.parent != null ? transform.parent.lossyScale.y : 1;
            if (!Mathf.Approximately(parentScale, 0))
                transform.localScale = Vector3.one * (Scale / parentScale);
        }
    }
}
