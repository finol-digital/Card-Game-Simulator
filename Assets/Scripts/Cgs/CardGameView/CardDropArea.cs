/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Drawer;
using UnityEngine;
using UnityEngine.EventSystems;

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
            if (cardModel == null || cardModel.ToDelete
                || cardModel.ParentCardZone != null && cardModel.ParentCardZone.Type != CardZoneType.Area
                || cardModel.PlaceHolderCardZone != null && cardModel.PlaceHolderCardZone.Type != CardZoneType.Area
                || cardModel.gameObject == gameObject)
                return;

            var drawerViewer = DropHandler as DrawerViewer;
            if (drawerViewer != null && Index != null)
                drawerViewer.AddCard(cardModel.Value, Index ?? 0);
            else
            {
                if (GetComponent<CardStack>() != null)
                    cardModel.DropTarget = this;
                DropHandler?.OnDrop(cardModel);
            }
        }
    }
}
