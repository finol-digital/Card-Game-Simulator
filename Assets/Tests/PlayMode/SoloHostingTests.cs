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
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>A solo table is playable before CGS hosts it, and hosting keeps what is already on the table.</summary>
    public class SoloHostingTests
    {
        private const string HasSeenWelcome = "HasSeenWelcome";
        private const string StartDecksMessageKey = "play.load.decks";
        private const int TimeoutFrames = 1200;

        private Func<string> _launchDeepLink;
        private int _hasSeenWelcome;
        private string _defaultGame;
        private bool _isMenuLoaded;
        private NetworkManager _client;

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
            if (_client != null)
            {
                if (_client.IsListening)
                    _client.Shutdown();
                yield return null;
                Object.Destroy(_client.gameObject);
                _client = null;
            }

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
            var empty = SceneManager.CreateScene("SoloHostingTests " + Guid.NewGuid());
            SceneManager.SetActiveScene(empty);
            foreach (var scene in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                         .Where(scene => scene != empty).ToList())
                yield return SceneManager.UnloadSceneAsync(scene);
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

        // As a player would: accept the start decks, then deal the starting hand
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

        private static bool IsHosting => CgsNetManager.Instance != null && CgsNetManager.Instance.IsHost;

        private static bool HasDealtHand => PlayController.Instance != null && PlayController.Instance.Drawer.HasCards;

        // Dealing happens as a prompt is answered, so whenDealt runs in that same frame, before hosting could start
        private static IEnumerator DealStartingHand(Action whenDealt)
        {
            for (var frame = 0; frame < TimeoutFrames; frame++)
            {
                AnswerStartPrompts();
                if (HasDealtHand)
                {
                    whenDealt();
                    yield break;
                }

                yield return null;
            }

            Assert.Fail("The starting hand was not dealt");
        }

        [UnityTest]
        public IEnumerator TheFirstCardIsDealtBeforeHostingStarts()
        {
            yield return OpenSoloTable();

            var wasOnlineAtFirstCard = true;
            yield return DealStartingHand(() => wasOnlineAtFirstCard = CgsNetManager.Instance.IsOnline);
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsFalse(wasOnlineAtFirstCard, "The starting hand is dealt before hosting starts");
            Assert.IsTrue(IsHosting, "The solo table is hosted once it is set up, so others can still join");
        }

        [UnityTest]
        public IEnumerator HostingKeepsWhatIsAlreadyOnTheTableForPlayersWhoJoin()
        {
            yield return OpenSoloTable();
            // An open dialog keeps hosting waiting while the solo player uses the table
            yield return DealStartingHand(() => CardGameManager.Instance.Messenger.Show("Keeping the table busy"));
            for (var frame = 0; frame < 3; frame++)
                yield return null;

            var controller = PlayController.Instance;
            Assert.IsFalse(CgsNetManager.Instance.IsOnline, "Hosting waits while a dialog is open");
            var deck = controller.CurrentDeckStack;
            Assert.IsNotNull(deck, "The start deck is on the table");
            deck.IsTopFaceup = true;
            deck.Position += Vector2.right * 120;
            controller.CreateDefaultDie();
            var die = controller.PlayAreaCardZone.GetComponentInChildren<Die>();
            // A new die rolls for a moment first
            yield return new WaitForSeconds(1.5f);
            Assert.IsFalse(CgsNetManager.Instance.IsOnline, "Hosting still waits while the dialog is open");
            die.Value = 4;
            die.Position = new Vector2(-200, 50);
            controller.CreateDefaultCounter();
            var counter = controller.PlayAreaCardZone.GetComponentInChildren<Counter>();
            counter.Value = 7;
            counter.Position = new Vector2(200, -50);
            controller.AddCard(deck.Cards[0], true);
            var card = controller.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Single(cardModel => cardModel.transform.parent == controller.PlayAreaCardZone.transform);
            card.Position = new Vector2(-50, -150);
            card.Rotation = Quaternion.Euler(0, 0, 90);
            controller.Scoreboard.ChangePoints("12");
            var hand = controller.Drawer.GetLocalHandCardIds()[0].ToList();
            Assert.IsNotEmpty(hand, "The starting hand was dealt");

            var table = Snapshot(controller);
            CardGameManager.Instance.Messenger.OkClose();
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
                yield return null;
            Assert.IsTrue(IsHosting, "Hosting starts once the table is idle");

            var player = CgsNetManager.Instance.LocalPlayer;
            Assert.IsTrue(table.Keys.All(playable => playable.IsSpawned), "Every table object is spawned");
            AssertSameTable(table, playable => playable, "on the host");
            Assert.AreEqual(deck.MyNetworkObject, player.CurrentDeck, "The start deck is still the current deck");
            CollectionAssert.AreEqual(hand, player.HandCards[0].Select(unityCard => unityCard.Id),
                "The host keeps the dealt hand");
            Assert.AreEqual(12, player.Points, "The host keeps the points");

            yield return JoinAsAnotherPlayer();
            var replicas = _client.SpawnManager.SpawnedObjects;
            for (var frame = 0; frame < TimeoutFrames &&
                                !table.Keys.All(playable => replicas.ContainsKey(playable.NetworkObjectId)); frame++)
                yield return null;
            AssertSameTable(table, playable => replicas.TryGetValue(playable.NetworkObjectId, out var replica)
                ? replica.GetComponent<CgsNetPlayable>()
                : null, "for a player who joins");
            Assert.AreEqual(table.Keys.OfType<CardModel>().Count(),
                replicas.Values.Count(replica => replica.GetComponent<CardModel>() != null),
                "A player who joins gets the cards on the table, but not the cards in the host's hand");
        }

        [UnityTest]
        public IEnumerator ACardDraggedFromTheHandAfterHostingLandsOnTheTable()
        {
            yield return OpenSoloTable();
            yield return DealStartingHand(() => { });
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsTrue(IsHosting, "The solo table is hosted");
            for (var frame = 0; frame < 10; frame++)
                yield return null;

            var controller = PlayController.Instance;
            var handCard = controller.Drawer.GetComponentsInChildren<CardModel>().First();
            var cardId = handCard.Id;
            Assert.IsNotEmpty(cardId, "The hand card keeps its card");
            Assert.IsFalse(controller.Drawer.GetComponentsInChildren<CardModel>().Any(cardModel => cardModel.IsSpawned),
                "Cards in the hand are not shared when hosting starts");

            var player = CgsNetManager.Instance.LocalPlayer;
            var handCount = player.HandCards[0].Count;

            // As a drag that ends over the table does (CardModel.FinishMovingToPlaceHolder): the card moves to the table,
            // the hand removes it, and the table adds it
            var handZone = handCard.ParentCardZone;
            handCard.transform.SetParent(controller.PlayAreaCardZone.transform, false);
            handZone.OnRemove(handCard);
            controller.PlayAreaCardZone.OnAdd(handCard);
            for (var frame = 0; frame < 120; frame++)
                yield return null;

            var placed = controller.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Where(cardModel => cardModel.transform.parent == controller.PlayAreaCardZone.transform).ToList();
            Assert.AreEqual(1, placed.Count(cardModel => cardModel.Id == cardId && cardModel.IsSpawned),
                "The card lands on the hosted table once");
            Assert.AreEqual(handCount - 1, player.HandCards[0].Count, "The hand no longer has the card");
            Assert.AreEqual(handCount - 1, controller.Drawer.GetComponentsInChildren<CardModel>().Length,
                "The drawer no longer shows the card");
        }

        [UnityTest]
        public IEnumerator OtherPlayersSeeThePlaceHolderOfADraggedCard()
        {
            yield return OpenSoloTable();
            yield return DealStartingHand(() => { });
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsTrue(IsHosting, "The solo table is hosted");
            yield return JoinAsAnotherPlayer();

            var controller = PlayController.Instance;
            var handCard = controller.Drawer.GetComponentsInChildren<CardModel>().First();
            handCard.PlaceHolderCardZone = handCard.ParentCardZone;
            yield return new WaitForSeconds(0.5f);
            Assert.IsNull(FindRemotePlaceHolder(), "A placeholder in the hand stays private");

            // The joined player runs in this process, so the replica of the host's player shows on this play area
            handCard.PlaceHolderCardZone = controller.PlayAreaCardZone;
            handCard.PlaceHolder.localPosition = new Vector2(120, -80);
            for (var frame = 0; frame < TimeoutFrames && FindRemotePlaceHolder() == null; frame++)
                yield return null;
            var remote = FindRemotePlaceHolder();
            Assert.IsNotNull(remote, "The other player sees the placeholder");
            AssertSameArt(handCard.PlaceHolder, remote);

            handCard.PlaceHolder.localPosition = new Vector2(-300, 200);
            yield return WaitUntil(() =>
                Vector2.Distance(handCard.PlaceHolder.position, remote.transform.position) < 1f);
            AssertSameArt(handCard.PlaceHolder, remote);

            Assert.AreEqual(handCard.Id, SharedState().ArtId.ToString());
            handCard.IsFacedown = true;
            yield return WaitUntil(() => SharedState().IsFacedown);
            AssertSameArt(handCard.PlaceHolder, remote);
            Assert.IsEmpty(SharedState().ArtId.ToString(), "The other player is not told which card is facedown");

            // Loading the host's game can replace the card back after the placeholder already shows
            var game = CardGameManager.Current;
            var backField = typeof(UnityCardGame).GetField("_cardBackImageSprite",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var previousBack = backField.GetValue(game);
            var texture = new Texture2D(2, 3);
            var loadedBack = Sprite.Create(texture, new Rect(0, 0, 2, 3), Vector2.zero);
            try
            {
                backField.SetValue(game, loadedBack);
                yield return WaitUntil(() => remote.GetComponentInChildren<Image>().sprite == loadedBack);
            }
            finally
            {
                backField.SetValue(game, previousBack);
                Object.Destroy(loadedBack);
                Object.Destroy(texture);
            }

            // A row turns the card facedown when it captures the card by its center, even though the pointer, and so
            // the placeholder, is still on the open table
            handCard.IsFacedown = false;
            yield return WaitUntil(() => !SharedState().IsFacedown);
            controller.CreateZone(new GamePlayZoneParams
            {
                Type = nameof(GamePlayZoneType.Horizontal), Name = "Row", Position = new Vector2(0, 250),
                Rotation = Quaternion.identity, Size = new Vector2(600, 400), Face = nameof(FacePreference.Down),
                Action = string.Empty, DefaultCardRotation = 90
            });
            var row = controller.AllCardZones.First(zone => zone.Type == CardZoneType.Horizontal);
            // The row adds its count label when it starts
            yield return null;
            var rowChildCount = row.transform.childCount;
            handCard.PlaceHolder.position = row.transform.position + new Vector3(20, 0);
            yield return WaitUntil(() => SharedState().IsFacedown);
            Assert.AreSame(controller.PlayAreaCardZone, handCard.PlaceHolderCardZone);
            Assert.AreEqual(rowChildCount, row.transform.childCount,
                "The row's synced order must not be disturbed by a preview");
            Assert.IsEmpty(SharedState().ArtId.ToString(), "The row keeps the card secret before it is dropped");
            yield return WaitUntil(() => Vector2.Distance(row.transform.position,
                handCard.PlaceHolder.GetComponentInChildren<Image>().transform.position) < 1f);
            yield return WaitUntil(() =>
                Vector2.Distance(row.transform.position, remote.transform.position) < 1f);
            AssertSameArt(handCard.PlaceHolder, remote);
            Assert.Less(Quaternion.Angle(row.transform.rotation * Quaternion.Euler(0, 0, 90),
                remote.transform.rotation), 1f, "The placeholder is turned as the row will turn the card");

            handCard.PlaceHolder.localPosition = new Vector2(-600, -300);
            yield return WaitUntil(() => !SharedState().IsFacedown);

            // Loading the host's game resets the joining player's play area
            Object.DestroyImmediate(remote.gameObject);
            yield return WaitUntil(() => FindRemotePlaceHolder() != null);
            remote = FindRemotePlaceHolder();
            AssertSameArt(handCard.PlaceHolder, remote);

            // As when stacking the card, which destroys it without clearing its placeholder first
            Object.Destroy(handCard.gameObject);
            yield return WaitUntil(() => remote == null);
            Assert.IsNull(FindRemotePlaceHolder(), "The placeholder goes away for the other player too");
        }

        [UnityTest]
        public IEnumerator JoiningPlayersSeeAStationaryPlaceHolderOnceItsCardLoads()
        {
            yield return OpenSoloTable();
            yield return DealStartingHand(() => { });
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsTrue(IsHosting, "The solo table is hosted");
            const string cardId = "placeholder_late_card";
            var source = new GameObject("Shared placeholder").AddComponent<CardPlaceHolder>();
            CgsNetManager.Instance.LocalPlayer.SharePlaceHolder(source,
                new CardPlaceHolderState { IsVisible = true, ArtId = cardId, Position = new Vector2(120, -80) });
            yield return JoinAsAnotherPlayer();
            yield return WaitUntil(() => SharedState().IsVisible);
            yield return null;
            Assert.IsNull(FindRemotePlaceHolder(), "The card has not loaded yet");

            var game = CardGameManager.Current;
            game.Add(new UnityCard(game, cardId, "Late card", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false), false);
            yield return WaitUntil(() => FindRemotePlaceHolder() != null);
            Assert.Less(Vector2.Distance(new Vector2(120, -80), FindRemotePlaceHolder().transform.localPosition), 1f);

            Object.Destroy(source.gameObject);
            yield return WaitUntil(() => FindRemotePlaceHolder() == null);
        }

        [UnityTest]
        public IEnumerator PlaceHoldersShowTheStackThatACardWillJoin()
        {
            yield return OpenSoloTable();
            // An open dialog keeps hosting waiting, so that dropped cards stay the same objects
            yield return DealStartingHand(() => CardGameManager.Instance.Messenger.Show("Keeping the table busy"));
            var controller = PlayController.Instance;
            var table = controller.PlayAreaCardZone;
            var cell = CardGameManager.PixelsPerInch;
            typeof(UnityCardGame).GetProperty(nameof(UnityCardGame.PlayMatGridCellSize))
                .SetValue(CardGameManager.Current, new Float2(1, 1));
            var autoStackCards = PlaySettings.AutoStackCards;
            PlaySettings.AutoStackCards = true;
            try
            {
                var deck = controller.CurrentDeckStack;
                var target = controller.CreateCardModel(table.gameObject, deck.Cards[0].Id,
                    new Vector2(3 * cell, -2 * cell), Quaternion.Euler(0, 0, 90), false, false);
                yield return null;
                target.Position = new Vector2(3 * cell, -2 * cell);
                target.Rotation = Quaternion.Euler(0, 0, 90);
                var dragged = controller.CreateCardModel(table.gameObject, deck.Cards[1].Id, Vector2.zero,
                    Quaternion.identity, false, false);
                dragged.PlaceHolderCardZone = table;
                var art = dragged.PlaceHolder.GetComponentInChildren<Image>();

                // Held by a corner, so the pointer is over the target while the card's center is not
                dragged.PlaceHolder.localPosition = new Vector2(1.6f * cell, -0.7f * cell);
                yield return null;
                Assert.Greater(Vector2.Distance(target.transform.position, art.transform.position), 1f);
                dragged.DropTarget = target.GetComponent<CardDropArea>();
                yield return null;
                AssertSamePose(target.transform, art.transform);
                target.Rotation = Quaternion.Euler(0, 0, 180);
                yield return null;
                Assert.Less(Quaternion.Angle(table.transform.rotation * Quaternion.Euler(0, 0, 180),
                    art.transform.rotation), 1f, "The preview is turned as the target will be, not as it is turning");
                yield return WaitUntil(() => Quaternion.Angle(target.transform.localRotation, target.Rotation) < 0.1f);

                // Two cards make a new stack, which merges into a stack that it overlaps
                var deckPosition = deck.Position;
                deck.Position = target.Position + new Vector2(0.5f * cell, 0);
                yield return null;
                Assert.Less(Vector2.Distance(controller.PlayAreaCardZone.transform.TransformPoint(deck.Position),
                    art.transform.position), 1f, "The preview is where the stack will be, not where it is moving");
                // Pieces take a moment to move to their new position
                yield return new WaitForSeconds(0.3f);
                AssertSamePose(deck.transform, art.transform);
                deck.Position = deckPosition;
                dragged.DropTarget = deck.GetComponent<CardDropArea>();
                yield return new WaitForSeconds(0.3f);
                AssertSamePose(deck.transform, art.transform);
                Assert.AreNotEqual(deck.IsTopFaceup, art.sprite == CardGameManager.Current.CardBackImageSprite,
                    "The card is not shown when it goes to a facedown stack");

                // Stacks with a card in the same grid cell, even though the pointer is over neither
                dragged.DropTarget = null;
                dragged.PlaceHolder.localPosition = new Vector2(3.3f * cell, -2.3f * cell);
                yield return null;
                AssertSamePose(target.transform, art.transform);
                PlaySettings.AutoStackCards = false;
                yield return null;
                Assert.Less(Quaternion.Angle(dragged.transform.rotation, art.transform.rotation), 1f,
                    "Cards only stack with each other when that is turned on");

                PlaySettings.AutoStackCards = true;
                var landing = table.transform.InverseTransformPoint(target.transform.position);
                dragged.transform.position = dragged.PlaceHolder.position;
                dragged.PlaceHolderCardZone = null;
                table.OnAdd(dragged);
                yield return WaitUntil(() => dragged == null && target == null);
                Assert.IsTrue(controller.AllCardStacks.Any(stack => stack != deck &&
                    Vector2.Distance(stack.transform.localPosition, landing) < 1f), "The cards stack at the preview");
            }
            finally
            {
                PlaySettings.AutoStackCards = autoStackCards;
            }
        }

        private static void AssertSamePose(Transform expected, Transform actual)
        {
            Assert.Less(Vector2.Distance(expected.position, actual.position), 1f);
            Assert.Less(Quaternion.Angle(expected.rotation, actual.rotation), 1f);
        }

        [UnityTest]
        public IEnumerator RowPlaceHoldersMatchWhereCardsLand()
        {
            yield return OpenSoloTable();
            // An open dialog keeps hosting waiting, so that dropped cards stay the same objects
            yield return DealStartingHand(() => CardGameManager.Instance.Messenger.Show("Keeping the table busy"));
            var controller = PlayController.Instance;
            var game = CardGameManager.Current;
            typeof(UnityCardGame).GetProperty(nameof(UnityCardGame.PlayMatGridCellSize))
                .SetValue(game, new Float2(1, 1));
            var cell = CardGameManager.PixelsPerInch;
            var row = (CardZone)controller.CreateZone(new GamePlayZoneParams
            {
                Type = nameof(GamePlayZoneType.Horizontal), Name = "Row", Position = new Vector2(0, 6.5f * cell),
                Rotation = Quaternion.identity, Size = new Vector2(8 * cell, 3.5f * cell),
                Face = nameof(FacePreference.Down), Action = string.Empty
            });
            yield return null;
            var deck = controller.CurrentDeckStack;

            // The center is just below the row, but it snaps to the grid inside of the row
            var below = new Vector2(0, 4.6f * cell);
            var world = controller.PlayAreaCardZone.transform.TransformPoint(below);
            Assert.IsNull(controller.FindCardZoneAt(world), "The card is held outside of the row");
            var card = controller.CreateCardModel(controller.PlayAreaCardZone.gameObject, deck.Cards[0].Id, below,
                Quaternion.identity, false, false);
            card.PlaceHolderCardZone = controller.PlayAreaCardZone;
            card.PlaceHolder.position = world;
            card.PlaceHolder.SendMessage("LateUpdate");
            var preview = (Vector2)card.PlaceHolder.GetComponentInChildren<Image>().transform.position;
            var expected = row.CalculateLandingPosition(((RectTransform)card.transform).sizeDelta, world);
            Assert.Less(Vector2.Distance(expected, preview), 1f, "The preview is in the row");
            card.PlaceHolderCardZone = null;
            controller.PlayAreaCardZone.OnAdd(card);
            yield return WaitUntil(() => card.transform.parent == row.transform);
            Assert.IsTrue(card.IsFacedown, "The row took the card");

            // A card held still over the row changes slots when the table moves under it
            var second = controller.CreateCardModel(row.gameObject, deck.Cards[1].Id, Vector2.zero,
                Quaternion.identity, false, false);
            yield return null;
            yield return null;
            var handCard = controller.Drawer.GetComponentsInChildren<CardModel>().First();
            var eventData = new PointerEventData(EventSystem.current) { pointerId = 0, position = second.transform.position };
            var held = CardModel.CreateDrag(eventData, handCard.gameObject, second.transform, handCard.Value, false,
                false, row);
            held.OnDrag(eventData);
            typeof(CgsNetPlayable).GetField("_stalePointerTime", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(held, float.MinValue);
            var playArea = controller.PlayAreaCardZone.transform;
            playArea.position += new Vector3(3000, 0);
            yield return WaitUntil(() => held.PlaceHolder.GetSiblingIndex() == 0);
            playArea.position -= new Vector3(6000, 0);
            yield return WaitUntil(() => held.PlaceHolder.GetSiblingIndex() >= 2);
            playArea.position += new Vector3(3000, 0);

            // Straight from the row to a stack, as the event system reports it: the play area contains both, so it gets
            // no new pointer enter
            deck.transform.position = row.transform.position + new Vector3(0, -2000);
            eventData.position = deck.transform.position;
            eventData.hovered.Add(controller.PlayAreaCardZone.gameObject);
            row.OnPointerExit(eventData);
            Assert.IsNull(held.PlaceHolder);
            deck.GetComponent<CardDropArea>().OnPointerEnter(eventData);
            held.OnDrag(eventData);
            Assert.AreSame(controller.PlayAreaCardZone, held.PlaceHolderCardZone);
            held.PlaceHolder.SendMessage("LateUpdate");
            AssertSamePose(deck.transform, held.PlaceHolder.GetComponentInChildren<Image>().transform);
            Object.Destroy(held.gameObject);
        }

        private static IEnumerator WaitUntil(Func<bool> condition)
        {
            for (var frame = 0; frame < TimeoutFrames && !condition(); frame++)
                yield return null;
            Assert.IsTrue(condition(), "The expected state was reached in time");
        }

        // What the joined player received about the host's placeholder
        private CardPlaceHolderState SharedState()
        {
            var player = _client.SpawnManager.SpawnedObjects.Values
                .Select(networkObject => networkObject.GetComponent<CgsNetPlayer>())
                .Single(netPlayer => netPlayer != null);
            return ((NetworkVariable<CardPlaceHolderState>)typeof(CgsNetPlayer)
                .GetField("_placeHolder", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player)).Value;
        }

        [UnityTest]
        public IEnumerator OtherPlayersSeeThePlaceHolderUntilATableCardIsDropped()
        {
            yield return OpenSoloTable();
            yield return DealStartingHand(() => { });
            for (var frame = 0; frame < TimeoutFrames && !IsHosting; frame++)
            {
                AnswerStartPrompts();
                yield return null;
            }

            Assert.IsTrue(IsHosting, "The solo table is hosted");
            yield return JoinAsAnotherPlayer();

            var controller = PlayController.Instance;
            var cardId = controller.CurrentDeckStack.Cards[0].Id;
            CgsNetManager.Instance.LocalPlayer.RequestNewCard(cardId, new Vector2(-100, 150), Quaternion.identity, false,
                false);
            yield return WaitUntil(() => TableCards(controller).Any(cardModel => cardModel.Id == cardId));
            // The card gets its table behaviors when it starts, the frame after it spawns
            yield return null;
            var tableCard = TableCards(controller).Single(cardModel => cardModel.Id == cardId);

            var eventData = new PointerEventData(EventSystem.current)
            {
                pointerId = 0, position = tableCard.transform.position
            };
            tableCard.OnPointerDown(eventData);
            tableCard.OnBeginDrag(eventData);
            var dragged = CardModel.GetPointerDrag(eventData);
            Assert.AreNotSame(tableCard, dragged, "The dragged card replaces the table card");
            eventData.position += new Vector2(80, 40);
            dragged.OnDrag(eventData);
            // No real pointer is pressed, so keep the table from ending this drag as stale while the test holds the card
            typeof(CgsNetPlayable).GetField("_stalePointerTime", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(dragged, float.MinValue);
            yield return WaitUntil(() => FindRemotePlaceHolder() != null);
            var remote = FindRemotePlaceHolder();
            Assert.AreEqual(2, Object.FindObjectsByType<CardPlaceHolder>().Length,
                "Each player has one placeholder for the card");

            // Zooming the table under a card that is held still changes where on the table it will land
            var playArea = controller.PlayAreaCardZone.transform;
            playArea.localScale *= 1.1f;
            playArea.position += new Vector3(30, 20);
            yield return null;
            Assert.Less(Vector2.Distance(dragged.transform.position, dragged.PlaceHolder.position), 5f,
                "The placeholder stays under the card that is held still");
            yield return WaitUntil(() => Vector2.Distance(remote.transform.position,
                dragged.PlaceHolder.GetComponentInChildren<Image>().transform.position) < 1f);
            AssertSameArt(dragged.PlaceHolder, remote);

            dragged.OnEndDrag(eventData);
            // The placeholder is gone by the next frame, so show the final landing spot now. The table can still move,
            // so compare positions on the table itself.
            dragged.PlaceHolder.SendMessage("LateUpdate");
            var landing = playArea.InverseTransformPoint(
                dragged.PlaceHolder.GetComponentInChildren<Image>().transform.position);
            yield return WaitUntil(() => remote == null &&
                                         TableCards(controller).Count(cardModel => cardModel.Id == cardId) == 1);
            Assert.IsEmpty(Object.FindObjectsByType<CardPlaceHolder>(), "No placeholder is left after the drop");
            var dropped = TableCards(controller).Single(cardModel => cardModel.Id == cardId);
            Assert.Less(Vector2.Distance(landing, dropped.transform.localPosition), 1f,
                "The card lands where the placeholder was");
        }

        // The joined player's copies of the cards are on the same play area
        private static IEnumerable<CardModel> TableCards(PlayController controller) =>
            controller.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Where(cardModel => cardModel.transform.parent == controller.PlayAreaCardZone.transform &&
                                    cardModel.NetworkManager == CgsNetManager.Instance);

        private static CardPlaceHolder FindRemotePlaceHolder() =>
            Object.FindObjectsByType<CardPlaceHolder>()
                .FirstOrDefault(placeHolder => placeHolder.name.StartsWith("Remote"));

        private static void AssertSameArt(RectTransform local, CardPlaceHolder remote)
        {
            var localArt = local.GetComponentInChildren<Image>();
            var remoteArt = remote.GetComponentInChildren<Image>();
            Assert.Less(Vector2.Distance(localArt.transform.position, remoteArt.transform.position), 1f);
            Assert.Less(Quaternion.Angle(localArt.transform.rotation, remoteArt.transform.rotation), 1f);
            Assert.AreSame(localArt.sprite, remoteArt.sprite);
            Assert.AreEqual(CardPlaceHolder.Opacity, remoteArt.color.a);
        }

        private static Dictionary<CgsNetPlayable, (string Description, Vector2 Position)> Snapshot(
            PlayController controller) =>
            controller.PlayAreaCardZone.GetComponentsInChildren<CgsNetPlayable>()
                .Where(playable => playable != controller.PlayAreaCardZone)
                .ToDictionary(playable => playable, playable => (Describe(playable), playable.Position));

        // Positions are compared separately, with a tolerance: synchronizing them can change their last digits, and
        // rounding them to whole units here could flip at a half unit.
        private static string Describe(CgsNetPlayable playable)
        {
            var pose = $"{playable.GetType().Name} turned {playable.Rotation.eulerAngles.z:F0}";
            return playable switch
            {
                CardStack stack => $"{pose} named {stack.Name}, faceup {stack.IsTopFaceup}: " +
                                   string.Join(",", stack.Cards.Select(unityCard => unityCard.Id)),
                CardModel cardModel => $"{pose} card {cardModel.Id}, facedown {cardModel.IsFacedown}, " +
                                       $"shared {cardModel.IsCardShared}",
                Die die => $"{pose} showing {die.Value} of {die.Max}",
                Counter counter => $"{pose} counting {counter.Value}",
                CardZone zone => $"{pose} zone {zone.Name} of type {zone.Type}",
                _ => pose
            };
        }

        private static void AssertSameTable(Dictionary<CgsNetPlayable, (string Description, Vector2 Position)> table,
            Func<CgsNetPlayable, CgsNetPlayable> find, string where)
        {
            foreach (var (playable, (description, position)) in table)
            {
                var found = find(playable);
                Assert.IsNotNull(found, $"{description} is missing {where}");
                Assert.AreEqual(description, Describe(found), $"The table changed {where}");
                // Synchronized positions can lose precision: half floats step by 1 unit between 1024 and 2048
                Assert.LessOrEqual(Vector2.Distance(position, found.Position), 1f,
                    $"{description} moved {where} from {position} to {found.Position}");
            }
        }

        // A second NetworkManager in this process stands in for another device on the local network
        private IEnumerator JoinAsAnotherPlayer()
        {
            var host = CgsNetManager.Instance;
            // The other player's own table code would act on this process's shared play screen, so it gets no player
            host.NetworkConfig.PlayerPrefab = null;
            var node = new GameObject("Joining player");
            var transport = node.AddComponent<UnityTransport>();
            _client = node.AddComponent<NetworkManager>();
            _client.enabled = false;
            _client.NetworkConfig = new NetworkConfig();
            _client.NetworkConfig.FromBase64(host.NetworkConfig.ToBase64());
            _client.NetworkConfig.NetworkTransport = transport;
            foreach (var networkPrefab in host.NetworkConfig.Prefabs.Prefabs)
                _client.AddNetworkPrefab(networkPrefab.Prefab);
            var hostTransport = (UnityTransport)host.NetworkConfig.NetworkTransport;
            transport.SetConnectionData("127.0.0.1", hostTransport.ConnectionData.Port, "127.0.0.1");
            Assert.IsTrue(_client.StartClient(), "The other player starts joining");
            for (var frame = 0; frame < TimeoutFrames && !_client.IsConnectedClient; frame++)
                yield return null;
            Assert.IsTrue(_client.IsConnectedClient, "The other player joins the solo table");
        }
    }
}
#endif
