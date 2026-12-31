/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Cgs;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
using Cgs.UI.ScrollRects;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>What players can see about the rooms they can join, the others at the table, and the table.</summary>
    public class MultiplayerFeedbackTests
    {
        private const string HasSeenWelcome = "HasSeenWelcome";
        private const string DefaultZoom = "DefaultZoom";
        private const int TimeoutFrames = 1200;

        private Func<string> _launchDeepLink;
        private int _hasSeenWelcome;
        private string _defaultGame;
        private string _playerName;
        private float? _defaultZoom;
        private bool _isMenuLoaded;
        private NetworkManager _peer;

        [SetUp]
        public void SetUp()
        {
            _launchDeepLink = CardGameManager.LaunchDeepLink;
            _hasSeenWelcome = PlayerPrefs.GetInt(HasSeenWelcome, 0);
            _defaultGame = PlayerPrefs.GetString(CardGameManager.PlayerPrefsDefaultGame, string.Empty);
            _playerName = PlayerPrefs.GetString(Scoreboard.PlayerNamePlayerPrefs, string.Empty);
            _defaultZoom = PlayerPrefs.HasKey(DefaultZoom) ? PlayerPrefs.GetFloat(DefaultZoom) : null;
            PlayerPrefs.SetInt(HasSeenWelcome, 1);
            PlayerPrefs.SetString(CardGameManager.PlayerPrefsDefaultGame, Tags.StandardPlayingCardsDirectoryName);
            PlayerPrefs.DeleteKey(DefaultZoom);
            _isMenuLoaded = false;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_peer != null)
            {
                if (_peer.IsListening)
                    _peer.Shutdown();
                yield return null;
                Object.Destroy(_peer.gameObject);
                _peer = null;
            }

            CardGameManager.LaunchDeepLink = _launchDeepLink;
            PlayerPrefs.SetInt(HasSeenWelcome, _hasSeenWelcome);
            Restore(CardGameManager.PlayerPrefsDefaultGame, _defaultGame);
            Restore(Scoreboard.PlayerNamePlayerPrefs, _playerName);
            if (_defaultZoom.HasValue)
                PlayerPrefs.SetFloat(DefaultZoom, _defaultZoom.Value);
            else
                PlayerPrefs.DeleteKey(DefaultZoom);
            if (!_isMenuLoaded)
                yield break;

            if (CgsNetManager.Instance != null)
                CgsNetManager.Instance.Stop();
            var messenger = CardGameManager.Instance != null ? CardGameManager.Instance.Messenger : null;
            for (var i = 0; i < 10 && messenger != null && messenger.IsShowing; i++)
                messenger.OkClose();

            var empty = SceneManager.CreateScene("MultiplayerFeedbackTests " + Guid.NewGuid());
            SceneManager.SetActiveScene(empty);
            foreach (var scene in Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                         .Where(scene => scene != empty).ToList())
                yield return SceneManager.UnloadSceneAsync(scene);
        }

        private static void Restore(string key, string value)
        {
            if (string.IsNullOrEmpty(value))
                PlayerPrefs.DeleteKey(key);
            else
                PlayerPrefs.SetString(key, value);
        }

        [Test]
        public void ClosedLanRoomsAreDroppedButAMissedReplyIsNot()
        {
            var rooms = new LanRoomList();
            rooms.Found("192.168.1.5", new DiscoveryResponseData { ServerName = "Closed" });
            rooms.Found("192.168.1.6", new DiscoveryResponseData { ServerName = "Open" });

            for (var search = 0; search < LanRoomList.MaxMissedSearches; search++)
                Assert.IsEmpty(rooms.BeginSearch(), "A lost request or reply does not drop a room");
            rooms.Found("192.168.1.6", new DiscoveryResponseData { ServerName = "Open" });

            CollectionAssert.AreEqual(new[] { "192.168.1.5" }, rooms.BeginSearch());
            CollectionAssert.AreEqual(new[] { "192.168.1.6" }, rooms.Rooms.Keys);
        }

        [TestCase("Cards", "Ada", 2, 10, "Cards\nAda · 2 / 10")]
        [TestCase("Cards", "Unnamed Player", 2, 10, "Cards\n2 / 10")]
        [TestCase("Cards", "Ada", 12, RoomLabel.NoPlayerLimit, "Cards\nAda · 12 / ∞")]
        [TestCase("Cards", null, 0, 0, "Cards")]
        public void RoomsShowWhatIsKnownAboutThem(string game, string host, int count, int max, string expected)
        {
            Assert.AreEqual(expected, new DiscoveryResponseData
                { ServerName = game, HostName = host, PlayerCount = count, MaxPlayers = max }.ToString());
        }

        [Test]
        public void RoomDetailsCanBeReadFromNewAndOldHosts()
        {
            using var writer = new FastBufferWriter(1024, Allocator.Temp);
            writer.WriteNetworkSerializable(new DiscoveryResponseData
                { Port = 7777, ServerName = "Cards", HostName = "Ada", PlayerCount = 2, MaxPlayers = 10 });
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out DiscoveryResponseData current);
            Assert.AreEqual("Ada", current.HostName);
            Assert.AreEqual(2, current.PlayerCount);

            // As v1.175 and earlier write it
            using var oldWriter = new FastBufferWriter(1024, Allocator.Temp);
            oldWriter.WriteValueSafe((ushort)7777);
            oldWriter.WriteValueSafe("Cards");
            using var oldReader = new FastBufferReader(oldWriter, Allocator.Temp);
            oldReader.ReadNetworkSerializable(out DiscoveryResponseData old);
            Assert.AreEqual(7777, old.Port);
            Assert.AreEqual("Cards", old.ToString());

            // As v1.175 and earlier read it
            using var newReader = new FastBufferReader(writer, Allocator.Temp);
            newReader.ReadValueSafe(out ushort port);
            newReader.ReadValueSafe(out string serverName);
            Assert.AreEqual(7777, port);
            Assert.AreEqual("Cards", serverName);
        }

        [TestCase(0, 0.5f, 0)]
        [TestCase(0.25f, 0, 0.5f)]
        [TestCase(0.5f, 0.5f, 1)]
        [TestCase(0.75f, 1, 0.5f)]
        [TestCase(0.125f, 0, 0)]
        public void NameplatesFollowTheTableEdge(float turn, float x, float y)
        {
            var position = PlayerNameplates.GetEdgePosition(turn);
            Assert.AreEqual(x, position.x, 0.001f);
            Assert.AreEqual(y, position.y, 0.001f);
        }

        [UnityTest]
        public IEnumerator TheWholeTableIsInViewUntilThePlayerZooms()
        {
            yield return OpenHostedTable();
            var playArea = PlayController.Instance.PlayArea;
            Assert.IsTrue(playArea.IsFitted);
            AssertWholeTableIsInView();
            Assert.IsFalse(PlaySettings.HasSavedZoom, "Fitting the table is not the player's choice of zoom");

            playArea.ZoomEnabled = true;
            yield return null;
            Assert.IsFalse(PlaySettings.HasSavedZoom, "Neither is enabling zoom");
            playArea.CurrentZoom = 1;
            Assert.AreEqual(1, PlaySettings.DefaultZoom);
            PlayController.Instance.ResetPlayArea();
            Assert.AreEqual(1, playArea.CurrentZoom, "The player's zoom is kept");

            Object.FindAnyObjectByType<PlayMatRotationZoomController>().ResetZoom();
            AssertWholeTableIsInView();
            Assert.IsFalse(PlaySettings.HasSavedZoom);
        }

        [UnityTest]
        public IEnumerator TheWholeTableStaysInViewWhenRotated()
        {
            yield return OpenHostedTable();
            var controller = PlayController.Instance;
            var playArea = controller.PlayArea;
            var mat = (RectTransform)controller.PlayAreaCardZone.transform.GetChild(0);
            mat.sizeDelta = new Vector2(3600, 1200);
            playArea.FitSize = mat.sizeDelta;
            playArea.Fit();
            AssertWholeTableIsInView();

            var zoomController = Object.FindAnyObjectByType<PlayMatRotationZoomController>();
            zoomController.UpdateRotation(90);
            AssertWholeTableIsInView();
            zoomController.ResetRotation();
            AssertWholeTableIsInView();
            Assert.IsFalse(PlaySettings.HasSavedZoom);

            playArea.ZoomEnabled = true;
            playArea.CurrentZoom = 1;
            zoomController.UpdateRotation(90);
            Assert.AreEqual(1, playArea.CurrentZoom, "Rotating keeps the player's own zoom");
        }

        [UnityTest]
        public IEnumerator ShowingAFittedZoomOnTheSliderDoesNotSaveIt()
        {
            yield return OpenHostedTable();
            var playArea = PlayController.Instance.PlayArea;
            playArea.ZoomEnabled = true;
            foreach (var size in new[] { 40000, 1000, 40000 })
            {
                playArea.FitSize = Vector2.one * size;
                playArea.Fit();
                var fittedZoom = playArea.CurrentZoom;
                Assert.AreEqual(size > 1000, fittedZoom < RotateZoomableScrollRect.MinZoom);
                yield return null;
                yield return null;
                Assert.AreEqual(fittedZoom, playArea.CurrentZoom);
                Assert.IsTrue(playArea.IsFitted);
                Assert.IsFalse(PlaySettings.HasSavedZoom);
            }
        }

        [UnityTest]
        public IEnumerator RotatingKeepsAZoomBelowTheNewMinimum()
        {
            yield return OpenHostedTable();
            var playArea = PlayController.Instance.PlayArea;
            var viewport = playArea.viewport.rect.size;
            // Fits at 0.1 when turned, and at more than the usual minimum when not
            playArea.FitSize = new Vector2(viewport.y / 0.1f, viewport.y);
            playArea.CurrentRotation = 90;
            playArea.Fit();
            playArea.ZoomEnabled = true;
            playArea.CurrentZoom = 0.2f;
            playArea.FitSize = Vector2.one * (viewport.y / 0.3f);
            yield return null;
            yield return null;
            Assert.AreEqual(0.2f, playArea.CurrentZoom);
            Assert.AreEqual(0.2f, PlaySettings.DefaultZoom);
        }

        [TestCase(150, -700, 545, new[] { 150f, -545, 545 })]
        [TestCase(-100, 100, 200, new[] { -100f, 0, 100, 200, -200 })]
        [TestCase(-200, 150, 200, new[] { -200f, -50, 100, 200, -200 })]
        [TestCase(200, -150, 200, new[] { 200f, 50, -100, -200, 200 })]
        [TestCase(200, 150, 200, new[] { 200f, 50, -100, -200 })]
        [TestCase(0, 100, 0, new[] { 0f, 0 })]
        public void NewDecksAreTriedUpToTheEdges(float start, float step, float limit, float[] expected)
        {
            CollectionAssert.AreEqual(expected, PlayController.GetSteps(start, step, limit).ToArray());
        }

        [UnityTest]
        public IEnumerator NewDecksOnAFittedTableDoNotOverlap()
        {
            yield return OpenHostedTable();
            var controller = PlayController.Instance;
            // More than one column of the standard mat
            for (var i = 0; i < 12; i++)
            {
                var position = controller.NewPlayablePosition;
                Assert.IsNull(controller.FindOverlappingStack(position, Quaternion.identity), $"Deck {i}");
                var count = controller.AllCardStacks.Count();
                controller.CreateCardStack("Deck", CardGameManager.Current.Cards.Values.Take(2).ToList(), position,
                    Quaternion.identity, new CardStackCreationOptions());
                yield return null;
                Assert.AreEqual(count + 1, controller.AllCardStacks.Count());
            }
        }

        private static void AssertWholeTableIsInView()
        {
            Canvas.ForceUpdateCanvases();
            var controller = PlayController.Instance;
            var viewport = controller.PlayArea.viewport;
            var corners = new Vector3[4];
            ((RectTransform)controller.PlayAreaCardZone.transform.GetChild(0)).GetWorldCorners(corners);
            var visible = viewport.rect;
            foreach (var corner in corners.Select(corner => viewport.InverseTransformPoint(corner)))
            {
                Assert.That(corner.x, Is.InRange(visible.xMin - 1, visible.xMax + 1));
                Assert.That(corner.y, Is.InRange(visible.yMin - 1, visible.yMax + 1));
            }

            // The closed drawer covers the bottom of the screen
            var matBottom = corners.Min(corner => corner.y);
            foreach (Transform child in controller.Drawer.transform)
            {
                if (child.name != "Tabs" && child.name != "CardDrawer Handle")
                    continue;
                ((RectTransform)child).GetWorldCorners(corners);
                Assert.Less(corners[1].y, matBottom, child.name);
            }
        }

        [UnityTest]
        public IEnumerator PlayersSeeWhoIsAtTheTableAndWhoLeaves()
        {
            PlayerPrefs.SetString(Scoreboard.PlayerNamePlayerPrefs, "Ada");
            yield return OpenHostedTable();
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.IsEmpty(GetNameplateTexts(), "Someone playing alone needs no nameplates");

            yield return JoinAsGrace();
            yield return new WaitForSecondsRealtime(0.5f);
            var plates = GetNameplateTexts();
            Assert.AreEqual(2, plates.Length);
            StringAssert.StartsWith("Ada", plates[0]);
            StringAssert.StartsWith("Grace", plates[1]);

            _peer.Shutdown();
            yield return WaitUntil(() => FindNotice() != null);
            Assert.IsNotNull(FindNotice(), "The others are told that a player left");
            StringAssert.Contains("Grace", FindNotice().text);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.IsEmpty(GetNameplateTexts());
            Assert.IsFalse(CardGameManager.Instance.Messenger.IsShowing, "The game goes on without interruption");
        }

        [UnityTest]
        public IEnumerator PlayersReturnToTheMainMenuAfterTheHostLeaves()
        {
            yield return OpenHostedTable();
            var manager = CgsNetManager.Instance;
            manager.Stop();
            yield return WaitUntil(() => !manager.IsListening && !manager.ShutdownInProgress);
            Assert.IsFalse(CardGameManager.Instance.Messenger.IsShowing, "Leaving one's own game shows no message");

            var transport = CreatePeer();
            ushort port;
            using (var reservation = new UdpClient(0))
                port = (ushort)((IPEndPoint)reservation.Client.LocalEndPoint).Port;
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            Assert.IsTrue(_peer.StartHost());
            Assert.IsTrue(manager.StartJoin("127.0.0.1", port));
            yield return WaitUntil(() => manager.IsConnectedClient);
            Assert.IsTrue(manager.IsConnectedClient);

            manager.Stop();
            yield return WaitUntil(() => !manager.IsListening && !manager.ShutdownInProgress);
            yield return null;
            Assert.IsFalse(CardGameManager.Instance.Messenger.IsShowing, "Leaving someone's game shows no message");
            Assert.IsTrue(manager.StartJoin("127.0.0.1", port));
            yield return WaitUntil(() => manager.IsConnectedClient);
            Assert.IsTrue(manager.IsConnectedClient);

            _peer.Shutdown();
            var messenger = CardGameManager.Instance.Messenger;
            yield return WaitUntil(() => messenger.IsShowing);
            Assert.AreEqual("network.host.left", messenger.CurrentMessageKey);
            messenger.OkClose();
            yield return WaitUntil(() => Object.FindAnyObjectByType<MainMenu>() != null);
            Assert.IsNotNull(Object.FindAnyObjectByType<MainMenu>());
        }

        [UnityTest]
        public IEnumerator TheNameEnteredInTheLobbyIsUsed()
        {
            PlayerPrefs.DeleteKey(Scoreboard.PlayerNamePlayerPrefs);
            yield return OpenHostedTable();
            var lobby = PlayController.Instance.Lobby;
            lobby.Show();
            yield return null;
            var field = lobby.GetComponentsInChildren<InputField>()
                .Single(input => input.name == "Player Name InputField");
            Assert.IsEmpty(field.text, "The placeholder asks for a name instead of showing the default one");

            field.text = "Ada";
            Assert.AreEqual("Ada", Scoreboard.SavedPlayerName);
            Assert.AreEqual("Ada", PlayController.Instance.Scoreboard.NameInputField.text);
            field.text = " ";
            Assert.AreEqual(Scoreboard.DefaultPlayerName, Scoreboard.SavedPlayerName);
        }

        private static string[] GetNameplateTexts() => PlayController.Instance.PlayerNameplates.transform.Find("Plates")
            .Cast<Transform>().Where(plate => plate.gameObject.activeSelf)
            .Select(plate => plate.GetComponentInChildren<Text>().text).ToArray();

        private static Text FindNotice() =>
            PlayController.Instance.PlayerNameplates.transform.Find("Notice").GetComponentInChildren<Text>();

        private static IEnumerator WaitUntil(Func<bool> condition)
        {
            for (var frame = 0; frame < TimeoutFrames && !condition(); frame++)
                yield return null;
        }

        private IEnumerator OpenHostedTable()
        {
            foreach (var manager in Object.FindObjectsByType<CardGameManager>())
                Object.Destroy(manager.gameObject);
            yield return null;
            CardGameManager.LaunchDeepLink = () => null;
            _isMenuLoaded = true;
            yield return SceneManager.LoadSceneAsync(Tags.MainMenuSceneIndex);
            var mainMenu = Object.FindObjectsByType<MainMenu>().Single();
            yield return WaitUntil(() => !mainMenu.IsWaitingForLanguage);

            CardGameManager.Instance.IsSearchingForServer = false;
            yield return SceneManager.LoadSceneAsync(Tags.PlayModeSceneIndex);
            yield return WaitUntil(() =>
            {
                var dealer = Object.FindObjectsByType<HandDealer>()
                    .FirstOrDefault(handDealer => handDealer.gameObject.activeInHierarchy);
                if (dealer != null)
                    dealer.Confirm();
                else if (CardGameManager.Instance.Messenger.IsShowing)
                    CardGameManager.Instance.Messenger.ChooseNo();
                return CgsNetManager.Instance.IsHost;
            });
            Assert.IsTrue(CgsNetManager.Instance.IsHost);
        }

        // A second NetworkManager in this process stands in for another device on the local network
        private UnityTransport CreatePeer()
        {
            var node = new GameObject("Other player");
            var transport = node.AddComponent<UnityTransport>();
            _peer = node.AddComponent<NetworkManager>();
            _peer.enabled = false;
            _peer.NetworkConfig = new NetworkConfig();
            _peer.NetworkConfig.FromBase64(CgsNetManager.Instance.NetworkConfig.ToBase64());
            _peer.NetworkConfig.NetworkTransport = transport;
            foreach (var networkPrefab in CgsNetManager.Instance.NetworkConfig.Prefabs.Prefabs)
                _peer.AddNetworkPrefab(networkPrefab.Prefab);
            return transport;
        }

        private IEnumerator JoinAsGrace()
        {
            var host = CgsNetManager.Instance;
            var playerPrefab = host.NetworkConfig.PlayerPrefab;
            // The other player's own table code would act on this process's shared play screen, so only the host
            // gets their player object
            host.NetworkConfig.PlayerPrefab = null;
            var transport = CreatePeer();
            transport.SetConnectionData("127.0.0.1", host.Transport.ConnectionData.Port, "127.0.0.1");
            Assert.IsTrue(_peer.StartClient());
            yield return WaitUntil(() => _peer.IsConnectedClient);
            Assert.IsTrue(_peer.IsConnectedClient);

            var player = Object.Instantiate(playerPrefab).GetComponent<CgsNetPlayer>();
            player.NetworkObject.SpawnWithObservers = false;
            player.NetworkObject.SpawnAsPlayerObject(_peer.LocalClientId);
            // Only the player themselves can change their name
            typeof(CgsNetPlayer).GetProperty(nameof(CgsNetPlayer.Name))?.SetValue(player, "Grace");
        }
    }
}
#endif
