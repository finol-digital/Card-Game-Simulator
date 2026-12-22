/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Cards
{
    public class SearchResults : MonoBehaviour
    {
        public static string InputPrompt => $"Search {CardGameManager.Current.Name} cards";
        private const string CountSeparator = " / ";

        [SerializeField] GameObject cardSearchMenuPrefab;
        [SerializeField] GameObject cardModelPrefab;
        [SerializeField] RectTransform layoutArea;
        [SerializeField] LayoutGroup layoutGroup;
        [SerializeField] InputField inputField;
        [SerializeField] Text countText;
        [SerializeField] ScrollRect scrollRect;
        [SerializeField] bool isInteractable;

        public RectTransform LayoutArea => layoutArea;

        public InputField InputField => inputField;

        public int CardsPerRow
        {
            get
            {
                var paddingRectOffset = layoutGroup.padding;
                float padding = 0;
                float spacing = 0;
                var cardWidth = CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.X;
                switch (layoutGroup)
                {
                    case HorizontalLayoutGroup horizontalLayoutGroup:
                    {
                        padding = paddingRectOffset.left + paddingRectOffset.right;
                        spacing = horizontalLayoutGroup.spacing;
                        break;
                    }
                    case GridLayoutGroup gridLayoutGroup:
                    {
                        padding = paddingRectOffset.left + paddingRectOffset.right;
                        spacing = gridLayoutGroup.spacing.x;
                        cardWidth = gridLayoutGroup.cellSize.x;
                        break;
                    }
                }

                // Even a card wider than the panel needs a place, or the results would look empty
                return Mathf.Max(1,
                    Mathf.FloorToInt((layoutArea.rect.width - padding + spacing) / (cardWidth + spacing)));
            }
        }

        private int CardsPerPage
        {
            get
            {
                if (layoutGroup is not GridLayoutGroup gridLayoutGroup
                    || layoutArea.rect.height < gridLayoutGroup.cellSize.y * 2)
                    return CardsPerRow;

                var gridPadding = gridLayoutGroup.padding;
                float padding = gridPadding.top + gridPadding.bottom;
                var rowsPerPage = Mathf.FloorToInt((layoutArea.rect.height - padding + gridLayoutGroup.spacing.y)
                                                   / (gridLayoutGroup.cellSize.y + gridLayoutGroup.spacing.y));

                return CardsPerRow * Mathf.Max(1, rowsPerPage);
            }
        }

        private int TotalPageCount => AllResults.Count / CardsPerPage + TotalPageCountOffset;

        private int TotalPageCountOffset => AllResults.Count % CardsPerPage == 0 ? -1 : 0;

        private CardSearchMenu CardSearcher =>
            _cardSearcher ??= Instantiate(cardSearchMenuPrefab).GetOrAddComponent<CardSearchMenu>();

        private CardSearchMenu _cardSearcher;

        private List<UnityCard> AllResults
        {
            get => _allResults ??= new List<UnityCard>();
            set
            {
                _allResults = value;
                CurrentPageIndex = 0;
                UpdateSearchResultsPanel();
            }
        }

        private List<UnityCard> _allResults;

        public int CurrentPageIndex { get; set; }

        public CardAction DoubleClickAction { get; set; }

        protected void OnEnable()
        {
            CardSearcher.SearchCallback = ShowResults;
            CardGameManager.Instance.OnSceneActions.Add(CardSearcher.ClearSearch);
            CardGameManager.Instance.OnSceneActions.Add(ResetPlaceholderText);
        }

        private void ResizeGridCells()
        {
            if (layoutGroup is not GridLayoutGroup gridLayoutGroup)
                return;

            var cardSize = new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);
            var cellSize = cardSize * CardGameManager.PixelsPerInch;
            // Shrink cards that are wider than the panel, such as landscape cards beside the deck editor
            var availableWidth = layoutArea.rect.width - gridLayoutGroup.padding.horizontal;
            if (availableWidth > 0 && cellSize.x > availableWidth)
                cellSize *= availableWidth / cellSize.x;
            gridLayoutGroup.cellSize = cellSize;
        }

        protected void Start()
        {
            UpdateSearchResultsPanel();
        }

        private void ResetPlaceholderText()
        {
            if (inputField != null && inputField.placeholder is Text text)
                Cgs.Localization.LocalizedUiText.Set(text, Cgs.Localization.UiMessage.With(
                    "cards.search.placeholder", InputPrompt, ("gameName", CardGameManager.Current.Name)));
        }

        [UsedImplicitly]
        public string UpdateInputField(string input)
        {
            inputField.text = input;
            return inputField.text;
        }

        [UsedImplicitly]
        public void SetInput(string input)
        {
            CardSearcher.SetFilters(input);
        }

        [UsedImplicitly]
        public void Search()
        {
            CardSearcher.Search();
        }

        [UsedImplicitly]
        public void DecrementPage()
        {
            if (!CardViewer.Instance.ZoomPanel.gameObject.activeSelf)
                CardViewer.Instance.SelectedCardModel = null;
            CurrentPageIndex--;
            if (CurrentPageIndex < 0)
                CurrentPageIndex = TotalPageCount;
            UpdateSearchResultsPanel();
        }

        [UsedImplicitly]
        public void IncrementPage()
        {
            if (!CardViewer.Instance.ZoomPanel.gameObject.activeSelf)
                CardViewer.Instance.SelectedCardModel = null;
            CurrentPageIndex++;
            if (CurrentPageIndex > TotalPageCount)
                CurrentPageIndex = 0;
            UpdateSearchResultsPanel();
        }

        // Public to allow the layout classes to refresh on layout change
        public void UpdateSearchResultsPanel()
        {
            // Cells must resize before CardsPerRow and CardsPerPage read the cell size
            ResizeGridCells();

            layoutArea.DestroyAllChildren();

            for (var i = 0;
                 i < CardsPerPage && CurrentPageIndex >= 0 && CurrentPageIndex * CardsPerPage + i < AllResults.Count;
                 i++)
            {
                var cardId = AllResults[CurrentPageIndex * CardsPerPage + i].Id;
                if (!CardGameManager.Current.Cards.TryGetValue(cardId, out var cardToShow))
                    continue;
                var cardModel = Instantiate(cardModelPrefab, layoutArea).GetComponent<CardModel>();
                cardModel.Value = cardToShow;
                cardModel.IsStatic = !isInteractable;
                cardModel.DoesCloneOnDrag = isInteractable;
                cardModel.DefaultAction = DoubleClickAction ?? CardViewer.Instance.MaximizeOn;
            }

            Cgs.Localization.LocalizedUiText.Set(countText, Cgs.Localization.UiMessage.With("cards.page",
                (CurrentPageIndex + 1) + CountSeparator + (TotalPageCount + 1),
                ("page", CurrentPageIndex + 1), ("total", TotalPageCount + 1)));

            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1;
        }

        [UsedImplicitly]
        public void ShowSearchMenu()
        {
            CardSearcher.Show(ShowResults);
        }

        private void ShowResults(string filters, List<UnityCard> results)
        {
            inputField.text = filters;
            AllResults = results;
        }
    }
}
