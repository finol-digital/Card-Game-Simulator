/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>A card dragged from the table and dropped on a hand drawer button goes to the hand.</summary>
    public class DrawerButtonDropTests
    {
        private const string HasSeenWelcome = "HasSeenWelcome";
        private const string StartDecksMessageKey = "play.load.decks";
        private const int TimeoutFrames = 1200;

        private static readonly string[] DrawerControlNames =
            { "Deal Button", "Draw Button", "CardStack Dropdown", "AddTab Button", "Up Button", "Less Button" };

        private Func<string> _launchDeepLink;
        private int _hasSeenWelcome;
        private string _defaultGame;
        private bool _isMenuLoaded;

        [SetUp]
        public void SetUp()
        {
            _launchDeepLink = CardGameManager.LaunchDeepLink;
            _hasSeenWelcome = PlayerPrefs.GetInt(HasSeenWelcome, 0);
            _defaultGame = PlayerPrefs.GetString(CardGameManager.PlayerPrefsDefaultGame, string.Empty);
            PlayerPrefs.SetInt(HasSeenWelcome, 1);
            PlayerPrefs.SetString(CardGameManager.PlayerPrefsDefaultGame, Tags.StandardPlayingCardsDirectoryName);
            _isMenuLoaded = false;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CardGameManager.LaunchDeepLink = _launchDeepLink;
            PlayerPrefs.SetInt(HasSeenWelcome, _hasSeenWelcome);
            if (string.IsNullOrEmpty(_defaultGame))
                PlayerPrefs.DeleteKey(CardGameManager.PlayerPrefsDefaultGame);
            else
                PlayerPrefs.SetString(CardGameManager.PlayerPrefsDefaultGame, _defaultGame);
            if (!_isMenuLoaded)
                yield break;

            if (CgsNetManager.Instance != null)
                CgsNetManager.Instance.Stop();
            var messenger = CardGameManager.Instance != null ? CardGameManager.Instance.Messenger : null;
            for (var i = 0; i < 10 && messenger != null && messenger.IsShowing; i++)
                messenger.OkClose();

            // Leave an empty scene so the next test does not inherit a table that listens to input
            var empty = SceneManager.CreateScene("DrawerButtonDropTests " + Guid.NewGuid());
            SceneManager.SetActiveScene(empty);
            foreach (var scene in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                         .Where(scene => scene != empty).ToList())
                yield return SceneManager.UnloadSceneAsync(scene);
        }

        [UnityTest]
        public IEnumerator CardDroppedOnADrawerButtonGoesToTheHand()
        {
            yield return OpenSoloTable();
            yield return WaitForHostedTable();

            var controller = PlayController.Instance;
            var deck = controller.CurrentDeckStack;
            Assert.IsNotNull(deck, "The start deck is on the table");

            foreach (var controlName in DrawerControlNames)
            {
                var control = controller.Drawer.GetComponentsInChildren<Selectable>()
                    .FirstOrDefault(selectable => selectable.name == controlName);
                Assert.IsNotNull(control, $"The hand drawer shows the {controlName}");

                controller.AddCard(deck.Cards[0]);
                CardModel tableCard = null;
                for (var frame = 0; frame < TimeoutFrames && tableCard == null; frame++)
                {
                    tableCard = TableCards(controller).FirstOrDefault();
                    yield return null;
                }

                Assert.IsNotNull(tableCard, "A card is on the table");
                var cardId = tableCard.Id;
                var handCount = controller.Drawer.GetLocalHandCardIds()[0].Count;

                yield return DragAndDrop(tableCard, control.gameObject);
                for (var frame = 0; frame < TimeoutFrames && !(TableCards(controller).Count == 0 &&
                         controller.Drawer.GetLocalHandCardIds()[0].Count > handCount &&
                         CgsNetManager.Instance.LocalPlayer.HandCards[0].Count > handCount); frame++)
                    yield return null;
                // A second delivery of the same drop would come right after the first
                for (var frame = 0; frame < 10; frame++)
                    yield return null;

                Assert.IsEmpty(TableCards(controller), $"The card dropped on the {controlName} left the table");
                var hand = controller.Drawer.GetLocalHandCardIds()[0];
                Assert.AreEqual(handCount + 1, hand.Count, $"The card dropped on the {controlName} is in the hand");
                Assert.AreEqual(cardId, hand[0], $"The card dropped on the {controlName} is first in the hand");
                Assert.AreEqual(handCount + 1, CgsNetManager.Instance.LocalPlayer.HandCards[0].Count,
                    $"The hosted hand has the card dropped on the {controlName}");
            }
        }

        [UnityTest]
        public IEnumerator CardDroppedOnATabGoesToThatHandOnce([Values] bool isHosted, [Values] bool isShownHand)
        {
            yield return OpenSoloTable();
            if (isHosted)
                yield return WaitForHostedTable();
            else
                yield return WaitForLocalTable();

            var controller = PlayController.Instance;
            var drawer = controller.Drawer;
            drawer.SemiShow();
            drawer.AddTab();
            for (var frame = 0; frame < 30; frame++)
                yield return null;
            drawer.SelectTab(0);
            for (var frame = 0; frame < 30; frame++)
                yield return null;
            Assert.AreEqual(0, drawer.SelectedHandIndex);

            var tableCard = default(CardModel);
            yield return PutCardOnTable(controller, card => tableCard = card);
            var cardId = tableCard.Id;
            var handIndex = isShownHand ? 0 : 1;
            var before = HandCardIds(controller, handIndex);
            var otherBefore = HandCardIds(controller, 1 - handIndex);
            var tab = drawer.GetComponentsInChildren<Toggle>().Single(toggle =>
                toggle.TryGetComponent<CardDropArea>(out var area) && area.Index == handIndex);

            yield return DragAndDrop(tableCard, tab.gameObject);
            yield return new WaitForSeconds(1);

            Assert.IsEmpty(TableCards(controller), "The card left the table");
            CollectionAssert.AreEqual(isShownHand ? before.Prepend(cardId) : before.Append(cardId),
                HandCardIds(controller, handIndex), "The hand has the card once");
            CollectionAssert.AreEqual(otherBefore, HandCardIds(controller, 1 - handIndex), "The other hand is unchanged");
        }

        [UnityTest]
        public IEnumerator CardGoesToThePlaceHolderShownAnywhereOnTheHand()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();

            var controller = PlayController.Instance;
            var drawer = controller.Drawer;
            drawer.ViewMore();
            drawer.ViewMore();
            for (var frame = 0; frame < 5; frame++)
                yield return null;
            var row = drawer.GetComponentInChildren<CardZone>();
            var scrollArea = row.ScrollRectContainer != null
                ? (RectTransform)row.ScrollRectContainer.transform
                : (RectTransform)row.GetComponentInParent<ScrollRect>().transform;
            var corners = new Vector3[4];
            scrollArea.GetWorldCorners(corners);
            var middle = (corners[0].y + corners[1].y) / 2;
            var handle = drawer.GetComponentsInChildren<CardDropArea>().Single(area => area.name == "CardDrawer Handle");

            // Keep few cards, so the hand has empty space on both sides
            while (row.GetComponentsInChildren<CardModel>().Length > 2)
            {
                var extra = row.GetComponentsInChildren<CardModel>().Last();
                extra.transform.SetParent(null, false);
                row.OnRemove(extra);
                Object.Destroy(extra.gameObject);
            }

            yield return null;
            yield return null;
            var cardWidth = ((RectTransform)row.GetComponentInChildren<CardModel>().transform).rect.width *
                            row.transform.lossyScale.x;
            foreach (var (point, slot, name) in new (Func<Vector2>, Func<int, int>, string)[]
                     {
                         (() => new Vector2(corners[3].x - 20, middle), count => count, "right end"),
                         (() => new Vector2(corners[0].x + 20, middle), _ => 0, "left end"),
                         (() => RectTransformUtility.WorldToScreenPoint(null, handle.transform.position), _ => 0,
                             "handle")
                     })
            {
                var tableCard = default(CardModel);
                yield return PutCardOnTable(controller, card => tableCard = card);
                var cardId = tableCard.Id;
                var before = HandCardIds(controller, 0);
                var expected = before.ToList();
                expected.Insert(slot(before.Count), cardId);

                // Held by its side, so the pointer and the card's center are far apart
                var eventData = BeginDrag(tableCard, new Vector2(-0.45f * cardWidth, 0));
                yield return null;
                yield return DragTo(eventData, point());
                var dragged = CardModel.GetPointerDrag(eventData);
                Assert.IsNotNull(dragged.PlaceHolder, $"A placeholder shows for the {name}");
                Assert.AreSame(row.transform, dragged.PlaceHolder.parent, $"The {name} sends the card to the hand");
                Assert.AreEqual(slot(before.Count), dragged.PlaceHolder.GetSiblingIndex(), $"The slot for the {name}");

                // Over the table again, the hand no longer takes the card
                yield return DragTo(eventData, new Vector2(Screen.width / 2f, Screen.height * 0.9f));
                Assert.IsFalse(dragged.PlaceHolder != null && dragged.PlaceHolder.IsChildOf(drawer.transform),
                    "The hand's placeholder goes away when the pointer leaves it");

                // Reach the hand in the same frame as the drop
                eventData.position = point();
                Drop(eventData);
                for (var frame = 0; frame < TimeoutFrames && HandCardIds(controller, 0).Count == before.Count; frame++)
                    yield return null;
                for (var frame = 0; frame < 5; frame++)
                    yield return null;
                CollectionAssert.AreEqual(expected, HandCardIds(controller, 0), $"The hand after the {name}");
                Assert.IsEmpty(TableCards(controller), "The card left the table");
                Assert.IsEmpty(Object.FindObjectsByType<CardPlaceHolder>(), "No placeholder is left");
            }
        }

        [UnityTest]
        public IEnumerator SwitchingHandsWhileACardIsOverTheHandKeepsTheCard([Values] bool isLanding)
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();

            var controller = PlayController.Instance;
            var drawer = controller.Drawer;
            drawer.SemiShow();
            drawer.AddTab();
            yield return null;
            var row = drawer.GetComponentInChildren<CardZone>();
            var tableCard = default(CardModel);
            yield return PutCardOnTable(controller, card => tableCard = card);
            var cardId = tableCard.Id;
            var first = HandCardIds(controller, 0);
            var second = HandCardIds(controller, 1);

            var eventData = BeginDrag(tableCard, Vector2.zero);
            yield return null;
            yield return DragTo(eventData,
                RectTransformUtility.WorldToScreenPoint(null, drawer.DownButton.transform.position));
            var dragged = CardModel.GetPointerDrag(eventData);
            Assert.AreSame(row.transform, dragged.PlaceHolder.parent);
            if (isLanding)
            {
                Drop(eventData);
                drawer.SelectTab(1);
                first.Insert(0, cardId);
            }
            else
            {
                drawer.SelectTab(1);
                Assert.IsNull(dragged.PlaceHolder, "The hidden hand no longer takes the card");
                yield return DragTo(eventData,
                    RectTransformUtility.WorldToScreenPoint(null, drawer.DownButton.transform.position));
                Assert.IsNotNull(dragged.PlaceHolder, "The shown hand takes the card");
                Drop(eventData);
                second.Insert(0, cardId);
            }

            yield return new WaitForSeconds(1);
            CollectionAssert.AreEqual(first, HandCardIds(controller, 0));
            CollectionAssert.AreEqual(second, HandCardIds(controller, 1));
            Assert.IsEmpty(TableCards(controller));
        }

        [UnityTest]
        public IEnumerator CardDroppedOnTheFrameOfAStackViewerJoinsTheStackOnce([Values] bool isClosedWhileLanding)
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();

            var controller = PlayController.Instance;
            var deck = controller.CurrentDeckStack;
            var tableCard = default(CardModel);
            yield return PutCardOnTable(controller, card => tableCard = card);
            var cardId = tableCard.Id;
            deck.View();
            for (var frame = 0; frame < 5; frame++)
                yield return null;
            var expected = deck.Cards.Select(card => card.Id).Append(cardId).ToList();

            // The scoreboard can cover the middle of the handle
            var handleCorners = new Vector3[4];
            ((RectTransform)deck.Viewer.transform.Find("Handle")).GetWorldCorners(handleCorners);
            var eventData = BeginDrag(tableCard, Vector2.zero);
            yield return null;
            yield return DragTo(eventData, handleCorners[0] + new Vector3(5, 5));
            var dragged = CardModel.GetPointerDrag(eventData);
            Assert.IsNotNull(dragged.PlaceHolder);
            Assert.IsTrue(dragged.PlaceHolder.IsChildOf(deck.Viewer.transform), "The viewer takes the card");
            Assert.AreEqual(0, dragged.PlaceHolder.GetSiblingIndex(), "The leftmost slot is the top of the stack");
            Drop(eventData);
            if (isClosedWhileLanding)
                deck.Viewer.Close();
            yield return new WaitForSeconds(1);
            CollectionAssert.AreEqual(expected, deck.Cards.Select(card => card.Id));
            Assert.IsEmpty(TableCards(controller));
        }

        private static PointerEventData BeginDrag(CardModel cardModel, Vector2 grabOffset)
        {
            var eventData = new PointerEventData(EventSystem.current)
            {
                pointerId = 0,
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, cardModel.transform.position) + grabOffset
            };
            Hover(eventData, cardModel.gameObject);
            eventData.pressPosition = eventData.position;
            eventData.pointerPress = cardModel.gameObject;
            eventData.pointerDrag = cardModel.gameObject;
            ExecuteEvents.Execute(cardModel.gameObject, eventData, ExecuteEvents.pointerDownHandler);
            eventData.position += Vector2.one * 20;
            eventData.dragging = true;
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            return eventData;
        }

        private static GameObject TopHit(PointerEventData eventData)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            return hits.Select(result => result.gameObject).FirstOrDefault();
        }

        private static IEnumerator DragTo(PointerEventData eventData, Vector2 position)
        {
            eventData.position = position;
            Hover(eventData, TopHit(eventData));
            // No real pointer is pressed, so keep the table from ending this drag as stale on a slow machine
            typeof(CgsNetPlayable).GetField("_stalePointerTime", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(CardModel.GetPointerDrag(eventData), float.MinValue);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            yield return null;
        }

        private static void Drop(PointerEventData eventData)
        {
            var hit = TopHit(eventData);
            Hover(eventData, hit);
            ExecuteEvents.Execute(eventData.pointerPress, eventData, ExecuteEvents.pointerUpHandler);
            if (hit != null)
                ExecuteEvents.ExecuteHierarchy(hit, eventData, ExecuteEvents.dropHandler);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.endDragHandler);
            eventData.dragging = false;
            eventData.pointerDrag = null;
            Hover(eventData, null);
        }

        private static List<string> HandCardIds(PlayController controller, int handIndex) =>
            CgsNetManager.Instance.IsOnline
                ? CgsNetManager.Instance.LocalPlayer.HandCards[handIndex].Select(card => card.Id).ToList()
                : controller.Drawer.GetLocalHandCardIds()[handIndex].ToList();

        private static IEnumerator PutCardOnTable(PlayController controller, Action<CardModel> onAdded)
        {
            controller.AddCard(controller.CurrentDeckStack.Cards[0]);
            CardModel tableCard = null;
            for (var frame = 0; frame < TimeoutFrames && tableCard == null; frame++)
            {
                tableCard = TableCards(controller).FirstOrDefault();
                yield return null;
            }

            Assert.IsNotNull(tableCard, "A card is on the table");
            onAdded(tableCard);
        }

        // An open dialog keeps hosting waiting, so the table stays local
        private static IEnumerator WaitForLocalTable()
        {
            for (var frame = 0; frame < TimeoutFrames && !PlayController.Instance.Drawer.HasCards; frame++)
            {
                AnswerStartPrompts();
                if (PlayController.Instance.Drawer.HasCards)
                    break;
                yield return null;
            }

            CardGameManager.Instance.Messenger.Show("Keeping the table busy");
            for (var frame = 0; frame < 5; frame++)
                yield return null;
            // The dialog must not cover the drawer in the way of the pointer
            foreach (var canvas in CardGameManager.Instance.Messenger.GetComponentsInChildren<Canvas>())
                if (canvas.TryGetComponent<GraphicRaycaster>(out var raycaster))
                    raycaster.enabled = false;
            Assert.IsFalse(CgsNetManager.Instance.IsOnline, "The table is not hosted yet");
        }

        private static void AnswerStartPrompts()
        {
            var dealer = Object.FindObjectsByType<HandDealer>().FirstOrDefault(d => d.gameObject.activeInHierarchy);
            var messenger = CardGameManager.Instance.Messenger;
            if (dealer != null)
                dealer.Confirm();
            else if (messenger.IsShowing)
            {
                if (messenger.CurrentMessageKey == StartDecksMessageKey)
                    messenger.ChooseYes();
                else
                    messenger.ChooseNo();
            }
        }

        private IEnumerator OpenSoloTable()
        {
            foreach (var manager in Object.FindObjectsByType<CardGameManager>())
                Object.Destroy(manager.gameObject);
            yield return null;
            CardGameManager.LaunchDeepLink = () => null;
            _isMenuLoaded = true;
            yield return SceneManager.LoadSceneAsync(Tags.MainMenuSceneIndex);
            var mainMenu = Object.FindObjectsByType<MainMenu>().Single();
            for (var frame = 0; frame < TimeoutFrames && mainMenu.IsWaitingForLanguage; frame++)
                yield return null;
            Assert.AreEqual(Tags.StandardPlayingCardsDirectoryName, CardGameManager.Current.Id);

            CardGameManager.Instance.IsSearchingForServer = false;
            yield return SceneManager.LoadSceneAsync(Tags.PlayModeSceneIndex);
        }

        // As a player would: accept the start decks and deal the starting hand, then wait for the table to be hosted
        private static IEnumerator WaitForHostedTable()
        {
            for (var frame = 0; frame < TimeoutFrames && !(CgsNetManager.Instance != null &&
                                                           CgsNetManager.Instance.IsHost); frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsTrue(CgsNetManager.Instance.IsHost, "The solo table is hosted");
            for (var frame = 0; frame < 10; frame++)
                yield return null;
        }

        private static List<CardModel> TableCards(PlayController controller) => controller.PlayAreaCardZone
            .GetComponentsInChildren<CardModel>()
            .Where(cardModel => cardModel.transform.parent == controller.PlayAreaCardZone.transform).ToList();

        // Sends the events that the input module sends for a mouse drag from the card to the target
        private static IEnumerator DragAndDrop(CardModel cardModel, GameObject target)
        {
            var eventData = new PointerEventData(EventSystem.current)
            {
                pointerId = 0,
                button = PointerEventData.InputButton.Left,
                position = RectTransformUtility.WorldToScreenPoint(null, cardModel.transform.position)
            };
            Hover(eventData, cardModel.gameObject);
            eventData.pressPosition = eventData.position;
            eventData.pointerPress = cardModel.gameObject;
            eventData.pointerDrag = cardModel.gameObject;
            ExecuteEvents.Execute(cardModel.gameObject, eventData, ExecuteEvents.pointerDownHandler);
            yield return null;

            eventData.position += Vector2.one * 20;
            eventData.dragging = true;
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            yield return null;

            // As the input module does each frame, deliver hover, drag and drop to what the raycast hits first
            eventData.position = RectTransformUtility.WorldToScreenPoint(null, target.transform.position);
            Hover(eventData, TopHitOver(eventData, target));
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            yield return null;

            // Raycast again now that the card is under the pointer, so a card that blocks raycasts would fail
            var hit = TopHitOver(eventData, target);
            Hover(eventData, hit);
            ExecuteEvents.Execute(eventData.pointerPress, eventData, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.ExecuteHierarchy(hit, eventData, ExecuteEvents.dropHandler);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.endDragHandler);
            eventData.dragging = false;
            eventData.pointerDrag = null;
            Hover(eventData, null);
        }

        private static GameObject TopHitOver(PointerEventData eventData, GameObject target)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            var hit = hits.Select(result => result.gameObject).FirstOrDefault();
            Assert.IsNotNull(hit, $"The pointer is over the {target.name}");
            Assert.IsTrue(hit.transform.IsChildOf(target.transform),
                $"The pointer is over the {target.name}, not {hit.name}");
            return hit;
        }

        // As the input module does: exit what was hovered and enter the target, up to but not including their common root
        private static void Hover(PointerEventData eventData, GameObject target)
        {
            var targetChain = new List<GameObject>();
            for (var current = target != null ? target.transform : null; current != null; current = current.parent)
                targetChain.Add(current.gameObject);
            var commonRoot = targetChain.FirstOrDefault(eventData.hovered.Contains);

            foreach (var hovered in eventData.hovered.TakeWhile(hovered => hovered != commonRoot).ToList())
            {
                if (hovered != null)
                    ExecuteEvents.Execute(hovered, eventData, ExecuteEvents.pointerExitHandler);
                eventData.hovered.Remove(hovered);
            }

            eventData.hovered.RemoveAll(hovered => hovered == null);
            var entered = targetChain.TakeWhile(current => current != commonRoot).ToList();
            foreach (var current in entered)
                ExecuteEvents.Execute(current, eventData, ExecuteEvents.pointerEnterHandler);
            eventData.hovered.InsertRange(0, entered);
            eventData.pointerEnter = target;
        }
    }
}
#endif
