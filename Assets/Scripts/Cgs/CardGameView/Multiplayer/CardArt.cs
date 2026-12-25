/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.GameContent;
using FinolDigital.Cgs.Json.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>What an image of a card shows: the card itself while faceup, or only its back while facedown.</summary>
    public readonly struct CardFace
    {
        // Null while facedown
        public UnityCard Card { get; }
        public string BackFaceId { get; }

        private CardFace(UnityCard card, string backFaceId)
        {
            Card = card;
            BackFaceId = backFaceId;
        }

        public static CardFace Of(UnityCard card, bool isFacedown) => new(isFacedown ? null : card, card?.BackFaceId);

        public static CardFace Back(string backFaceId) => new(null, backFaceId);

        /// <summary>
        /// The custom back of this card, if any. The other face of a double-faced card is another card, which would
        /// give this card away, so only the ids of actual card backs can be shared.
        /// </summary>
        public static string GetSharedBackFaceId(UnityCard card)
        {
            var backFaceId = card?.BackFaceId;
            return !string.IsNullOrEmpty(backFaceId) &&
                   CardGameManager.Current.CardBackFaceImageSprites.ContainsKey(backFaceId)
                ? backFaceId
                : string.Empty;
        }

        public bool IsSameAs(CardFace other) => Card == other.Card && BackFaceId == other.BackFaceId;
    }

    /// <summary>
    /// Shows the art of a card without being a card, for example where a card will end up or as it moves there.
    /// </summary>
    public class CardArt : MonoBehaviour, ICardDisplay, ICardPresentationDisplay
    {
        private Image _image;
        private UnityCardGame _game;
        private CardFace _face;
        private UnityCard _imageCard;
        private Sprite _backSprite;

        public bool UsesOrientedImage => true;

        public static Vector2 CardSize => CardGameManager.PixelsPerInch *
                                          new Vector2(CardGameManager.Current.CardSize.X,
                                              CardGameManager.Current.CardSize.Y);

        public static CardArt Create(string name, Transform parent, Vector2 size)
        {
            var image = new GameObject(name, typeof(RectTransform)).AddComponent<Image>();
            image.transform.SetParent(parent, false);
            image.rectTransform.sizeDelta = size;
            image.raycastTarget = false;
            var art = image.gameObject.AddComponent<CardArt>();
            art._image = image;
            return art;
        }

        public void SetOpacity(float opacity)
        {
            _image.color = new Color(1, 1, 1, opacity);
        }

        public void Show(CardFace face)
        {
            var backSprite = CardModel.GetCardBackImageSprite(face.BackFaceId);
            if (_game == CardGameManager.Current && _face.IsSameAs(face))
            {
                if (_backSprite == backSprite)
                    return;

                // Registering the card again could unload its art, so only replace the back where it shows
                _backSprite = backSprite;
                if (face.Card?.ImageSprite == null)
                    SetImageSprite(null);
                return;
            }

            _face.Card?.UnregisterDisplay(this, false);
            _game = CardGameManager.Current;
            _face = face;
            _backSprite = backSprite;
            // The card back shows until the card's own art has loaded
            SetImageCard(null);
            SetImageSprite(null);
            face.Card?.RegisterDisplay(this);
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
                GameContentImage.Set(_image, _imageCard.Game, imageSprite != null ? imageSprite : _backSprite, true,
                    "cardImages", _imageCard.Id);
            else
                CardModel.SetCardBackImage(_image, _face.BackFaceId);
        }

        protected void OnDestroy()
        {
            if (!CardGameManager.IsQuitting)
                _face.Card?.UnregisterDisplay(this, false);
        }
    }
}
