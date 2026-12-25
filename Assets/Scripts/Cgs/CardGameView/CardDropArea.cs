/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Play.Drawer;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Cgs.CardGameView
{
    public interface ICardDropHandler
    {
        void OnDrop(CardModel cardModel);
    }

    public class CardDropArea : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IDropHandler
    {
        public ICardDropHandler DropHandler { get; set; }

        public int? Index { get; set; }

        [SerializeField] bool isBlocker;

        public bool IsBlocker
        {
            get => isBlocker;
            set => isBlocker = value;
        }

        /// <summary>
        /// Finds the row that a card dropped here goes to, if this area belongs to a hand or a stack viewer.
        /// </summary>
        /// <param name="row">The row that takes the card.</param>
        /// <param name="isLeftmost">Whether the card goes to the leftmost slot, instead of the one at the pointer.</param>
        public bool TryGetRow(out CardZone row, out bool isLeftmost)
        {
            row = null;
            isLeftmost = false;
            var viewer = DropHandler as StackViewer;
            if (viewer == null || !viewer.TryGetRow(Index, out row))
                return false;

            // The scroll area that shows the row, including the empty space beside its cards, follows the pointer
            isLeftmost = !TryGetComponent<ScrollRect>(out _) || !row.transform.IsChildOf(transform);
            return true;
        }

        protected void OnTriggerEnter2D(Collider2D other)
        {
            var cardModel = other.GetComponent<CardModel>();
            if (cardModel == null || cardModel.ParentCardZone == null ||
                cardModel.ParentCardZone.Type != CardZoneType.Area || cardModel.gameObject == gameObject)
                return;

            cardModel.DropTarget = this;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            var cardModel = CardModel.GetPointerDrag(eventData);
            if (cardModel == null || cardModel.gameObject == gameObject)
                return;

            cardModel.DropTarget = this;
            cardModel.HighlightMode = HighlightMode.Off;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            var cardModel = CardModel.GetPointerDrag(eventData);
            if (cardModel != null && cardModel.DropTarget == this)
                cardModel.DropTarget = null;
        }

        public void OnDrop(PointerEventData eventData)
        {
            // The event system and PostDragPlayable can both deliver the same drop,
            // so a card that a drop has already consumed must not be added again
            var cardModel = CardModel.GetPointerDrag(eventData);
            // The pointer can reach this area in the same frame as the drop. A card that has a row moves to it.
            if (cardModel != null)
                cardModel.ResolveDropRow(eventData);
            if (cardModel == null || cardModel.ToDelete
                || cardModel.ParentCardZone != null && cardModel.ParentCardZone.Type != CardZoneType.Area
                || cardModel.PlaceHolderCardZone != null && cardModel.PlaceHolderCardZone.Type != CardZoneType.Area
                || cardModel.gameObject == gameObject)
                return;

            var drawerViewer = DropHandler as DrawerViewer;
            if (drawerViewer != null && Index != null)
            {
                var face = CardFace.Of(cardModel.Value, cardModel.IsFacedown);
                CardFlight.Launch(CardFlightEnd.At(cardModel.transform),
                    CardFlightEnd.AtRect((RectTransform)transform), face, face);
                cardModel.AnnounceMoveToHand();
                drawerViewer.AddCard(cardModel.Value, Index ?? 0);
                cardModel.RequestDelete();
            }
            else
            {
                if (GetComponent<CardStack>() != null)
                    cardModel.DropTarget = this;
                DropHandler?.OnDrop(cardModel);
            }
        }
    }
}
