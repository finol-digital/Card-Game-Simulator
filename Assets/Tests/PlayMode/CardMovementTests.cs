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
using Cgs.CardGameView.Viewer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>Cards are seen moving to where they go, while they are already there for everything else.</summary>
    public class CardMovementTests : SoloTableTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private static PlayController Controller => PlayController.Instance;

        private static List<CardModel> HandCards => Controller.Drawer
            .GetCardZoneTransform(Controller.Drawer.SelectedHandIndex).GetComponentsInChildren<CardModel>().ToList();

        private static float AlphaOf(CardModel card) => card.GetComponent<CanvasGroup>().alpha;

        private static Vector2 StartOf(CardFlight flight) =>
            ((CardPose)typeof(CardFlight).GetField("_start", Private).GetValue(flight)).Position;

        private static void AssertSettled()
        {
            Assert.IsEmpty(CardFlight.Active, "Every card has arrived");
            Assert.IsEmpty(Object.FindObjectsByType<CardFlight>(), "No image of a moving card is left");
            foreach (var card in HandCards.Concat(TableCards(Controller)))
            {
                Assert.IsFalse(card.IsArriving);
                Assert.AreEqual(1f, AlphaOf(card), $"{card.name} is fully visible");
            }
        }

        private static IEnumerator WaitUntil(Func<bool> condition, string message)
        {
            for (var frame = 0; frame < TimeoutFrames && !condition(); frame++)
                yield return null;
            Assert.IsTrue(condition(), message);
        }

        private static CardZone CreateRow(Vector2 position, FacePreference face = FacePreference.Any,
            float cardRotation = 0) => (CardZone)Controller.CreateZone(new GamePlayZoneParams
        {
            Type = nameof(GamePlayZoneType.Horizontal), Name = "Row", Position = position,
            Rotation = Quaternion.identity, Size = new Vector2(800, 400), Face = face.ToString(),
            Action = string.Empty, DefaultCardRotation = cardRotation
        });

        private static void MoveWithMenu(object source, ICardContainer destination)
        {
            if (source is CardModel card)
                Controller.ShowMoveMenu(card);
            else
                Controller.ShowMoveMenu((CardStack)source);
            var menu = Object.FindObjectsByType<MoveMenu>().Single();
            typeof(MoveMenu).GetField("_selectedCardContainer", Private).SetValue(menu, destination);
            menu.Move();
        }

        [UnityTest]
        public IEnumerator DealtCardsMoveFromTheDeckToTheHand([Values] bool isHosted)
        {
            yield return OpenSoloTable();
            yield return isHosted ? WaitForHostedTable() : WaitForLocalTable();
            yield return new WaitForSeconds(1);
            AssertSettled();

            var deck = Controller.CurrentDeckStack;
            var before = HandCards;
            var dealt = deck.Cards.Reverse().Take(3).Select(card => card.Id).ToList();
            var deckPosition = (Vector2)deck.transform.position;
            Controller.DealHand(3);
            yield return WaitUntil(() => HandCards.Count == before.Count + 3, "The cards are in the hand");

            var cards = HandCards.Except(before).ToList();
            CollectionAssert.AreEquivalent(dealt, cards.Select(card => card.Id));
            Assert.AreEqual(3, CardFlight.Active.Count, "Each card moves");
            Assert.IsTrue(cards.All(card => card.IsArriving && AlphaOf(card) == CardPlaceHolder.Opacity),
                "The slots of the cards show where they go");
            Assert.Less(Vector2.Distance(deckPosition, StartOf(CardFlight.Active[2])), 1f,
                "The cards come from the deck");

            // The hand can be synced several times before every card is there
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The cards arrive");
            Assert.IsTrue(cards.All(card => card != null), "The cards in the hand are never replaced");
            Assert.IsTrue(before.All(card => card != null), "The cards that were in the hand stay");
            yield return new WaitForSeconds(0.5f);
            AssertSettled();
            CollectionAssert.AreEqual(HandCardIds(Controller, 0), HandCards.Select(card => card.Id));
        }

        [UnityTest]
        public IEnumerator EveryCardOfALargeDealMovesInTime()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
            yield return new WaitForSeconds(1);

            Assert.LessOrEqual(CardFlight.GetDelay(29, 30) + CardFlight.Duration, 1f);
            Assert.AreEqual(0, CardFlight.GetDelay(0, 1));
            Controller.DealHand(30);
            Assert.AreEqual(30, CardFlight.Active.Count, "Every card moves");
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The cards arrive");
            AssertSettled();
        }

        [UnityTest]
        public IEnumerator DealingMoreCardsThanRemainMovesOnlyThoseThatExist([Values] bool isHosted)
        {
            yield return OpenSoloTable();
            yield return isHosted ? WaitForHostedTable() : WaitForLocalTable();
            yield return new WaitForSeconds(1);

            var deck = Controller.CurrentDeckStack;
            deck.Cards = deck.Cards.Take(3).ToList();
            var count = HandCards.Count;
            Controller.DealHand(7);
            yield return WaitUntil(() => HandCards.Count == count + 3, "The remaining cards are in the hand");
            Assert.AreEqual(3, CardFlight.Active.Count, "Exactly the remaining cards move");
            yield return WaitUntil(() => deck == null, "The empty deck is removed");
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The cards arrive");
            AssertSettled();
        }

        [UnityTest]
        public IEnumerator HostingWhileCardsMoveKeepsEachCardOnce()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
            Controller.DealHand(10);
            var hand = HandCards.Select(card => card.Id).ToList();
            CardGameManager.Instance.Messenger.OkClose();
            yield return WaitForHostedTable();

            CollectionAssert.AreEqual(hand, HandCardIds(Controller, 0), "The hosted hand has every dealt card once");
            CollectionAssert.AreEqual(hand, HandCards.Select(card => card.Id));
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The cards arrive");
            AssertSettled();
        }

        [UnityTest]
        public IEnumerator PressingOrDeletingAMovingCardEndsItsMovement()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
            yield return new WaitForSeconds(1);

            Controller.DealHand(2);
            var cards = HandCards.Where(card => card.IsArriving).ToList();
            Assert.AreEqual(2, cards.Count);
            cards[0].OnPointerDown(new PointerEventData(EventSystem.current) { pointerId = 0 });
            Assert.IsFalse(cards[0].IsArriving, "A pressed card is there at once");
            Assert.AreEqual(1f, AlphaOf(cards[0]));
            Assert.AreEqual(1, CardFlight.Active.Count);

            Object.Destroy(cards[1].gameObject);
            yield return null;
            yield return null;
            Assert.IsEmpty(CardFlight.Active, "Nothing moves to a card that is gone");
            Assert.IsEmpty(Object.FindObjectsByType<CardFlight>());
        }

        [UnityTest]
        public IEnumerator CardsMoveToTheTabOfAHandThatDoesNotShowThem()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
            yield return new WaitForSeconds(1);

            // Docked, so only the tabs show
            for (var i = 0; i < 3; i++)
                Controller.Drawer.ViewLess();
            yield return null;
            Controller.DealHand(1);
            var card = HandCards.Single(handCard => handCard.IsArriving);
            Assert.IsTrue(Controller.Drawer.TryGetTab(card.ParentCardZone, out var tab));
            var corners = new Vector3[4];
            tab.GetWorldCorners(corners);
            yield return null;
            Assert.IsTrue(CardFlightEnd.AtCard(card).TryGetPose(out var pose));
            Assert.Less(Vector2.Distance((corners[0] + corners[2]) / 2, pose.Position), 1f);

            Controller.Drawer.ViewMore();
            Controller.Drawer.ViewMore();
            yield return null;
            Assert.IsTrue(CardFlightEnd.AtCard(card).TryGetPose(out pose));
            Assert.Less(Vector2.Distance(card.transform.position, pose.Position), 1f,
                "The card moves to its slot once that shows");
            yield return new WaitForSeconds(1);
            AssertSettled();
        }

        [UnityTest]
        public IEnumerator CardsMovedWithTheMenuMoveFromWhereTheyWere([Values] bool isHosted)
        {
            yield return OpenSoloTable();
            yield return isHosted ? WaitForHostedTable() : WaitForLocalTable();
            var row = CreateRow(new Vector2(0, 700), FacePreference.Down, 90);
            yield return new WaitForSeconds(1);

            // From the hand to the table
            var handCard = HandCards.First();
            var id = handCard.Id;
            var from = (Vector2)handCard.transform.position;
            var handCount = HandCards.Count;
            MoveWithMenu(handCard, Controller);
            yield return WaitUntil(() => TableCards(Controller).Count == 1 && CardFlight.Active.Count == 1,
                "The card moves to the table");
            Assert.Less(Vector2.Distance(from, StartOf(CardFlight.Active[0])), 1f, "It comes from the hand");
            var tableCard = TableCards(Controller).Single();
            Assert.AreEqual(id, tableCard.Id);
            Assert.IsTrue(tableCard.IsArriving);
            yield return WaitUntil(() => HandCards.Count == handCount - 1, "The card left the hand");
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The card arrives");

            // From the table to a zone, which turns it over and around
            from = tableCard.transform.position;
            MoveWithMenu(tableCard, row);
            yield return WaitUntil(() => row.GetComponentsInChildren<CardModel>().Length == 1 &&
                                         CardFlight.Active.Count == 1, "The card moves to the zone");
            Assert.Less(Vector2.Distance(from, StartOf(CardFlight.Active[0])), 1f, "It comes from the table");
            var zoneCard = row.GetComponentInChildren<CardModel>();
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The card arrives");
            Assert.IsEmpty(TableCards(Controller));
            Assert.IsTrue(zoneCard.IsFacedown);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, 0, 90), zoneCard.transform.localRotation), 1f);

            // From the zone to the deck
            var deck = Controller.CurrentDeckStack;
            var deckCount = deck.Cards.Count;
            MoveWithMenu(zoneCard, deck);
            yield return WaitUntil(() => deck.Cards.Count == deckCount + 1 && CardFlight.Active.Count == 1,
                "The card moves to the deck");
            Assert.AreEqual(id, deck.Cards[^1].Id);
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The card arrives");
            Assert.IsEmpty(row.GetComponentsInChildren<CardModel>());

            // From the deck to the hand
            from = deck.transform.position;
            MoveWithMenu(deck, Controller.Drawer);
            yield return WaitUntil(() => HandCards.Count == handCount && CardFlight.Active.Count == 1,
                "The card moves to the hand");
            Assert.Less(Vector2.Distance(from, StartOf(CardFlight.Active[0])), 1f, "It comes from the deck");
            Assert.IsTrue(HandCards.First().IsArriving);
            Assert.AreEqual(id, HandCards.First().Id);
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The card arrives");
            AssertSettled();
        }

        [UnityTest]
        public IEnumerator StartingCardsMoveFromTheDeckStraightToWhereTheyGo([Values] bool isHosted)
        {
            yield return OpenSoloTable();
            yield return isHosted ? WaitForHostedTable() : WaitForLocalTable();
            var row = CreateRow(new Vector2(0, 700), FacePreference.Down, 90);
            yield return new WaitForSeconds(1);

            var deck = Controller.CurrentDeckStack;
            var expected = deck.Cards.Select(card => card.Id).ToList();
            var played = new[] { expected[2], expected[5], expected[9] };
            var deckPosition = (Vector2)deck.transform.position;
            StartCards(deck, (new Vector2(3, -2), 5), (new Vector2(0, 7), 9), (new Vector2(-3, -2), 2));
            foreach (var index in new[] { 9, 5, 2 })
                expected.RemoveAt(index);

            yield return WaitUntil(() => CardFlight.Active.Count == 3, "Every card moves");
            Assert.Less(Vector2.Distance(deckPosition, StartOf(CardFlight.Active[2])), 1f, "They come from the deck");
            CollectionAssert.AreEqual(expected, deck.Cards.Select(card => card.Id), "Exactly these cards left the deck");
            var rowCard = row.GetComponentsInChildren<CardModel>().Single();
            Assert.AreEqual(played[2], rowCard.Id, "The card over the row is created in it");
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "The cards arrive");
            AssertSettled();
            Assert.IsNotNull(rowCard, "The card in the row does not move a second time");
            Assert.AreSame(row.transform, rowCard.transform.parent);
            Assert.IsTrue(rowCard.IsFacedown);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, 0, 90), rowCard.transform.localRotation), 1f);
            CollectionAssert.AreEquivalent(new[] { played[0], played[1] },
                TableCards(Controller).Select(card => card.Id));
            Assert.Less(Vector2.Distance(new Vector2(300, -200),
                TableCards(Controller).Single(card => card.Id == played[1]).transform.localPosition), 1f);
        }

        private static void StartCards(CardStack stack, params (Vector2 Position, int Index)[] plays)
        {
            var cards = plays.ToDictionary(
                play => new DeckPlayCard(string.Empty, string.Empty, new Float2(play.Position.x, play.Position.y), 0),
                play => new Dictionary<CardStack, List<int>> { { stack, new List<int> { play.Index } } });
            typeof(PlayController).GetMethod("MoveToPlay", Private).Invoke(Controller, new object[] { cards });
        }

        [UnityTest]
        public IEnumerator SyncingAHandKeepsItsCardsAndPlaceHolders()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
            yield return new WaitForSeconds(1);

            var row = HandCards.First().ParentCardZone;
            foreach (var card in HandCards)
                Object.DestroyImmediate(card.gameObject);
            var deck = Controller.CurrentDeckStack;
            var (a, b, c) = (deck.Cards[0], deck.Cards[1], deck.Cards[2]);
            var prefab = (GameObject)typeof(PlayController).GetField("cardModelPrefab", Private).GetValue(Controller);
            CardModel Create(UnityCard card)
            {
                var model = Object.Instantiate(prefab, row.transform)
                    .GetComponent<CardModel>();
                model.Value = card;
                return model;
            }

            row.SyncCards(new[] { a, b, a, c }, Create);
            var models = HandCards;
            CollectionAssert.AreEqual(new[] { a, b, a, c }, models.Select(model => model.Value));
            var placeHolder = CardPlaceHolder.Create(models[0], row);
            placeHolder.transform.SetSiblingIndex(3);

            // The copy at the end stays, and the placeholder stays in front of the same card
            row.SyncCards(new[] { b, a, c }, Create);
            Assert.AreEqual(4, row.transform.childCount);
            Assert.AreSame(models[1], row.transform.GetChild(0).GetComponent<CardModel>());
            Assert.AreSame(models[2], row.transform.GetChild(1).GetComponent<CardModel>());
            Assert.AreSame(placeHolder.transform, row.transform.GetChild(2));
            Assert.AreSame(models[3], row.transform.GetChild(3).GetComponent<CardModel>());

            // The card after the placeholder is gone, and the others change places
            row.SyncCards(new[] { a, b, a }, Create);
            Assert.AreSame(models[1], row.transform.GetChild(1).GetComponent<CardModel>());
            Assert.AreSame(models[2], row.transform.GetChild(2).GetComponent<CardModel>());
            Assert.AreSame(placeHolder.transform, row.transform.GetChild(3));
            row.SyncCards(new[] { a, a, b }, Create);
            Assert.AreSame(models[1], row.transform.GetChild(2).GetComponent<CardModel>());
            yield return null;
            Assert.IsTrue(models[0] == null && models[3] == null, "Cards that left are destroyed");
        }
    }
}
#endif
