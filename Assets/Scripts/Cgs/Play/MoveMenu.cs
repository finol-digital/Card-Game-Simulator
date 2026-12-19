/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Menu;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
using Cgs.UI;
using FinolDigital.Cgs.Json;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Play
{
    [RequireComponent(typeof(Modal))]
    public class MoveMenu : SelectionPanel
    {
        private const string DefaultZoneName = "Zone";
        private const string MissingContainerErrorMessage = "ERROR: Move: Missing selected card container.";
        private const string MissingSourceWarningMessage = "Ignoring move request since the card to move is gone.";
        private const string EmptyStackWarningMessage = "Ignoring move request since the selected card stack is empty.";

        private const string MissingStackWarningMessage =
            "Ignoring move request since there is no card stack to move from.";

        [SerializeField] Button moveButton;

        protected override bool AllowSwitchOff => false;

        private CardModel _selectedCardModel;
        private CardStack _selectedCardStack;
        private ICardContainer _selectedCardContainer;

        // Card containers are Unity objects that may have been destroyed since they were selected
        private bool IsSelectedCardContainerAvailable =>
            _selectedCardContainer is Object unityObject && unityObject != null;

        // A card stack deletes itself when it is emptied, which can happen while this menu is open
        private bool IsSelectedCardStackAvailable => _selectedCardStack != null;

        // Switching drawer tabs disables the old hand. Its removal callback now belongs to another tab.
        private bool IsSourceAvailable => IsSelectedCardStackAvailable ||
            (_selectedCardModel != null && _selectedCardModel.gameObject.activeInHierarchy &&
             !_selectedCardModel.ToDelete && !_selectedCardModel.IsMovePending &&
             _selectedCardModel.ParentCardZone == _sourceZone);

        private CardZone _sourceZone;

        private ICardContainer CurrentCardContainer
        {
            get
            {
                if (IsSelectedCardStackAvailable)
                    return _selectedCardStack;

                var parentCardZone = _selectedCardModel == null ? null : _selectedCardModel.ParentCardZone;
                if (parentCardZone == null)
                    return null;

                if (parentCardZone == PlayController.Instance.PlayAreaCardZone)
                    return PlayController.Instance;

                if (parentCardZone.transform.IsChildOf(PlayController.Instance.Drawer.CardZonesRectTransform))
                    return PlayController.Instance.Drawer;

                var stackViewer = parentCardZone.GetComponentInParent<StackViewer>();
                if (stackViewer != null)
                    return PlayController.Instance.AllCardStacks.FirstOrDefault(cardStack =>
                        cardStack.Viewer == stackViewer);

                return parentCardZone;
            }
        }

        private Modal Menu => _menu ??= gameObject.GetOrAddComponent<Modal>();
        private Modal _menu;

        private InputAction _moveAction;
        private InputAction _pageAction;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        protected void Start()
        {
            _moveAction = InputSystem.actions.FindAction(Tags.PlayerMove);
            _pageAction = InputSystem.actions.FindAction(Tags.PlayerPage);
        }

        // Poll for Vector2 inputs
        protected void Update()
        {
            var isMoveable = IsSourceAvailable && IsSelectedCardContainerAvailable && ToggleGroup.AnyTogglesOn();
            if(moveButton.interactable != isMoveable)
                moveButton.interactable = isMoveable;

            if (Menu.IsBlocked)
                return;

            var pageVertical = _pageAction?.ReadValue<Vector2>().y ?? 0;
            if (Mathf.Abs(pageVertical) > 0)
            {
                var delta = pageVertical * Time.deltaTime;
                ScrollRect.verticalNormalizedPosition = Mathf.Clamp01(ScrollRect.verticalNormalizedPosition + delta);
            }

            if (!(_moveAction?.WasPressedThisFrame() ?? false))
                return;
            var moveVertical = _moveAction.ReadValue<Vector2>().y;
            switch (moveVertical)
            {
                case > 0:
                    SelectPrevious();
                    break;
                case < 0:
                    SelectNext();
                    break;
            }
        }

        public void Show(CardModel selectedCardModel)
        {
            _selectedCardModel = selectedCardModel;
            _sourceZone = selectedCardModel != null ? selectedCardModel.ParentCardZone : null;
            _selectedCardStack = null;
            Menu.Show();
            BuildCardZoneSelectionOptions();
        }

        public void Show(CardStack selectedCardStack)
        {
            if (selectedCardStack == null)
            {
                Debug.LogWarning(MissingStackWarningMessage);
                return;
            }

            _selectedCardModel = null;
            _selectedCardStack = selectedCardStack;
            Menu.Show();
            BuildCardZoneSelectionOptions();
        }

        private void BuildCardZoneSelectionOptions()
        {
            Dictionary<ICardContainer, string> cardContainerOptions = new()
            {
                { PlayController.Instance, "Play" },
                { PlayController.Instance.Drawer, "Hand" }
            };

            foreach (var cardZone in PlayController.Instance.AllCardZones)
                if (cardZone != PlayController.Instance.PlayAreaCardZone)
                    cardContainerOptions.Add(cardZone,
                        string.IsNullOrEmpty(cardZone.Name) ? DefaultZoneName : cardZone.Name);

            foreach (var cardStack in PlayController.Instance.AllCardStacks)
            {
                var stackName = string.IsNullOrEmpty(cardStack.Name)
                    ? PlayController.DefaultStackName
                    : cardStack.Name;
                var ownerName = GetOwnerName(cardStack);
                cardContainerOptions.Add(cardStack,
                    string.IsNullOrEmpty(ownerName) ? stackName : $"{stackName} ({ownerName})");
            }

            // The card should not be able to be moved to the container it is already in
            var currentCardContainer = CurrentCardContainer;
            if (currentCardContainer != null)
                cardContainerOptions.Remove(currentCardContainer);

            // Only a destination selected during this move can be confirmed by a second click.
            _selectedCardContainer = null;
            moveButton.interactable = false;
            Rebuild(cardContainerOptions, SelectCardContainer, null,
                bindLabel: (text, container, fallback) =>
                {
                    if (container is CardStack stack)
                        Cgs.GameContent.GameContentText.Set(text, CardGameManager.Current, display =>
                        {
                            var owner = GetOwnerName(stack);
                            var name = stack.ResolveDisplayName(display);
                            return string.IsNullOrEmpty(owner) ? name : $"{name} ({owner})";
                        });
                    else if (container is CardZone zone && !string.IsNullOrEmpty(zone.Name))
                        Cgs.GameContent.GameContentText.Set(text, CardGameManager.Current,
                            display => display.ZoneName(zone.Name));
                    else
                        Cgs.Localization.LocalizedUiText.SetLiteral(text, fallback);
                });

            foreach (var toggle in SelectionToggles)
                toggle.gameObject.AddComponent<MoveDestinationClick>().Initialize(this, toggle);
        }

        private static string GetOwnerName(CardStack cardStack)
        {
            if (CgsNetManager.Instance == null || !CgsNetManager.Instance.IsOnline || !cardStack.IsSpawned)
                return string.Empty;

            var owner = GameObject.FindGameObjectsWithTag("Player")
                .Select(player => player.GetComponent<CgsNetPlayer>())
                .FirstOrDefault(player => player != null && player.OwnerClientId == cardStack.OwnerClientId);
            return owner == null ? string.Empty : owner.Name;
        }

        [UsedImplicitly]
        public void SelectCardContainer(Toggle toggle, ICardContainer selectedCardContainer)
        {
            if (toggle != null && toggle.isOn)
                _selectedCardContainer = selectedCardContainer;
        }

        internal void ConfirmDestination()
        {
            if (!Menu.IsBlocked && IsSourceAvailable && IsSelectedCardContainerAvailable)
                Move();
        }

        private void InputSubmit(InputAction.CallbackContext callbackContext)
        {
            if (Menu.IsBlocked || !moveButton.interactable)
                return;

            Move();
        }

        [UsedImplicitly]
        public void Move()
        {
            // The card to move can be taken by another player while this menu is open
            if (!IsSourceAvailable)
            {
                Debug.LogWarning(MissingSourceWarningMessage);
                Hide();
                return;
            }

            if (!IsSelectedCardContainerAvailable)
            {
                Debug.LogError(MissingContainerErrorMessage);
                return;
            }

            if (IsSelectedCardStackAvailable)
                MoveTopCardOfStack();
            else
                MoveSelectedCardModel();

            Hide();
        }

        private void MoveSelectedCardModel()
        {
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline)
            {
                var player = CgsNetManager.Instance.LocalPlayer;
                var sourceId = _selectedCardModel.ViewerSourceId ?? _selectedCardModel.Id;
                switch (CurrentCardContainer)
                {
                    case CardStack stack:
                        player.RequestStackMove(stack, _selectedCardModel.Index, sourceId,
                            _selectedCardModel.IsFacedown, _selectedCardContainer, _selectedCardModel);
                        return;
                    case CardDrawer drawer:
                        var cards = _sourceZone.GetComponentsInChildren<CardModel>();
                        player.RequestHandMove(drawer.SelectedHandIndex, System.Array.IndexOf(cards, _selectedCardModel),
                            sourceId, _selectedCardModel.IsFacedown, _selectedCardContainer, _selectedCardModel);
                        return;
                }
            }

            AddToSelectedCardContainer(_selectedCardModel.Value, _selectedCardModel.IsFacedown);
            // Viewer cards are local copies. Remove the copy before the zone counts and syncs its remaining cards.
            var source = _selectedCardModel.ParentCardZone;
            if (!_selectedCardModel.IsSpawned && source != null && source.OnRemoveCardActions.Count > 0)
            {
                _selectedCardModel.transform.SetParent(null, false);
                source.OnRemove(_selectedCardModel);
            }

            _selectedCardModel.RequestDelete();
        }

        // The top card is read now instead of when this menu opened,
        // since the stack may have been added to or taken from in the meantime
        private void MoveTopCardOfStack()
        {
            var cards = _selectedCardStack.Cards;
            var topIndex = cards.Count - 1;
            if (topIndex < 0)
            {
                Debug.LogWarning(EmptyStackWarningMessage);
                return;
            }

            if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline)
            {
                CgsNetManager.Instance.LocalPlayer.RequestStackMove(_selectedCardStack, topIndex, cards[topIndex].Id,
                    !_selectedCardStack.IsTopFaceup, _selectedCardContainer);
                return;
            }

            AddToSelectedCardContainer(cards[topIndex], !_selectedCardStack.IsTopFaceup);
            _selectedCardStack.RequestRemoveAt(topIndex);
        }

        // The card is added to its destination before it is removed from its source,
        // since a card that is briefly duplicated is recoverable but a card that is lost is not
        private void AddToSelectedCardContainer(Card card, bool isFacedown)
        {
            switch (_selectedCardContainer)
            {
                case CardZone cardZone:
                    cardZone.AddCard(card, isFacedown);
                    break;
                case PlayController playController:
                    playController.AddCard(card, isFacedown);
                    break;
                default:
                    _selectedCardContainer.AddCard(card);
                    break;
            }
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (Menu.IsBlocked)
                return;

            Hide();
        }

        [UsedImplicitly]
        public void Hide()
        {
            Menu.Hide();
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
