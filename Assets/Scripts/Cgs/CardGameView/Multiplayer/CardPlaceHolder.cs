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

        public CardModel MovingCard => _cardModel;

        // The art is a child, so that it can be turned and snapped to the grid without affecting the zone's layout
        private Image _art;
        private UnityCardGame _game;
        // Null while facedown
        private UnityCard _card;
        private UnityCard _imageCard;
        private string _backFaceId;
        private Sprite _backSprite;

        public bool UsesOrientedImage => true;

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
            // The game's size and art can still change while a joining player loads the host's game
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

        /// <summary>Where the card will be shown once it lands, which can differ from where it is dropped.</summary>
        public CardPose Landing
        {
            get
            {
                Refresh();
                return new CardPose(_art.transform);
            }
        }

        /// <summary>
        /// Finds the row that will capture the card once it is dropped on the open table, if any.
        /// </summary>
        public bool TryGetCaptureRow(out CardZone row, out Vector3 position)
        {
            Refresh();
            row = _captureRow;
            position = _capturePosition;
            return row != null;
        }

        private CardZone _captureRow;
        private Vector3 _capturePosition;

        private void Refresh()
        {
            if (_cardModel == null || transform.parent == null ||
                !transform.parent.TryGetComponent<CardZone>(out var cardZone))
                return;

            _captureRow = null;
            var landing = FindLanding(cardZone);
            ShowCard(landing.IsFacedown ? null : _cardModel.Value, _cardModel.Value.BackFaceId);
            _art.transform.SetPositionAndRotation(landing.Position, landing.Rotation);
            ShareWithOtherPlayers(landing.IsFacedown);
        }

        // The card has not been dropped yet, so anticipate where that will put it and what that will do to it.
        // Cards dropped on the open table can join a card or stack, or be captured by a row or column under their
        // center, before or after they snap to the grid, even while the pointer itself is elsewhere
        // (see CardModel.PostDragPlayable, CardZone.OnAdd, CardModel.SnapToGrid, and PlayController.AddCardToPlayArea).
        private (Vector3 Position, Quaternion Rotation, bool IsFacedown) FindLanding(CardZone cardZone)
        {
            var position = transform.position;
            if (cardZone.Type != CardZoneType.Area)
                return LandInZone(cardZone, position);

            var gridPosition = CgsNetPlayable.CalculateGridPosition(transform.localPosition);
            var snappedPosition = cardZone.transform.TransformPoint(gridPosition);
            var playController = PlayController.Instance;
            if (playController == null || cardZone != playController.PlayAreaCardZone)
                return LandInZone(cardZone, snappedPosition);

            var dropTarget = _cardModel.DropTarget;
            if (dropTarget != null && dropTarget.gameObject != _cardModel.gameObject)
            {
                if (dropTarget.TryGetComponent<CgsNetPlayable>(out var target) &&
                    (target is CardStack || target is CardModel && PlaySettings.AutoStackCards))
                    return LandOnStack(target);
                // Other drop areas under the pointer take the card first
                if (target is not CardModel)
                    return LandInZone(cardZone, snappedPosition);
            }

            var captureZone = playController.FindCardZoneAt(position);
            if (captureZone != null)
                return LandInRow(captureZone, position);

            var autoStackTarget = PlaySettings.AutoStackCards ? _cardModel.FindAutoStackTarget(gridPosition) : null;
            if (autoStackTarget != null)
                return LandOnStack(autoStackTarget);

            captureZone = playController.FindCardZoneAt(snappedPosition);
            return captureZone != null
                ? LandInRow(captureZone, snappedPosition)
                : LandInZone(cardZone, snappedPosition);
        }

        private (Vector3, Quaternion, bool) LandInRow(CardZone row, Vector2 position)
        {
            _captureRow = row;
            _capturePosition = position;
            return LandInZone(row, row.CalculateLandingPosition(((RectTransform)transform).sizeDelta, position));
        }

        private (Vector3, Quaternion, bool) LandInZone(CardZone cardZone, Vector3 position)
        {
            var rotation = _cardModel.transform.rotation;
            if (cardZone.DoesStraightenCards)
                rotation = Quaternion.identity;
            else if (cardZone.DefaultCardRotation != 0)
                rotation = cardZone.transform.rotation * Quaternion.Euler(0, 0, cardZone.DefaultCardRotation);

            // A facedown card stays secret until it is actually dropped, even if the zone will turn it faceup
            var isFacedown = _cardModel.IsFacedown ||
                             cardZone.DefaultFace == FacePreference.Down && !_cardModel.Value.IsBackFaceCard;
            return (position, rotation, isFacedown);
        }

        private (Vector3, Quaternion, bool) LandOnStack(CgsNetPlayable target)
        {
            // Two cards make a new stack, which merges into any stack that it would overlap
            if (target is CardModel && PlayController.Instance.FindOverlappingStack(target.Position, target.Rotation)
                    is { } overlappingStack)
                target = overlappingStack;

            var isTargetFacedown = target switch
            {
                CardStack cardStack => !cardStack.IsTopFaceup,
                CardModel cardModel => cardModel.IsFacedown,
                _ => false
            };
            // The target can still be turning, so use the rotation that it is turning to
            var rotation = target.transform.parent.rotation * target.Rotation;
            return (target.transform.position, rotation, _cardModel.IsFacedown || isTargetFacedown);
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
            var backSprite = CardModel.GetCardBackImageSprite(backFaceId);
            if (_game == CardGameManager.Current && _card == card && _backFaceId == backFaceId)
            {
                if (_backSprite == backSprite)
                    return;

                // Registering the card again could unload its art, so only replace the back where it shows
                _backSprite = backSprite;
                if (card?.ImageSprite == null)
                    SetImageSprite(null);
                return;
            }

            _card?.UnregisterDisplay(this, false);
            _game = CardGameManager.Current;
            _card = card;
            _backFaceId = backFaceId;
            _backSprite = backSprite;
            // The card back shows until the card's own art has loaded
            SetImageCard(null);
            SetImageSprite(null);
            card?.RegisterDisplay(this);
        }

        public void SetImageCard(UnityCard card)
        {
            _imageCard = card;
            // Localized art can show even when the card has no other art to load
            if (card != null)
                SetImageSprite(card.OrientedImageSprite);
        }

        public void SetImageSprite(Sprite imageSprite)
        {
            if (_imageCard != null)
                GameContentImage.Set(_art, _imageCard.Game, imageSprite != null ? imageSprite : _backSprite, true,
                    "cardImages", _imageCard.Id);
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
