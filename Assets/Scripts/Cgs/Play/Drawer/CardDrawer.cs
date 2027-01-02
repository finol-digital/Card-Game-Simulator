/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Play.Drawer
{
    public class CardDrawer : MonoBehaviour, ICardContainer
    {
        public const string DefaultHandName = "Hand";
        public const string DefaultDrawerName = "Drawer";
        public static string RemoveDrawerPrompt(int n) => $"Remove Drawer {n}?";

        private const float HandleHeight = 100.0f;

        public static readonly Vector2 ShownPosition = Vector2.zero;

        private static Vector2 MidPosition =>
            new(0, -(CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.Y) / 2 - 10);

        public static Vector2 DockedPosition =>
            new(0, -(CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.Y) - 10);

        private static bool IsBlocked => PlayController.Instance != null && PlayController.Instance.IsBlocked;

        public bool HasCards
        {
            get
            {
                if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline &&
                    CgsNetManager.Instance.LocalPlayer != null)
                    return CgsNetManager.Instance.LocalPlayer.HandCards.Any(handCards => handCards.Count > 0);
                return cardZonesRectTransform.GetComponentsInChildren<CardModel>(true).Length > 0;
            }
        }

        [SerializeField] StackViewer viewer;
        [SerializeField] Dropdown cardStackDropdown;
        [SerializeField] Button downButton;
        [SerializeField] Button upButton;
        [SerializeField] RectTransform panelRectTransform;
        [SerializeField] RectTransform cardZonesRectTransform;
        [SerializeField] List<RectTransform> cardZoneRectTransforms;

        [SerializeField] Toggle handToggle;
        [SerializeField] Text handNameText;
        [SerializeField] Text handCountText;

        [SerializeField] RectTransform tabsRectTransform;

        [SerializeField] GameObject tabPrefab;
        [SerializeField] GameObject cardZonePrefab;

        public Button DownButton => downButton;

        public Button UpButton => upButton;

        public RectTransform PanelRectTransform => panelRectTransform;

        public RectTransform CardZonesRectTransform => cardZonesRectTransform;

        public RectTransform GetCardZoneTransform(int handIndex) => cardZoneRectTransforms[handIndex];

        /// <summary>Finds the tab of the hand that is in this row, if it is one of the hands.</summary>
        public bool TryGetTab(CardZone cardZone, out RectTransform tab)
        {
            tab = null;
            for (var i = 0; i < cardZoneRectTransforms.Count && i < _toggles.Count; i++)
                if (cardZone.transform.IsChildOf(cardZoneRectTransforms[i]))
                    tab = (RectTransform)_toggles[i].transform;
            return tab != null;
        }

        private readonly List<Toggle> _toggles = new();
        private readonly List<Text> _nameTexts = new();
        private readonly List<Text> _countTexts = new();

        private int _previousOverlapSpacing;
        private int _previousCardStackCount;
        private string _previousCardStackNames = string.Empty;
        private bool _isRefreshingDropdown;

        private const float ExpectedCardSeconds = 5f;

        // Cards that this player moved to the hand, which the server adds
        private readonly List<(string CardId, CardFlightEnd From, CardFace FromFace, float Delay, float ExpiryTime)>
            _expectedCards = new();

        private bool _isHandDirty;

        protected void OnEnable()
        {
            CardGameManager.Instance.OnSceneActions.Add(Resize);

            InputSystem.actions.FindAction(Tags.ViewerLess).performed += InputLess;
            InputSystem.actions.FindAction(Tags.ViewerMore).performed += InputMore;
            InputSystem.actions.FindAction(Tags.PlayGameAction0).performed += InputAction0;
            InputSystem.actions.FindAction(Tags.PlayGameAction1).performed += InputAction1;
        }

        protected void Awake()
        {
            _toggles.Add(handToggle);
            _nameTexts.Add(handNameText);
            _countTexts.Add(handCountText);
        }

        protected void Start()
        {
            _toggles[0].GetComponent<CardDropArea>().Index = 0;
            _toggles[0].onValueChanged.AddListener(isOn =>
            {
                if (isOn)
                    SelectTab(0);
            });
        }

        protected void Update()
        {
            if (PlaySettings.StackViewerOverlap != _previousOverlapSpacing)
                viewer.ApplyOverlapSpacing();
            _previousOverlapSpacing = PlaySettings.StackViewerOverlap;

            if (PlayController.Instance != null)
            {
                var allCardStacks = PlayController.Instance.AllCardStacks.ToList();
                var currentCount = allCardStacks.Count;
                var currentNames = string.Join(",", allCardStacks.Select(s => s.DisplayName));
                if (currentCount != _previousCardStackCount || currentNames != _previousCardStackNames)
                    RefreshCardStackDropdown();
            }
        }

        protected void LateUpdate()
        {
            if (_isHandDirty)
                SyncShownHand();
        }

        private void Resize()
        {
            var cardHeight = CardGameManager.Current.CardSize.Y * CardGameManager.PixelsPerInch;
            panelRectTransform.sizeDelta = new Vector2(panelRectTransform.sizeDelta.x, HandleHeight + cardHeight);
            cardZonesRectTransform.sizeDelta = new Vector2(cardZonesRectTransform.sizeDelta.x, cardHeight);
            foreach (var cardZoneRectTransform in cardZoneRectTransforms)
                cardZoneRectTransform.sizeDelta = new Vector2(cardZoneRectTransform.sizeDelta.x, cardHeight);

            // The serialized position only docks the panel for the default card size, so re-dock for the current one
            Dock();
        }

        private void Show()
        {
            panelRectTransform.anchoredPosition = ShownPosition;
            downButton.interactable = true;
            upButton.interactable = false;
        }

        private void InputLess(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            ViewLess();
        }

        [UsedImplicitly]
        public void ViewLess()
        {
            var pos = panelRectTransform.anchoredPosition;
            var dDocked = Vector2.Distance(pos, DockedPosition);
            var dMid = Vector2.Distance(pos, MidPosition);
            var dShown = Vector2.Distance(pos, ShownPosition);

            if (dShown <= dMid && dShown <= dDocked)
            {
                // Shown -> SemiShow
                SemiShow();
            }
            else if (dMid <= dShown && dMid <= dDocked)
            {
                // SemiShow -> Docked
                Dock();
            }
            else
            {
                // Docked -> stay Docked
                Dock();
            }
        }

        private void InputMore(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            ViewMore();
        }

        [UsedImplicitly]
        public void ViewMore()
        {
            var pos = panelRectTransform.anchoredPosition;
            var dDocked = Vector2.Distance(pos, DockedPosition);
            var dMid = Vector2.Distance(pos, MidPosition);
            var dShown = Vector2.Distance(pos, ShownPosition);

            if (dDocked <= dMid && dDocked <= dShown)
            {
                // Docked -> SemiShow
                SemiShow();
            }
            else if (dMid <= dDocked && dMid <= dShown)
            {
                // SemiShow -> Shown
                Show();
            }
            else
            {
                // Shown -> stay Shown
                Show();
            }
        }

        public void SemiShow()
        {
            panelRectTransform.anchoredPosition = MidPosition;
            downButton.interactable = true;
            upButton.interactable = true;
        }

        public void RefreshCardStackDropdown()
        {
            if (PlayController.Instance == null)
                return;

            _isRefreshingDropdown = true;

            var allCardStacks = PlayController.Instance.AllCardStacks.ToList();
            _previousCardStackCount = allCardStacks.Count;
            _previousCardStackNames = string.Join(",", allCardStacks.Select(s => s.DisplayName));

            cardStackDropdown.ClearOptions();
            cardStackDropdown.AddOptions(allCardStacks.Select(s => s.DisplayName).ToList());

            var selectedIndex = -1;
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline &&
                CgsNetManager.Instance.LocalPlayer != null)
            {
                var currentDeck = CgsNetManager.Instance.LocalPlayer.CurrentDeck;
                if (currentDeck != null)
                {
                    for (var i = 0; i < allCardStacks.Count; i++)
                    {
                        if (allCardStacks[i].GetComponent<NetworkObject>() != currentDeck)
                            continue;
                        selectedIndex = i;
                        break;
                    }
                }
            }
            else
            {
                var currentDeck = PlayController.Instance.CurrentDeckStack;
                if (currentDeck != null)
                {
                    for (var i = 0; i < allCardStacks.Count; i++)
                    {
                        if (allCardStacks[i] != currentDeck)
                            continue;
                        selectedIndex = i;
                        break;
                    }
                }
            }

            if (selectedIndex >= 0 && selectedIndex < allCardStacks.Count)
                cardStackDropdown.value = selectedIndex;
            else if (allCardStacks.Count > 0)
            {
                // The current deck is unset or its stack is gone, so fall back to the first stack and
                // sync the current deck to it, since the current deck should always match this dropdown.
                // Skip the sync while a new deck's card stack has not yet spawned locally.
                cardStackDropdown.value = 0;
                var localPlayer = CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline
                    ? CgsNetManager.Instance.LocalPlayer
                    : null;
                if (localPlayer == null || !localPlayer.HasUnresolvedCurrentDeck)
                    SetCurrentDeck(allCardStacks[0]);
            }

            cardStackDropdown.RefreshShownValue();

            _isRefreshingDropdown = false;
        }

        [UsedImplicitly]
        public void SetCardStack(int cardStackIndex)
        {
            if (_isRefreshingDropdown)
                return;

            if (PlayController.Instance == null)
                return;

            var allCardStacks = PlayController.Instance.AllCardStacks.ToList();
            if (cardStackIndex < 0 || cardStackIndex >= allCardStacks.Count)
                return;

            SetCurrentDeck(allCardStacks[cardStackIndex]);
        }

        private static void SetCurrentDeck(CardStack cardStack)
        {
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline &&
                CgsNetManager.Instance.LocalPlayer != null)
            {
                var networkObject = cardStack.GetComponent<NetworkObject>();
                if (networkObject != null)
                    CgsNetManager.Instance.LocalPlayer.RequestSetCurrentDeck(networkObject);
            }
            else
            {
                PlayController.Instance.CurrentDeckStack = cardStack;
            }
        }

        public void AddCard(Card card)
        {
            AddCard(card as UnityCard);
        }

        public CardModel AddCard(UnityCard card)
        {
            return viewer.AddCard(card);
        }

        /// <summary>Adds the card to the end of a hand that is not shown, before the table is hosted.</summary>
        public void AddLocalCard(UnityCard card, int handIndex)
        {
            var cardZone = cardZoneRectTransforms[handIndex].GetComponentInChildren<CardZone>(true);
            CreateHandCard(cardZone, card);
            Localization.LocalizedUiText.SetNumber(_countTexts[handIndex],
                cardZone.GetComponentsInChildren<CardModel>(true).Length);
        }

        private void InputAction0(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            Deal();
        }

        [UsedImplicitly]
        public void Deal()
        {
            PlayController.Instance.ShowDealer();
        }

        private void InputAction1(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            Draw();
        }

        [UsedImplicitly]
        public void Draw()
        {
            PlayController.Instance.DealHand(1);
        }

        [UsedImplicitly]
        public void AddTab()
        {
            CreateTab();
            if (CgsNetManager.Instance.IsOnline)
                CgsNetManager.Instance.LocalPlayer.RequestNewHand(DefaultDrawerName);
        }

        private void CreateTab()
        {
            var sizeDelta = tabsRectTransform.sizeDelta;
            sizeDelta = new Vector2(sizeDelta.x + ((RectTransform)tabPrefab.transform).sizeDelta.x, sizeDelta.y);
            tabsRectTransform.sizeDelta = sizeDelta;

            var tabTemplate = Instantiate(tabPrefab, tabsRectTransform).GetComponent<TabTemplate>();
            var tabIndex = tabsRectTransform.childCount - 2;
            tabTemplate.transform.SetSiblingIndex(tabIndex);
            tabTemplate.TabIndex = tabIndex;

            _toggles.Add(tabTemplate.Toggle);
            _toggles[tabIndex].group = _toggles[0].group;
            _toggles[tabIndex].onValueChanged.AddListener(isOn =>
            {
                if (isOn)
                    SelectTab(tabTemplate.TabIndex);
            });

            _nameTexts.Add(tabTemplate.NameText);
            _countTexts.Add(tabTemplate.CountText);

            tabTemplate.RemoveButton.onClick.AddListener(() => PromptRemoveTab(tabTemplate.TabIndex));
            tabTemplate.DrawerHandle.CardDrawer = this;

            var tabCardDropArea = _toggles[tabIndex].GetComponent<CardDropArea>();
            tabCardDropArea.DropHandler = viewer;
            tabCardDropArea.Index = tabIndex;
            viewer.AddDropArea(tabCardDropArea);
            tabTemplate.TabCardDropArea = tabCardDropArea;

            var cardZoneRectTransform = (RectTransform)Instantiate(cardZonePrefab, cardZonesRectTransform).transform;
            var cardHeight = CardGameManager.Current.CardSize.Y * CardGameManager.PixelsPerInch;
            cardZoneRectTransform.sizeDelta = new Vector2(cardZoneRectTransform.sizeDelta.x, cardHeight);
            cardZoneRectTransforms.Add(cardZoneRectTransform);

            var cardZoneCardDropArea = cardZoneRectTransform.GetComponent<CardDropArea>();
            cardZoneCardDropArea.DropHandler = viewer;
            viewer.AddDropArea(cardZoneCardDropArea);
            tabTemplate.CardZoneCardDropArea = cardZoneCardDropArea;
        }

        /// <summary>
        /// Shows a tab for each hand that this player has, without changing the hands. Select a tab afterward.
        /// </summary>
        public void SetTabCount(int count)
        {
            while (cardZoneRectTransforms.Count > Mathf.Max(1, count))
                DeleteTab(cardZoneRectTransforms.Count - 1);
            while (cardZoneRectTransforms.Count < count)
                CreateTab();
        }

        /// <summary>Replaces the hands with saved ones, before the table is hosted.</summary>
        public void SetLocalHands(IReadOnlyList<SessionHand> hands, int shownHand)
        {
            SetTabCount(hands.Count);
            _localHandNames.Clear();
            _localHandNames.AddRange(hands.Select(hand => hand.Name));
            for (var i = 0; i < cardZoneRectTransforms.Count; i++)
            {
                cardZoneRectTransforms[i].GetComponentInChildren<CardZone>(true).Clear();
                Localization.LocalizedUiText.SetNumber(_countTexts[i], 0);
                if (i >= hands.Count)
                    continue;
                foreach (var cardId in hands[i].Cards)
                    AddLocalCard(CardGameManager.Current.Cards[cardId], i);
            }

            SelectTab(Mathf.Clamp(shownHand, 0, cardZoneRectTransforms.Count - 1));
        }

        [UsedImplicitly]
        public void SelectTab(int tabIndex)
        {
            if (tabIndex >= cardZoneRectTransforms.Count)
            {
                Debug.LogWarning($"SelectTab {tabIndex} but not created yet.");
                return;
            }

            for (var i = 0; i < cardZoneRectTransforms.Count; i++)
            {
                // Cards that are still landing in the previous hand must land while the viewer still syncs that hand
                if (i != tabIndex && cardZoneRectTransforms[i].gameObject.activeSelf)
                    cardZoneRectTransforms[i].GetComponentInChildren<CardZone>().ReleasePlaceHolders();
                cardZoneRectTransforms[i].gameObject.SetActive(i == tabIndex);
            }

            var cardZone = cardZoneRectTransforms[tabIndex].GetComponentInChildren<CardZone>();
            if (CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline &&
                CgsNetManager.Instance.LocalPlayer != null)
            {
                CgsNetManager.Instance.LocalPlayer.RequestUseHand(tabIndex);
                if (tabIndex >= CgsNetManager.Instance.LocalPlayer.HandCards.Count)
                {
                    Debug.Log($"SelectTab {tabIndex} but not on server yet.");
                    cardZone.transform.DestroyAllChildren();
                    return;
                }
            }

            viewer.Sync(tabIndex, cardZone, _nameTexts[tabIndex], _countTexts[tabIndex]);
            SyncShownHand();

            if (!_toggles[tabIndex].isOn)
                _toggles[tabIndex].isOn = true;
        }

        /// <summary>The card ids in each hand, in drawer order, so the host can keep them when hosting starts.</summary>
        public IReadOnlyList<IReadOnlyList<string>> GetLocalHandCardIds() => cardZoneRectTransforms
            .Select(cardZone => (IReadOnlyList<string>)cardZone.GetComponentsInChildren<CardModel>(true)
                .Select(cardModel => cardModel.Id).ToList())
            .ToList();

        // Given by a loaded session, before the table is hosted
        private readonly List<string> _localHandNames = new();

        public string GetLocalHandName(int handIndex)
        {
            if (handIndex < _localHandNames.Count && !string.IsNullOrEmpty(_localHandNames[handIndex]))
                return _localHandNames[handIndex];
            return handIndex == 0 ? DefaultHandName : DefaultDrawerName;
        }

        /// <summary>The index of the hand that is shown.</summary>
        public int SelectedHandIndex
        {
            get
            {
                for (var i = 0; i < cardZoneRectTransforms.Count; i++)
                    if (cardZoneRectTransforms[i].gameObject.activeSelf)
                        return i;
                return 0;
            }
        }

        public void RefreshHand(int handIndex, CgsNetString[] cardIds)
        {
            if (handIndex < 0 || handIndex >= cardZoneRectTransforms.Count)
                return;

            if (handIndex == SelectedHandIndex)
                _isHandDirty = true;
            else
                SyncHand(handIndex, cardIds);
        }

        /// <summary>Checks the shown hand against the server once the server has seen every change to it.</summary>
        public void RefreshShownHand()
        {
            _isHandDirty = true;
        }

        private void SyncShownHand()
        {
            _isHandDirty = false;
            var player = CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline
                ? CgsNetManager.Instance.LocalPlayer
                : null;
            if (player == null)
                return;

            var handIndex = SelectedHandIndex;
            var cardZone = cardZoneRectTransforms[handIndex].GetComponentInChildren<CardZone>();
            // This hand already shows changes that the server has yet to make, and the result of a move decides which of
            // the cards leaves
            if (player.HasUnconfirmedHandEdits || cardZone.HasPendingMove)
            {
                _isHandDirty = true;
                return;
            }

            var handCards = player.HandCards;
            if (handIndex >= handCards.Count)
                return;

            cardZone.SyncCards(handCards[handIndex], card => CreateExpectedCard(cardZone, card));
            viewer.Sync(handIndex, cardZone, _nameTexts[handIndex], _countTexts[handIndex]);
            Localization.LocalizedUiText.SetNumber(_countTexts[handIndex], handCards[handIndex].Count);
        }

        /// <summary>Shows a card moving to the shown hand from this place once the server adds it.</summary>
        public void ExpectCard(string cardId, CardFlightEnd from, CardFace fromFace, float delay = 0)
        {
            _expectedCards.RemoveAll(expected => expected.ExpiryTime < Time.unscaledTime);
            _expectedCards.Add((cardId, from, fromFace, delay, Time.unscaledTime + ExpectedCardSeconds));
        }

        public void StopExpectingCard(CardFlightEnd from)
        {
            _expectedCards.RemoveAll(expected => expected.From == from);
        }

        public void OnMovedAway(CardModel cardModel)
        {
            viewer.OnMovedAway(cardModel);
        }

        private CardModel CreateExpectedCard(CardZone cardZone, UnityCard card)
        {
            var model = CreateHandCard(cardZone, card);
            var index = _expectedCards.FindIndex(expected =>
                expected.CardId == card.Id && expected.ExpiryTime >= Time.unscaledTime);
            if (index < 0)
                return model;

            var (_, from, fromFace, delay, _) = _expectedCards[index];
            _expectedCards.RemoveAt(index);
            CardFlight.Launch(from, CardFlightEnd.AtCard(model), fromFace, CardFace.Of(card, false), delay);
            return model;
        }

        private CardModel CreateHandCard(CardZone cardZone, UnityCard card)
        {
            var model = Instantiate(viewer.CardModelPrefab, cardZone.transform).GetOrAddComponent<CardModel>();
            model.Value = card;
            model.ViewerSourceId = card.Id;
            model.transform.rotation = Quaternion.identity;
            model.IsFacedown = false;
            model.DefaultAction = CardActionPanel.Move;
            return model;
        }

        public void SyncHand(int handIndex, CgsNetString[] cardIds)
        {
            Localization.LocalizedUiText.SetNumber(_countTexts[handIndex], cardIds.Length);
        }

        private void PromptRemoveTab(int tabIndex)
        {
            CardGameManager.Instance.Messenger.Prompt(Localization.UiMessage.With("play.drawer.remove",
                RemoveDrawerPrompt(tabIndex), ("number", tabIndex)), () => RemoveTab(tabIndex));
        }

        private void RemoveTab(int tabIndex)
        {
            if (tabIndex < 1)
            {
                Debug.LogWarning($"RemoveTab {tabIndex}!");
                return;
            }

            if (tabIndex >= cardZoneRectTransforms.Count)
            {
                Debug.LogWarning($"RemoveTab {tabIndex} but not created yet.");
                return;
            }

            SelectTab(0);
            DeleteTab(tabIndex);

            if (CgsNetManager.Instance.IsOnline)
                CgsNetManager.Instance.LocalPlayer.RequestRemoveHand(tabIndex);
        }

        private void DeleteTab(int tabIndex)
        {
            if (tabIndex < _localHandNames.Count)
                _localHandNames.RemoveAt(tabIndex);

            var tabRectTransform = tabsRectTransform.GetChild(tabIndex);
            var tabTemplate = tabRectTransform.GetComponent<TabTemplate>();

            _toggles.Remove(tabTemplate.Toggle);
            _countTexts.Remove(tabTemplate.CountText);
            _nameTexts.Remove(tabTemplate.NameText);

            viewer.RemoveDropArea(tabTemplate.CardZoneCardDropArea);
            viewer.RemoveDropArea(tabTemplate.TabCardDropArea);

            var cardZoneRectTransform = cardZoneRectTransforms[tabIndex];
            cardZoneRectTransforms.Remove(cardZoneRectTransform);
            Destroy(cardZoneRectTransform.gameObject);

            foreach (var tabTemplateToEdit in tabsRectTransform.GetComponentsInChildren<TabTemplate>())
            {
                if (tabTemplateToEdit.TabIndex >= tabIndex)
                {
                    tabTemplateToEdit.TabIndex -= 1;
                    tabTemplateToEdit.TabCardDropArea.Index = tabTemplateToEdit.TabIndex;
                }
            }

            Destroy(tabRectTransform.gameObject);

            var sizeDelta = tabsRectTransform.sizeDelta;
            sizeDelta = new Vector2(sizeDelta.x - ((RectTransform)tabPrefab.transform).sizeDelta.x, sizeDelta.y);
            tabsRectTransform.sizeDelta = sizeDelta;
        }

        public void Clear()
        {
            // Also the hands that are not shown
            foreach (var cardZone in cardZonesRectTransform.GetComponentsInChildren<CardZone>(true))
                cardZone.Clear();
            foreach (var countText in _countTexts)
                Localization.LocalizedUiText.SetNumber(countText, 0);
        }

        private void Dock()
        {
            panelRectTransform.anchoredPosition = DockedPosition;
            downButton.interactable = false;
            upButton.interactable = true;
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.ViewerLess).performed -= InputLess;
            InputSystem.actions.FindAction(Tags.ViewerMore).performed -= InputMore;
            InputSystem.actions.FindAction(Tags.PlayGameAction0).performed -= InputAction0;
            InputSystem.actions.FindAction(Tags.PlayGameAction1).performed -= InputAction1;
        }
    }
}
