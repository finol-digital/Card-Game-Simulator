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
        private Sprite _backSprite;

        // Holds this card's place in a row or column that will capture it from the open table
        private RectTransform _captureSlot;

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

        private void Refresh()
        {
            if (_cardModel == null || transform.parent == null ||
                !transform.parent.TryGetComponent<CardZone>(out var cardZone))
                return;

            // The card has not been added to a zone yet, so anticipate which zone it lands in and what that does to it
            var landing = (RectTransform)transform;
            var captureZone = FindCaptureZone(cardZone, out var capturePosition);
            if (captureZone != null)
            {
                cardZone = captureZone;
                landing = HoldCaptureSlot(captureZone, capturePosition);
            }
            else
                ReleaseCaptureSlot();

            // A facedown card stays secret until it is actually dropped, even if the zone will turn it faceup
            var isFacedown = _cardModel.IsFacedown ||
                             cardZone.DefaultFace == FacePreference.Down && !_cardModel.Value.IsBackFaceCard;
            ShowCard(isFacedown ? null : _cardModel.Value, _cardModel.Value.BackFaceId);

            var artTransform = _art.transform;
            if (cardZone.DoesStraightenCards)
                artTransform.rotation = Quaternion.identity;
            else if (cardZone.DefaultCardRotation != 0)
                artTransform.rotation =
                    cardZone.transform.rotation * Quaternion.Euler(0, 0, cardZone.DefaultCardRotation);
            else
                artTransform.rotation = _cardModel.transform.rotation;
            artTransform.position = cardZone.Type == CardZoneType.Area
                ? cardZone.transform.TransformPoint(CgsNetPlayable.CalculateGridPosition(landing.localPosition))
                : landing.position;

            ShareWithOtherPlayers(isFacedown);
        }

        // A card dropped on the open table is captured by a row or column under its center, before or after it snaps
        // to the grid, even while the pointer itself is outside of that zone (see CardModel.MoveToOverlappingCardZone)
        private CardZone FindCaptureZone(CardZone cardZone, out Vector2 position)
        {
            position = transform.position;
            if (PlayController.Instance == null || cardZone != PlayController.Instance.PlayAreaCardZone)
                return null;

            // Stacks and other drop areas under the pointer take the card first
            var dropTarget = _cardModel.DropTarget;
            if (dropTarget != null && dropTarget.gameObject != _cardModel.gameObject &&
                (PlaySettings.AutoStackCards || !dropTarget.TryGetComponent<CardModel>(out _)))
                return null;

            var captureZone = PlayController.Instance.FindCardZoneAt(position);
            if (captureZone != null)
                return captureZone;

            position = cardZone.transform.TransformPoint(
                CgsNetPlayable.CalculateGridPosition(transform.localPosition));
            return PlayController.Instance.FindCardZoneAt(position);
        }

        private RectTransform HoldCaptureSlot(CardZone captureZone, Vector2 position)
        {
            if (_captureSlot == null || _captureSlot.parent != captureZone.transform)
            {
                ReleaseCaptureSlot();
                _captureSlot = (RectTransform)new GameObject("Capture Slot", typeof(RectTransform)).transform;
                _captureSlot.SetParent(captureZone.transform, false);
                _captureSlot.sizeDelta = ((RectTransform)transform).sizeDelta;
            }

            captureZone.UpdateLayout(_captureSlot, position);
            return _captureSlot;
        }

        private void ReleaseCaptureSlot()
        {
            if (_captureSlot != null)
                Destroy(_captureSlot.gameObject);
            _captureSlot = null;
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
            if (_game == CardGameManager.Current && _card == card && _backFaceId == backFaceId &&
                _backSprite == backSprite)
                return;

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
            ReleaseCaptureSlot();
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
