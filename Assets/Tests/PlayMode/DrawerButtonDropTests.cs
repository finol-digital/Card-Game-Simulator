/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cgs;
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
                var dealer = Object.FindObjectsByType<HandDealer>()
                    .FirstOrDefault(d => d.gameObject.activeInHierarchy);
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
