/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using Cgs.GameContent;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Where a player's dragged card will end up. The pose is local to the play area, which all players share.
    /// </summary>
    public struct CardPlaceHolderState : INetworkSerializable, IEquatable<CardPlaceHolderState>
    {
        // Public mutable fields are required so Netcode can (de)serialize them by ref,
        // matching the existing CardSpawnParams DTO; hence S1104 is not applicable.
#pragma warning disable S1104
        public bool IsVisible;
        public bool IsFacedown;
        // The card while faceup, but only the custom card back, if any, while facedown, to keep the card secret
        public CgsNetString ArtId;
        public Vector2 Position;
        public float Rotation;
#pragma warning restore S1104

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref IsVisible);
            if (!IsVisible)
                return;

            serializer.SerializeValue(ref IsFacedown);
            serializer.SerializeValue(ref ArtId);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
        }

        public bool Equals(CardPlaceHolderState other)
        {
            return IsVisible == other.IsVisible && IsFacedown == other.IsFacedown && Position == other.Position &&
                   Mathf.Approximately(Rotation, other.Rotation) && ArtId.Equals(other.ArtId);
        }

        public override bool Equals(object obj)
        {
            return obj is CardPlaceHolderState other && Equals(other);
        }

        public override int GetHashCode()
        {
            // Equals tolerates small differences in the pose, so the pose cannot be part of the hash
            return HashCode.Combine(IsVisible, IsFacedown, ArtId.ToString());
        }
    }

    /// <summary>
    /// Shows semi-transparent art of a card where that card will end up.
    /// </summary>
    public class CardPlaceHolder : MonoBehaviour, ICardDisplay, ICardPresentationDisplay
    {
        public const float Opacity = 0.5f;

        // Null when this shows another player's placeholder
        private CardModel _cardModel;

        // The art is a child, so that it can be turned and snapped to the grid without affecting the zone's layout
        private Image _art;
        private UnityCardGame _game;
        // Null while facedown
        private UnityCard _card;
        private UnityCard _imageCard;
        private string _backFaceId;

        public bool UsesOrientedImage => true;

        /// <summary>
        /// Whether this shows art from the current game. A joining player may still be loading the host's game.
        /// </summary>
        public bool IsUpToDate => gameObject.activeSelf && _game == CardGameManager.Current;

        public static CardPlaceHolder Create(CardModel cardModel, CardZone cardZone)
        {
            var placeHolder = Create(cardModel.gameObject.name + "(PlaceHolder)", cardZone.transform,
                ((RectTransform)cardModel.transform).sizeDelta);
            placeHolder._cardModel = cardModel;
            placeHolder.Refresh();
            return placeHolder;
        }

        public static CardPlaceHolder CreateRemote(CardZone playAreaCardZone)
        {
            return Create("Remote (PlaceHolder)", playAreaCardZone.transform, Vector2.zero);
        }

        private static CardPlaceHolder Create(string name, Transform parent, Vector2 size)
        {
            var rectTransform = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rectTransform.SetParent(parent, false);
            rectTransform.sizeDelta = size;
            rectTransform.localPosition = Vector2.zero;

            var art = new GameObject("Art", typeof(RectTransform)).AddComponent<Image>();
            art.transform.SetParent(rectTransform, false);
            ((RectTransform)art.transform).sizeDelta = size;
            art.raycastTarget = false;
            art.color = new Color(1, 1, 1, Opacity);

            var placeHolder = rectTransform.gameObject.AddComponent<CardPlaceHolder>();
            placeHolder._art = art;
            return placeHolder;
        }

        public void ShowRemote(CardPlaceHolderState state)
        {
            UnityCard card = null;
            if (!state.IsFacedown && !CardGameManager.Current.Cards.TryGetValue(state.ArtId, out card))
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);
            var cardSize = new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);
            ((RectTransform)transform).sizeDelta = CardGameManager.PixelsPerInch * cardSize;
            _art.rectTransform.sizeDelta = CardGameManager.PixelsPerInch * cardSize;
            transform.localPosition = state.Position;
            transform.localRotation = Quaternion.Euler(0, 0, state.Rotation);
            ShowCard(card, card != null ? card.BackFaceId : state.ArtId);
        }

        protected void LateUpdate()
        {
            Refresh();
        }

        private void Refresh()
        {
            if (_cardModel == null || transform.parent == null ||
                !transform.parent.TryGetComponent<CardZone>(out var cardZone))
                return;

            // The card has not been added to the zone yet, so anticipate what the zone will do to it
            var isFacedown = cardZone.DefaultFace switch
            {
                FacePreference.Down => true,
                FacePreference.Up => false,
                _ => _cardModel.IsFacedown
            } && !_cardModel.Value.IsBackFaceCard;
            ShowCard(isFacedown ? null : _cardModel.Value, _cardModel.Value.BackFaceId);

            var artTransform = _art.transform;
            artTransform.rotation = cardZone.DefaultCardRotation != 0
                ? cardZone.transform.rotation * Quaternion.Euler(0, 0, cardZone.DefaultCardRotation)
                : _cardModel.transform.rotation;
            artTransform.localPosition = cardZone.Type == CardZoneType.Area
                ? CgsNetPlayable.CalculateGridPosition(transform.localPosition) - (Vector2)transform.localPosition
                : Vector2.zero;

            ShareWithOtherPlayers(isFacedown);
        }

        private void ShareWithOtherPlayers(bool isFacedown)
        {
            var player = CgsNetManager.Instance != null ? CgsNetManager.Instance.LocalPlayer : null;
            if (player == null || PlayController.Instance == null)
                return;

            // Hands and stack viewers are private to this player
            var playAreaTransform = PlayController.Instance.PlayAreaCardZone.transform;
            if (!transform.IsChildOf(playAreaTransform))
                return;

            // The back of a double-faced card is another card, so share only the ids of actual card backs
            var backFaceId = _cardModel.Value.BackFaceId;
            var sharedBackFaceId = !string.IsNullOrEmpty(backFaceId) &&
                                   CardGameManager.Current.CardBackFaceImageSprites.ContainsKey(backFaceId)
                ? backFaceId
                : string.Empty;
            var artTransform = _art.transform;
            player.SharePlaceHolder(this, new CardPlaceHolderState
            {
                IsVisible = true,
                IsFacedown = isFacedown,
                ArtId = isFacedown ? sharedBackFaceId : _cardModel.Id,
                Position = playAreaTransform.InverseTransformPoint(artTransform.position),
                Rotation = (Quaternion.Inverse(playAreaTransform.rotation) * artTransform.rotation).eulerAngles.z
            });
        }

        private void ShowCard(UnityCard card, string backFaceId)
        {
            if (_game == CardGameManager.Current && _card == card && _backFaceId == backFaceId)
                return;

            _card?.UnregisterDisplay(this, false);
            _game = CardGameManager.Current;
            _card = card;
            _backFaceId = backFaceId;
            // The card back shows until the card's own art has loaded
            SetImageCard(null);
            SetImageSprite(null);
            card?.RegisterDisplay(this);
        }

        public void SetImageCard(UnityCard card)
        {
            _imageCard = card;
        }

        public void SetImageSprite(Sprite imageSprite)
        {
            if (_imageCard != null && imageSprite != null)
                GameContentImage.Set(_art, _imageCard.Game, imageSprite, true, "cardImages", _imageCard.Id);
            else
                CardModel.SetCardBackImage(_art, _backFaceId);
        }

        protected void OnDisable()
        {
            // The card may already be destroyed, eg when stacked, but the other players must still stop seeing this
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.StopSharingPlaceHolder(this);
        }

        protected void OnDestroy()
        {
            if (!CardGameManager.IsQuitting)
                _card?.UnregisterDisplay(this, false);
        }
    }
}
