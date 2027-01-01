/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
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
    /// <summary>Opens a solo table as a player would, and acts on it as a pointer would.</summary>
    public abstract class SoloTableTests
    {
        private const string HasSeenWelcome = "HasSeenWelcome";
        private const string StartDecksMessageKey = "play.load.decks";
        protected const int TimeoutFrames = 1200;

        private Func<string> _launchDeepLink;
        private int _hasSeenWelcome;
        private string _defaultGame;
        private bool _isMenuLoaded;

        private readonly List<NetworkManager> _clients = new();

        /// <summary>The player who joined last.</summary>
        protected NetworkManager Client { get; private set; }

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
            foreach (var client in _clients.Where(client => client != null))
            {
                yield return Leave(client);
                Object.Destroy(client.gameObject);
            }

            _clients.Clear();
            Client = null;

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
            var empty = SceneManager.CreateScene("SoloTableTests " + Guid.NewGuid());
            SceneManager.SetActiveScene(empty);
            foreach (var scene in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                         .Where(scene => scene != empty).ToList())
                yield return SceneManager.UnloadSceneAsync(scene);
        }

        protected static IEnumerator Leave(NetworkManager client)
        {
            if (client.IsListening)
                client.Shutdown();
            // Shutting down takes a few frames, and needs the transport that is destroyed with the manager
            for (var frame = 0; frame < TimeoutFrames && (client.IsListening || client.ShutdownInProgress); frame++)
                yield return null;
        }

        protected static PointerEventData BeginDrag(CardModel cardModel, Vector2 grabOffset)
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

        protected static GameObject TopHit(PointerEventData eventData)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(eventData, hits);
            return hits.Select(result => result.gameObject).FirstOrDefault();
        }

        protected static IEnumerator DragTo(PointerEventData eventData, Vector2 position)
        {
            eventData.position = position;
            Hover(eventData, TopHit(eventData));
            // No real pointer is pressed, so keep the table from ending this drag as stale on a slow machine
            typeof(CgsNetPlayable).GetField("_stalePointerTime", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(CardModel.GetPointerDrag(eventData), float.MinValue);
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            yield return null;
        }

        protected static void Drop(PointerEventData eventData)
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

        protected static List<string> HandCardIds(PlayController controller, int handIndex) =>
            CgsNetManager.Instance.IsOnline
                ? CgsNetManager.Instance.LocalPlayer.HandCards[handIndex].Select(card => card.Id).ToList()
                : controller.Drawer.GetLocalHandCardIds()[handIndex].ToList();

        protected static IEnumerator PutCardOnTable(PlayController controller, Action<CardModel> onAdded)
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
        protected static IEnumerator WaitForLocalTable()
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

        protected static void AnswerStartPrompts()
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

        protected IEnumerator OpenSoloTable()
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
        protected static IEnumerator WaitForHostedTable()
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

        protected static List<CardModel> TableCards(PlayController controller) => controller.PlayAreaCardZone
            .GetComponentsInChildren<CardModel>()
            .Where(cardModel => cardModel.transform.parent == controller.PlayAreaCardZone.transform).ToList();

        // Sends the events that the input module sends for a mouse drag from the card to the target
        protected static IEnumerator DragAndDrop(CardModel cardModel, GameObject target)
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

        protected static GameObject TopHitOver(PointerEventData eventData, GameObject target)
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
        protected static void Hover(PointerEventData eventData, GameObject target)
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

        // A second NetworkManager in this process stands in for another device on the local network
        protected IEnumerator JoinAsAnotherPlayer(Action<NetworkManager> prepare = null)
        {
            var host = CgsNetManager.Instance;
            // The other player's own table code would act on this process's shared play screen, so it gets no player
            host.NetworkConfig.PlayerPrefab = null;
            var node = new GameObject("Joining player");
            var transport = node.AddComponent<UnityTransport>();
            Client = node.AddComponent<NetworkManager>();
            _clients.Add(Client);
            Client.enabled = false;
            Client.NetworkConfig = new NetworkConfig();
            Client.NetworkConfig.FromBase64(host.NetworkConfig.ToBase64());
            Client.NetworkConfig.NetworkTransport = transport;
            foreach (var networkPrefab in host.NetworkConfig.Prefabs.Prefabs)
                Client.AddNetworkPrefab(networkPrefab.Prefab);
            var hostTransport = (UnityTransport)host.NetworkConfig.NetworkTransport;
            transport.SetConnectionData("127.0.0.1", hostTransport.ConnectionData.Port, "127.0.0.1");
            prepare?.Invoke(Client);
            Assert.IsTrue(Client.StartClient(), "The other player starts joining");
            for (var frame = 0; frame < TimeoutFrames && !Client.IsConnectedClient; frame++)
                yield return null;
            Assert.IsTrue(Client.IsConnectedClient, "The other player joins the solo table");
        }
    }
}
#endif
