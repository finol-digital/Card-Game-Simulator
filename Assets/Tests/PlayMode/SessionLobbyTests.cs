/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>The Lobby menu hosts a saved session of the selected game.</summary>
    public class SessionLobbyTests : SavedTableTests
    {
        private Func<Task> _initializeServices;

        private static LobbyMenu Lobby => Table.Lobby;

        private static Button LoadButton => (Button)typeof(LobbyMenu).GetField("loadSessionButton",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Lobby);

        [SetUp]
        public void KeepServicesOffline()
        {
            _initializeServices = CgsNetManager.InitializeServices;
            CgsNetManager.ResetServices();
            CgsNetManager.InitializeServices = () => new TaskCompletionSource<bool>().Task;
        }

        [TearDown]
        public void RestoreServices()
        {
            CgsNetManager.InitializeServices = _initializeServices;
            CgsNetManager.ResetServices();
            if (CardGameManager.Instance != null)
                CardGameManager.Instance.IsSearchingForServer = false;
        }

        private static void Save(string id, int value, int minute, params string[] players) => Store.Write(
            new GameSession
            {
                Id = id, TableId = "table", Sequence = 1, GameId = Tags.StandardPlayingCardsDirectoryName,
                SavedAt = new DateTime(2027, 1, 1, 0, minute, 0, DateTimeKind.Utc),
                Seats = players.Select((name, index) => new SessionSeat { Index = index, Name = name }).ToList(),
                Dice = { new SessionDie { Max = 6, Value = value, Color = "FFFFFF" } }
            });

        private IEnumerator OpenLobby()
        {
            yield return OpenSoloTable();
            CgsNetManager.Instance.Stop();
            CardGameManager.Instance.Messenger.OkClose();
            CardGameManager.Instance.IsSearchingForServer = true;
            yield return SceneManager.LoadSceneAsync(Tags.PlayModeSceneIndex);
            Lobby.IsLanConnectionSource = true;
            yield return WaitUntil(() => Lobby.isActiveAndEnabled, "The Lobby menu opens");
        }

        private static IEnumerator OpenList(Action<SessionLoadMenu> onOpened)
        {
            yield return WaitUntil(() => LoadButton.interactable, "The sessions are found");
            LoadButton.onClick.Invoke();
            yield return null;
            yield return null;
            onOpened(Object.FindObjectsByType<SessionLoadMenu>().Single());
        }

        private static void Confirm(SessionLoadMenu menu) => ((Button)typeof(SessionLoadMenu).GetField("hostButton",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menu)).onClick.Invoke();

        private static Toggle[] Rows(SessionLoadMenu menu) => menu.GetComponentsInChildren<Toggle>();

        // The tooltip of a row also has text
        private static string LabelOf(Toggle row) => row.GetComponentsInChildren<Text>().Last().text;

        [UnityTest]
        public IEnumerator AChosenSessionIsHosted()
        {
            Save("first", 2, 1, "Ana", "Ben");
            Save("second", 3, 2, "Ana");
            yield return OpenLobby();
            SessionLoadMenu menu = null;
            yield return OpenList(opened => menu = opened);
            Assert.AreSame(menu.gameObject, CardGameManager.Instance.ModalCanvas.gameObject,
                "The list is in front of the Lobby menu");
            var rows = Rows(menu);
            Assert.AreEqual(2, rows.Length);
            StringAssert.EndsWith("\nAna", LabelOf(rows[0]));
            StringAssert.EndsWith("\nAna, Ben", LabelOf(rows[1]));
            Assert.IsTrue(rows[0].isOn, "The last session is selected");

            rows[1].isOn = true;
            Confirm(menu);
            yield return WaitUntil(() => CgsNetManager.Instance.IsHost, "It is hosted");
            Assert.IsFalse(Lobby.gameObject.activeSelf);
            Assert.AreEqual("first", Table.Recorder.SessionId);
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(2, Table.PlayAreaCardZone.GetComponentInChildren<Die>().Value);
            Assert.IsEmpty(Table.PlayAreaCardZone.GetComponentsInChildren<CardStack>(), "No start decks are loaded");
            Assert.IsFalse(CardGameManager.Instance.Messenger.IsShowing, "Nothing else is asked");
            Assert.IsTrue(Table.HeldSeats.IsHeld(1), "The guest's seat is kept");
        }

        [UnityTest]
        public IEnumerator WithoutSessionsThereIsNothingToLoad()
        {
            yield return OpenLobby();
            yield return WaitUntil(() => !Lobby.IsReadingSessions, "The sessions are read");
            Assert.IsTrue(LoadButton.gameObject.activeInHierarchy);
            Assert.IsFalse(LoadButton.interactable);
        }

        [UnityTest]
        public IEnumerator TheFieldsStartRightAfterTheWidestLabel()
        {
            yield return OpenLobby();
            var labels = new[] { "Player Name", "RoomIdIp", "Password" }.Select(field =>
                Lobby.GetComponentsInChildren<Text>().Single(text => text.name == field + " Label")).ToArray();
            foreach (var text in new[] { "Password:", "A longer label:" })
            {
                labels[2].text = text;
                yield return null;
                yield return null;
                var widest = labels.Max(label => label.preferredWidth);
                foreach (var label in labels)
                {
                    Assert.AreEqual(widest, label.rectTransform.rect.width, 1, label.name + " with " + text);
                    var row = label.transform.parent;
                    var field = (RectTransform)row.GetComponentInChildren<InputField>().transform;
                    Assert.AreEqual(row.GetComponent<HorizontalLayoutGroup>().spacing,
                        LeftOf(field, row) - LeftOf(label.rectTransform, row) - label.rectTransform.rect.width, 1,
                        "The gap after " + label.name + " with " + text);
                }
            }
        }

        private static float LeftOf(RectTransform rectTransform, Transform row) =>
            row.InverseTransformPoint(rectTransform.TransformPoint(rectTransform.rect.min)).x;

        [Test]
        public void LoadingASessionDoesNotShareAShortcutWithTheRestOfTheLobby()
        {
            var paths = PathsOf(Tags.SubMenuLoadSession);
            Assert.IsNotEmpty(paths);
            foreach (var action in new[]
                     {
                         Tags.ViewerSelectPrevious, Tags.ViewerSelectNext, Tags.SubMenuFocusPrevious,
                         Tags.SubMenuFocusNext, Tags.SubMenuHost, Tags.PlayerSubmit, Tags.PlayerCancel,
                         Tags.PlayerMove, Tags.PlayerPage
                     })
                Assert.That(PathsOf(action).Intersect(paths), Is.Empty, action);
        }

        private static string[] PathsOf(string action) =>
            InputSystem.actions.FindAction(action).bindings.Select(binding => binding.path).ToArray();

        [UnityTest]
        public IEnumerator ClosingTheListReturnsToTheLobby()
        {
            Save("first", 2, 1, "Ana");
            yield return OpenLobby();
            SessionLoadMenu menu = null;
            yield return OpenList(opened => menu = opened);
            menu.Hide();
            yield return null;
            Assert.IsTrue(Lobby.isActiveAndEnabled);
            Assert.IsFalse(CgsNetManager.Instance.IsListening);
            Assert.IsNull(Table.PlayAreaCardZone.GetComponentInChildren<Die>());
        }

        [UnityTest]
        public IEnumerator AnInvalidPasswordOrAFailedStartKeepsTheLobbyAndTheSession([Values] bool isPasswordInvalid)
        {
            Save("first", 2, 1, "Ana");
            yield return OpenLobby();
            SessionLoadMenu menu = null;
            yield return OpenList(opened => menu = opened);
            if (isPasswordInvalid)
            {
                Lobby.IsInternetConnectionSource = true;
                Lobby.SetPassword(new string('a', 65));
                Confirm(menu);
                Assert.AreEqual("network.password.invalid", CardGameManager.Instance.Messenger.CurrentMessageKey);
                Assert.IsNull(Table.PlayAreaCardZone.GetComponentInChildren<Die>(), "Nothing is loaded");
            }
            else
            {
                // Hosting cannot start while something else uses its port
                LogAssert.ignoreFailingMessages = true;
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);
                    socket.Bind(new IPEndPoint(IPAddress.Any, CgsNetManager.DefaultPort));
                    Confirm(menu);
                }

                Assert.IsFalse(CgsNetManager.Instance.IsHost);
                // Development builds also show the error of the network
                var messenger = CardGameManager.Instance.Messenger;
                while (messenger.IsShowing && messenger.CurrentMessageKey != "network.connection.failed")
                    messenger.OkClose();
                Assert.AreEqual("network.connection.failed", CardGameManager.Instance.Messenger.CurrentMessageKey);
            }

            Assert.IsTrue(Lobby.gameObject.activeSelf);
            Assert.AreEqual("first", Saved.Single().Id);
            Assert.AreEqual(2, Saved.Single().Dice.Single().Value);
            yield return null;
        }
    }
}
#endif
