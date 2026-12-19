/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.GameContent;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Tests.PlayMode
{
    public class StackLoadingTests
    {
        private readonly List<GameObject> _objects = new();
        private UnityCardGame _previousGame;
        private bool _previousAutoStack;
        private PlayController _controller;
        private UnityCard _firstCard;
        private UnityCard _secondCard;

        [SetUp]
        public void SetUp()
        {
            _previousAutoStack = PlaySettings.AutoStackCards;
            PlaySettings.AutoStackCards = true;
            _previousGame = CardGameManager.Current;
            var game = new UnityCardGame(null, "stack_loading_tests")
            {
                CardSize = new Float2(2, 3), CardProperties = new List<PropertyDef>()
            };
            typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current)).SetValue(null, game);
            _firstCard = new UnityCard(game, "first", "First", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false);
            _secondCard = new UnityCard(game, "second", "Second", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false);
            game.Add(_firstCard, false);
            game.Add(_secondCard, false);

            NewObject("NetworkManager").AddComponent<CgsNetManager>();
            var controllerObject = NewObject("PlayController");
            controllerObject.SetActive(false);
            _controller = controllerObject.AddComponent<PlayController>();
            var area = NewObject("PlayArea", typeof(RectTransform), typeof(NetworkObject)).AddComponent<CardZone>();
            SetField(_controller, "playAreaCardZone", area);

            var prefab = NewObject("StackPrefab", typeof(RectTransform), typeof(NetworkObject));
            var stack = prefab.AddComponent<CardStack>();
            SetField(stack, "topCard", prefab.AddComponent<Image>());
            SetField(stack, "deckLabel", NewLabel("DeckLabel", prefab.transform));
            SetField(stack, "countLabel", NewLabel("CountLabel", prefab.transform));
            SetField(_controller, "cardStackPrefab", prefab);
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = _objects.Count - 1; i >= 0; i--)
                Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current)).SetValue(null, _previousGame);
            PlaySettings.AutoStackCards = _previousAutoStack;
        }

        [Test]
        public void AuthoredStackLabelIsExplicitAndUserRenameClearsItEvenWhenUnchanged()
        {
            var game = CardGameManager.Current;
            game.GamePlayDeckName = "Deck";
            game.Localization = LocalizationJson.ReadManifest(@"{""defaultLocale"":""es"",""locales"":{""es"":{""inline"":{""game"":{""gamePlayDeckName"":""Mazo""}}}}}").Value;
            var reference = new GameContentLabel { Kind = "gamePlayDeckName", Key = "Deck" };
            var authored = _controller.CreateCardStack("Deck", new[] { _firstCard }, Vector2.zero,
                Quaternion.identity, new CardStackCreationOptions { AutoStackCards = false, Label = reference });
            var user = _controller.CreateCardStack("Deck", new[] { _firstCard }, Vector2.right * 600,
                Quaternion.identity, false, autoStackCards: false);
            Assert.That(authored.DisplayName, Is.EqualTo("Mazo"));
            Assert.That(authored.Name, Is.EqualTo("Deck"));
            Assert.That(user.DisplayName, Is.EqualTo("Deck"), "A matching user label is not provenance.");
            authored.Name = "Deck";
            Assert.That(authored.ContentLabel, Is.Null);
            Assert.That(authored.DisplayName, Is.EqualTo("Deck"));
        }

        [Test]
        public void LoadingAuthoredCardsOntoUserStackDoesNotReclassifyTheExistingStack()
        {
            var game = CardGameManager.Current;
            game.GamePlayDeckName = "Deck";
            game.Localization = LocalizationJson.ReadManifest(@"{""defaultLocale"":""es"",""locales"":{""es"":{""inline"":{""game"":{""gamePlayDeckName"":""Mazo""}}}}}").Value;
            var user = Load(_firstCard, Vector2.zero);
            var merged = _controller.CreateCardStack("Deck", new[] { _secondCard }, Vector2.zero,
                Quaternion.identity, new CardStackCreationOptions
                {
                    Label = new GameContentLabel { Kind = "gamePlayDeckName", Key = "Deck" }
                });
            Assert.That(merged, Is.SameAs(user));
            Assert.That(merged.ContentLabel, Is.Null);
            Assert.That(merged.DisplayName, Is.EqualTo("Deck"));
            Assert.That(merged.Cards.Count, Is.EqualTo(2));
        }

        [Test]
        public void LoadingTwoDecksAtSamePositionCombinesCardsBeforeStart()
        {
            var first = Load(_firstCard, Vector2.zero);
            _controller.CurrentDeckStack = Load(_secondCard, Vector2.zero);

            Assert.AreSame(first, _controller.CurrentDeckStack);
            Assert.AreEqual(1, _controller.AllCardStacks.Count());
            CollectionAssert.AreEqual(new[] { _firstCard, _secondCard }, first.Cards);
            Assert.AreEqual(_secondCard.Id, _controller.CurrentDeckStack.OwnerPopCard());
            Assert.AreEqual(_firstCard.Id, first.Cards.Single().Id);
        }

        [TestCase(1.5f, 0f, 0f, true)]
        [TestCase(2f, 0f, 0f, false)]
        [TestCase(4f, 0f, 0f, false)]
        [TestCase(2.25f, 0f, 90f, true)]
        [TestCase(0f, 2.75f, 90f, false)]
        public void LoadingUsesCardFootprints(float x, float y, float rotation, bool overlaps)
        {
            var first = Load(_firstCard, Vector2.zero);
            var second = Load(_secondCard, new Vector2(x, y) * CardGameManager.PixelsPerInch, rotation);

            Assert.AreEqual(overlaps, first == second);
            Assert.AreEqual(overlaps ? 1 : 2, _controller.AllCardStacks.Count());
            Assert.AreEqual(2, _controller.AllCardStacks.Sum(stack => stack.Cards.Count));
        }

        [Test]
        public void DisabledAutoStackKeepsOverlappingDecksSeparate()
        {
            PlaySettings.AutoStackCards = false;
            var first = Load(_firstCard, Vector2.zero);
            var second = Load(_secondCard, Vector2.zero);

            Assert.AreNotSame(first, second);
            Assert.AreEqual(2, _controller.AllCardStacks.Count());
            CollectionAssert.AreEqual(new[] { _firstCard }, first.Cards);
            CollectionAssert.AreEqual(new[] { _secondCard }, second.Cards);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RequestSettingOverridesLocalSetting(bool requestedAutoStack)
        {
            PlaySettings.AutoStackCards = !requestedAutoStack;
            var first = Load(_firstCard, Vector2.zero);
            var second = _controller.CreateCardStack("Requested deck", new[] { _secondCard }, Vector2.zero,
                Quaternion.identity, false, autoStackCards: requestedAutoStack);

            Assert.AreEqual(requestedAutoStack, first == second);
            Assert.AreEqual(2, _controller.AllCardStacks.Sum(stack => stack.Cards.Count));
        }

        [Test]
        public void LoadingDoesNotAddCardsToADeletingStack()
        {
            var first = Load(_firstCard, Vector2.zero);
            first.RequestDelete();
            var second = Load(_secondCard, Vector2.zero);

            Assert.AreNotSame(first, second);
            CollectionAssert.AreEqual(new[] { _secondCard }, second.Cards);
        }

        [Test]
        public void LoadingOntoFaceupStackUpdatesTheVisibleTopCard()
        {
            _firstCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            _secondCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            var first = Load(_firstCard, Vector2.zero);
            first.IsTopFaceup = true;

            var second = Load(_secondCard, Vector2.zero);

            Assert.AreSame(first, second);
            Assert.IsTrue(first.IsTopFaceup);
            Assert.AreSame(_secondCard.ImageSprite, first.GetComponent<Image>().sprite);
        }

        [Test]
        public void RemovingTheTopOfAFaceupStackShowsTheNewTopCard()
        {
            _firstCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            _secondCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            var stack = Load(_firstCard, Vector2.zero);
            Load(_secondCard, Vector2.zero);
            stack.IsTopFaceup = true;

            Assert.AreEqual(_secondCard.Id, stack.OwnerPopCard());

            Assert.AreSame(_firstCard, stack.FaceupTopCard);
            Assert.AreSame(_firstCard.ImageSprite, stack.TopCardImage.sprite);
        }

        [Test]
        public void RemovingBelowTheTopOfAFaceupStackKeepsTheTopCard()
        {
            _firstCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            _secondCard.ImageSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.one * 0.5f);
            var stack = Load(_firstCard, Vector2.zero);
            Load(_secondCard, Vector2.zero);
            stack.IsTopFaceup = true;

            Assert.AreEqual(_firstCard.Id, stack.OwnerRemoveAt(0));

            Assert.AreSame(_secondCard, stack.FaceupTopCard);
            Assert.AreSame(_secondCard.ImageSprite, stack.TopCardImage.sprite);
        }

        [Test]
        public void StackMoveRejectsChangedContentsAndMissingDestinationsBeforeRemovingAnything()
        {
            var stack = Load(_firstCard, Vector2.zero);
            Load(_secondCard, Vector2.zero);
            var version = stack.ContentsVersion;
            stack.OwnerInsert(0, _firstCard.Id);
            var added = new List<UnityCard>();
            bool Add(UnityCard card)
            {
                added.Add(card);
                return true;
            }

            Assert.IsFalse(stack.TryMoveCard(0, _firstCard.Id, version, Add));
            Assert.IsFalse(stack.TryMoveCard(1, _secondCard.Id, stack.ContentsVersion, Add));
            Assert.IsFalse(stack.TryMoveCard(3, _firstCard.Id, stack.ContentsVersion, Add));
            Assert.IsFalse(stack.TryMoveCard(0, _firstCard.Id, stack.ContentsVersion, _ => false));
            Assert.IsEmpty(added);
            CollectionAssert.AreEqual(new[] { _firstCard, _firstCard, _secondCard }, stack.Cards);

            Assert.IsTrue(stack.TryMoveCard(1, _firstCard.Id, stack.ContentsVersion, Add));
            CollectionAssert.AreEqual(new[] { _firstCard }, added);
            CollectionAssert.AreEqual(new[] { _firstCard, _secondCard }, stack.Cards);
        }

#if UNITY_EDITOR
        private sealed class MoveTestModal : Cgs.Menu.Modal
        {
            public bool Blocked { get; set; }
            public override bool IsBlocked => Blocked;
        }

        [Test]
        public void MovingARebuiltViewerCardRemovesOnlyThatCardFromItsStack()
        {
            var stack = Load(_firstCard, Vector2.zero);
            Load(_secondCard, Vector2.zero);
            var destination = Load(_firstCard, Vector2.right * 600);
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Prefabs/CardGameView/Viewer/Stack Viewer.prefab");
            var viewer = Object.Instantiate(prefab).GetComponent<StackViewer>();
            _objects.Add(viewer.gameObject);
            viewer.gameObject.SetActive(true);
            viewer.SendMessage("Start");
            viewer.Sync(stack);

            var model = viewer.GetComponentsInChildren<CardModel>(true).Single(card => card.Value == _firstCard);
            Assert.AreEqual((Cgs.CardGameView.Viewer.CardAction)CardActionPanel.Move, model.DefaultAction);
            var menuObject = NewObject("MoveMenu", typeof(RectTransform));
            menuObject.SetActive(false);
            var modal = menuObject.AddComponent<MoveTestModal>();
            var menu = menuObject.AddComponent<MoveMenu>();
            SetField(menu, "_selectedCardModel", model);
            SetField(menu, "_sourceZone", model.ParentCardZone);
            var available = typeof(MoveMenu).GetProperty("IsSourceAvailable",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsTrue((bool)available.GetValue(menu));
            model.ParentCardZone.gameObject.SetActive(false);
            Assert.IsFalse((bool)available.GetValue(menu), "A move cannot use a selection from an inactive hand.");
            model.ParentCardZone.gameObject.SetActive(true);
            var group = NewObject("Destinations").AddComponent<ToggleGroup>();
            group.allowSwitchOff = true;
            var first = NewObject("First", typeof(RectTransform)).AddComponent<Toggle>();
            var second = NewObject("Second", typeof(RectTransform)).AddComponent<Toggle>();
            first.isOn = second.isOn = false;
            first.group = second.group = group;
            first.onValueChanged.AddListener(_ => menu.SelectCardContainer(first, _controller));
            second.onValueChanged.AddListener(_ => menu.SelectCardContainer(second, destination));
            first.isOn = true;
            second.isOn = true;
            Assert.AreEqual(2, stack.Cards.Count);
            second.isOn = false;
            Assert.AreEqual(2, stack.Cards.Count, "Deselection must not move a card.");
            group.allowSwitchOff = false;
            second.isOn = true;
            second.gameObject.AddComponent<MoveDestinationClick>().Initialize(menu, second);
            var click = new PointerEventData(null) { clickCount = 1 };
            ExecuteEvents.Execute(second.gameObject, click, ExecuteEvents.pointerClickHandler);
            Assert.AreEqual(2, stack.Cards.Count, "A single click after keyboard selection must not move a card.");
            modal.Blocked = true;
            click.clickCount = 2;
            ExecuteEvents.Execute(second.gameObject, click, ExecuteEvents.pointerClickHandler);
            Assert.AreEqual(2, stack.Cards.Count, "A covered menu must ignore double-clicks.");
            modal.Blocked = false;
            click.clickCount = 1;
            ExecuteEvents.Execute(second.gameObject, click, ExecuteEvents.pointerClickHandler);
            click.clickCount = 2;
            ExecuteEvents.Execute(second.gameObject, click, ExecuteEvents.pointerClickHandler);

            CollectionAssert.AreEqual(new[] { _secondCard }, stack.Cards);
            CollectionAssert.AreEqual(new[] { _firstCard, _firstCard }, destination.Cards);
        }
#endif

        private CardStack Load(UnityCard card, Vector2 position, float rotation = 0)
        {
            return _controller.CreateCardStack("Deck", new[] { card }, position,
                Quaternion.Euler(0, 0, rotation), false);
        }

        private GameObject NewObject(string name, params System.Type[] components)
        {
            var gameObject = new GameObject(name, components);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static Text NewLabel(string name, Transform parent)
        {
            var label = new GameObject(name, typeof(RectTransform)).AddComponent<Text>();
            label.transform.SetParent(parent);
            return label;
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }
    }
}
