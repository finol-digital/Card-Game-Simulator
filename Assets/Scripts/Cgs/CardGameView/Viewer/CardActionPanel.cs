/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.UI;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Viewer
{
    public delegate void CardAction(CardModel cardModel);

    [NoAutoStaticsCleanup]
    public class CardActionPanel : MonoBehaviour
    {
        public static IReadOnlyDictionary<FinolDigital.Cgs.Json.CardAction, CardAction> CardActionDictionary =>
            _cardActionDictionary ??= new Dictionary<FinolDigital.Cgs.Json.CardAction, CardAction>
            {
                [FinolDigital.Cgs.Json.CardAction.Move] = Move,
                [FinolDigital.Cgs.Json.CardAction.Rotate] = Rotate,
                [FinolDigital.Cgs.Json.CardAction.Tap] = Tap,
                [FinolDigital.Cgs.Json.CardAction.Flip] = Flip,
                [FinolDigital.Cgs.Json.CardAction.Discard] = Discard
            };

        private static Dictionary<FinolDigital.Cgs.Json.CardAction, CardAction> _cardActionDictionary;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _cardActionDictionary = null;
        }

        [SerializeField] Button moveButton;
        [SerializeField] Button rotateButton;
        [SerializeField] Button tapButton;
        [SerializeField] Button flipButton;
        [SerializeField] Button discardButton;

        private bool IsBlocked => (PlayController.Instance != null && (
                                       PlayController.Instance.Scoreboard.NameInputField.isFocused ||
                                       PlayController.Instance.Scoreboard.PointsInputField.isFocused))
                                   || CardGameManager.Instance.ModalCanvas != null
                                   || !_canvasGroup.interactable;

        private CanvasGroup _canvasGroup;
        private ActionPanelViewportFit _viewportFit;

        protected void Awake()
        {
            _canvasGroup = gameObject.GetOrAddComponent<CanvasGroup>();
            _viewportFit = GetComponent<ActionPanelViewportFit>();
        }

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.CardMove).performed += InputMove;
            InputSystem.actions.FindAction(Tags.CardRotate).performed += InputRotate;
            InputSystem.actions.FindAction(Tags.CardTap).performed += InputTap;
            InputSystem.actions.FindAction(Tags.CardFlip).performed += InputFlip;
            InputSystem.actions.FindAction(Tags.PlayerDelete).performed += InputDiscard;
        }

        public void Show()
        {
            if (_viewportFit != null)
                _viewportFit.SetAvoidanceTarget(CardViewer.Instance.SelectedCardModel != null
                    ? CardViewer.Instance.SelectedCardModel.transform as RectTransform
                    : null);
            _canvasGroup.alpha = 1;
            _canvasGroup.interactable = true;
            _canvasGroup.blocksRaycasts = true;

            if (CardViewer.Instance.SelectedCardModel == null)
                return;

            rotateButton.interactable =
                CardViewer.Instance.SelectedCardModel.ParentCardZone != null &&
                CardViewer.Instance.SelectedCardModel.ParentCardZone.AllowsRotation;
            rotateButton.transform.GetChild(0).GetChild(0).GetComponent<Image>().color =
                CardViewer.Instance.SelectedCardModel.DefaultAction == Rotate
                    ? Color.green
                    : Color.white;

            tapButton.interactable =
                CardViewer.Instance.SelectedCardModel.ParentCardZone != null &&
                CardViewer.Instance.SelectedCardModel.ParentCardZone.AllowsRotation;
            tapButton.transform.GetChild(0).GetChild(0).GetComponent<Image>().color =
                CardViewer.Instance.SelectedCardModel.DefaultAction == Tap
                    ? Color.green
                    : Color.white;

            flipButton.interactable =
                CardViewer.Instance.SelectedCardModel.ParentCardZone != null &&
                CardViewer.Instance.SelectedCardModel.ParentCardZone.AllowsFlip;
            flipButton.transform.GetChild(0).GetChild(0).GetComponent<Image>().color =
                CardViewer.Instance.SelectedCardModel.DefaultAction == Flip
                    ? Color.green
                    : Color.white;
        }

        private void InputMove(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (moveButton.interactable && CardViewer.Instance.SelectedCardModel != null)
                Move(CardViewer.Instance.SelectedCardModel);
        }

        [UsedImplicitly]
        public void Move()
        {
            Move(CardViewer.Instance.SelectedCardModel);
        }

        public static void Move(CardModel cardModel)
        {
            PlayController.Instance.ShowMoveMenu(cardModel);
        }

        private void InputRotate(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (rotateButton.interactable && CardViewer.Instance.SelectedCardModel != null)
                Rotate(CardViewer.Instance.SelectedCardModel);
        }

        [UsedImplicitly]
        public void Rotate()
        {
            Rotate(CardViewer.Instance.SelectedCardModel);
        }

        public static void Rotate(CardModel cardModel)
        {
            if (cardModel.ParentCardZone == null || !cardModel.ParentCardZone.AllowsRotation)
            {
                Debug.LogWarning("Ignoring rotation request since the parent card zone does not support it.");
                return;
            }

            cardModel.Rotation *= Quaternion.Euler(0, 0, -CardGameManager.Current.GameCardRotationDegrees);
        }

        private void InputTap(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (tapButton.interactable && CardViewer.Instance.SelectedCardModel != null)
                Tap(CardViewer.Instance.SelectedCardModel);
        }

        [UsedImplicitly]
        public void Tap()
        {
            Tap(CardViewer.Instance.SelectedCardModel);
        }

        public static void Tap(CardModel cardModel)
        {
            if (cardModel.ParentCardZone == null || !cardModel.ParentCardZone.AllowsRotation)
            {
                Debug.LogWarning("Ignoring rotation request since the parent card zone does not support it.");
                return;
            }

            var unTappedRotation = Quaternion.identity;
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.LocalPlayer != null)
                unTappedRotation = CgsNetManager.Instance.LocalPlayer.DefaultRotation;
            var isTapped = !unTappedRotation.Equals(cardModel.Rotation);
            var tappedRotation = unTappedRotation *
                                 Quaternion.Euler(0, 0, -CardGameManager.Current.GameCardRotationDegrees);
            cardModel.Rotation = isTapped ? unTappedRotation : tappedRotation;
        }

        private void InputFlip(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (flipButton.interactable && CardViewer.Instance.SelectedCardModel != null)
                Flip(CardViewer.Instance.SelectedCardModel);
        }

        [UsedImplicitly]
        public void Flip()
        {
            Flip(CardViewer.Instance.SelectedCardModel);
        }

        public static void Flip(CardModel cardModel)
        {
            if (cardModel.ParentCardZone == null || !cardModel.ParentCardZone.AllowsFlip)
            {
                Debug.LogWarning("Ignoring flip request since the parent card zone does not support it.");
                return;
            }

            if (cardModel.Value.IsBackFaceCard && !string.IsNullOrEmpty(cardModel.Value.BackFaceId)
                                               && CardGameManager.Current.Cards.TryGetValue(cardModel.Value.BackFaceId,
                                                   out var backFaceCard))
            {
                if (cardModel.Id.EndsWith("_b") && !cardModel.IsFacedown)
                    cardModel.IsFacedown = true;
                else
                {
                    cardModel.IsFacedown = false;
                    cardModel.Value = backFaceCard;
                }
            }
            else
                cardModel.IsFacedown = !cardModel.IsFacedown;
        }

        private void InputDiscard(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (discardButton.interactable && CardViewer.Instance.SelectedCardModel != null)
                Discard(CardViewer.Instance.SelectedCardModel);
        }

        [UsedImplicitly]
        public void Discard()
        {
            Discard(CardViewer.Instance.SelectedCardModel);
        }

        public static void Discard(CardModel cardModel)
        {
            cardModel.PromptDelete();
        }

        public void Hide()
        {
            if (_viewportFit != null)
                _viewportFit.SetAvoidanceTarget(null);
            _canvasGroup.alpha = 0;
            _canvasGroup.interactable = false;
            _canvasGroup.blocksRaycasts = false;
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.CardMove).performed -= InputMove;
            InputSystem.actions.FindAction(Tags.CardRotate).performed -= InputRotate;
            InputSystem.actions.FindAction(Tags.CardTap).performed -= InputTap;
            InputSystem.actions.FindAction(Tags.CardFlip).performed -= InputFlip;
            InputSystem.actions.FindAction(Tags.PlayerDelete).performed -= InputDiscard;
        }
    }
}
