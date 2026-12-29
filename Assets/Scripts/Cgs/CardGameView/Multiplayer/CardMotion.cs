/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json.Unity;
using Unity.Netcode;
using UnityEngine;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Tells which request of which player created a card, so that the card can be matched to where it came from.
    /// </summary>
    public struct CardOperation : INetworkSerializeByMemcpy, IEquatable<CardOperation>
    {
        // Public mutable fields are required so Netcode can (de)serialize them by ref,
        // matching the existing CardSpawnParams DTO; hence S1104 is not applicable.
#pragma warning disable S1104
        public ulong Actor;
        // Zero if no request is waiting for the card
        public int Id;
#pragma warning restore S1104

        public CardOperation(ulong actor, int id)
        {
            Actor = actor;
            Id = id;
        }

        public bool Equals(CardOperation other) => Actor == other.Actor && Id == other.Id;

        public override bool Equals(object obj) => obj is CardOperation other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Actor, Id);
    }

    /// <summary>Where a card moves from or to for the other players: a pose on the table, or the player's hand.</summary>
    public struct CardMotionEnd : INetworkSerializable
    {
#pragma warning disable S1104
        public bool IsHand;
        public Vector2 Position;
        public float Rotation;
#pragma warning restore S1104

        public static CardMotionEnd Hand => new() { IsHand = true };

        private static Transform Table => PlayController.Instance.PlayAreaCardZone.transform;

        public bool IsValid => IsHand || float.IsFinite(Position.x) && float.IsFinite(Position.y) &&
            float.IsFinite(Rotation);

        public bool IsSameAs(CardMotionEnd other) => IsHand == other.IsHand && (IsHand ||
            Vector2.Distance(Position, other.Position) < 1f &&
            Mathf.Abs(Mathf.DeltaAngle(Rotation, other.Rotation)) < 1f);

        public static CardMotionEnd OnTable(Vector2 position, Quaternion rotation) =>
            new() { Position = position, Rotation = rotation.eulerAngles.z };

        public static CardMotionEnd At(CardPose pose) => OnTable(Table.InverseTransformPoint(pose.Position),
            Quaternion.Inverse(Table.rotation) * pose.Rotation);

        /// <summary>Where the card or stack is, or where it is about to be if it is still moving there.</summary>
        public static CardMotionEnd Of(CgsNetPlayable playable) => playable.transform.parent == Table
            ? OnTable(playable.SettledLocalPosition, playable.Rotation)
            : At(new CardPose(playable.transform));

        public readonly CardFlightEnd ToFlightEnd(CgsNetPlayer player) => IsHand
            ? CardFlightEnd.AtHandOf(player)
            : CardFlightEnd.OnTable(Position, Quaternion.Euler(0, 0, Rotation));

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref IsHand);
            if (IsHand)
                return;

            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
        }
    }

    /// <summary>
    /// Describes a card that a player moved, so that the other players see it move. This never says which card it is
    /// unless the card is faceup on the table both before and after.
    /// </summary>
    public struct CardMotion : INetworkSerializable
    {
#pragma warning disable S1104
        public CardMotionEnd From;
        public CardMotionEnd To;
        public bool IsFacedown;
        // The card while faceup, but only the custom card back, if any, while facedown, to keep the card secret
        public CgsNetString ArtId;
        // The request that created a card at the destination, or zero if there is no such card
        public int Operation;
        public float Delay;
#pragma warning restore S1104

        public static CardMotion Of(UnityCard card, bool isPublic, CardMotionEnd from, CardMotionEnd to) => new()
        {
            From = from,
            To = to,
            IsFacedown = !isPublic,
            ArtId = isPublic ? card.Id : CardFace.GetSharedBackFaceId(card)
        };

        public CardFace Face
        {
            get
            {
                if (IsFacedown)
                    return CardFace.Back(ArtId);
                return CardGameManager.Current.Cards.TryGetValue(ArtId, out var card)
                    ? CardFace.Of(card, false)
                    : CardFace.Back(string.Empty);
            }
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref From);
            serializer.SerializeValue(ref To);
            serializer.SerializeValue(ref IsFacedown);
            serializer.SerializeValue(ref ArtId);
            serializer.SerializeValue(ref Operation);
            serializer.SerializeValue(ref Delay);
        }
    }

    /// <summary>One of the cards that are played from a stack together.</summary>
    public struct StackCardPlay : INetworkSerializable
    {
#pragma warning disable S1104
        public int Index;
        public CgsNetString CardId;
        public Vector2 Position;
        public float Rotation;
        public int Operation;
#pragma warning restore S1104

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Index);
            serializer.SerializeValue(ref CardId);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
            serializer.SerializeValue(ref Operation);
        }
    }
}
