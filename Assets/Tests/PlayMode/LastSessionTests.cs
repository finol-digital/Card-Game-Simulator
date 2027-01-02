/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>Starting single-player offers the last session of the selected game.</summary>
    public class LastSessionTests : SavedTableTests
    {
        private static Dialog Messenger => CardGameManager.Instance.Messenger;

        private static bool IsAsking => Messenger.CurrentMessageKey == LoadLastKey;

        private static bool IsLoaded => Table != null && Table.Recorder.SessionId == "last" &&
                                        Table.PlayAreaCardZone.GetComponentInChildren<Die>() != null;

        private static void Save(string id, int value, int minute) => Store.Write(new GameSession
        {
            Id = id, TableId = "table", Sequence = 1, GameId = Tags.StandardPlayingCardsDirectoryName,
            SavedAt = new DateTime(2027, 1, 1, 0, minute, 0, DateTimeKind.Utc),
            Seats = { new SessionSeat { Points = 12 } },
            Dice = { new SessionDie { Max = 6, Value = value, Color = "FFFFFF" } }
        });

        private IEnumerator OpenWithSessions()
        {
            Save("older", 2, 1);
            Save("last", 5, 2);
            yield return OpenSoloTable();
        }

        private static void AssertLoaded()
        {
            Assert.AreEqual(5, Table.PlayAreaCardZone.GetComponentInChildren<Die>().Value);
            Assert.AreEqual(12, Table.Scoreboard.LocalPoints);
            Assert.IsEmpty(Table.PlayAreaCardZone.GetComponentsInChildren<CardStack>(), "No start decks are loaded");
        }

        [UnityTest]
        public IEnumerator YesLoadsTheLastSessionAndThenHostsIt()
        {
            yield return OpenWithSessions();
            yield return WaitUntil(() => IsAsking, "The last session is offered");
            for (var frame = 0; frame < 60; frame++)
                yield return null;
            Assert.IsFalse(CgsNetManager.Instance.IsOnline, "Hosting waits for the answer");
            Messenger.ChooseYes();
            Assert.IsTrue(IsLoaded);
            AssertLoaded();
            yield return WaitUntil(() => CgsNetManager.Instance.IsHost, "The loaded table is hosted");
            Assert.IsFalse(Messenger.IsShowing, "Nothing else is asked");
            AssertLoaded();
            Assert.AreEqual(LastSessionLoading.Ask, PlaySettings.GetLoadLastSession(CardGameManager.Current.Id));
        }

        [UnityTest]
        public IEnumerator NoAndClosingTheQuestionStartANewGame([Values] bool isClosed)
        {
            yield return OpenWithSessions();
            yield return WaitUntil(() => IsAsking, "The last session is offered");
            if (isClosed)
                Messenger.OkClose();
            else
                Messenger.ChooseNo();
            yield return WaitUntil(() =>
            {
                AnswerStartPrompts();
                return Table.Drawer.HasCards;
            }, "The start decks are loaded");
            Assert.AreNotEqual("last", Table.Recorder.SessionId);
            Table.Recorder.Flush();
            Assert.AreEqual(3, Saved.Count, "The saved sessions are kept");
        }

        [UnityTest]
        public IEnumerator AlwaysLoadsNowAndNextTimeUntilItIsChangedInTheSettings()
        {
            yield return OpenWithSessions();
            yield return WaitUntil(() => IsAsking, "The last session is offered");
            Messenger.ChooseAlways();
            Assert.IsTrue(IsLoaded);
            Assert.AreEqual(LastSessionLoading.Always, PlaySettings.GetLoadLastSession(CardGameManager.Current.Id));
            Assert.AreEqual(LastSessionLoading.Ask, PlaySettings.GetLoadLastSession("another"), "Other games still ask");

            yield return StartAgain();
            var wasAsked = false;
            yield return WaitUntil(() =>
            {
                wasAsked |= IsAsking;
                return IsLoaded;
            }, "It is loaded again");
            Assert.IsFalse(wasAsked);

            yield return ChangeSetting(LastSessionLoading.Always, LastSessionLoading.Ask);
            yield return StartAgain();
            yield return WaitUntil(() => IsAsking, "It asks again");
        }

        [UnityTest]
        public IEnumerator NeverStartsANewGameWithoutAskingAndStillSaves()
        {
            yield return OpenWithSessions();
            yield return WaitUntil(() => IsAsking, "The last session is offered");
            Messenger.ChooseYes();
            yield return ChangeSetting(LastSessionLoading.Ask, LastSessionLoading.Never);
            yield return StartAgain();
            var wasAsked = false;
            yield return WaitUntil(() =>
            {
                wasAsked |= IsAsking;
                AnswerStartPrompts();
                return Table != null && Table.Drawer.HasCards;
            }, "The start decks are loaded");
            Assert.IsFalse(wasAsked);
            Assert.AreNotEqual("last", Table.Recorder.SessionId);
            Table.Recorder.Flush();
            Assert.AreEqual(3, Saved.Count, "The new table is saved, so the Lobby can load it");
        }

        private static IEnumerator StartAgain()
        {
            CgsNetManager.Instance.Stop();
            yield return null;
            yield return SceneManager.LoadSceneAsync(Tags.PlayModeSceneIndex);
        }

        private static IEnumerator ChangeSetting(LastSessionLoading before, LastSessionLoading after)
        {
            Table.ShowPlaySettingsMenu();
            yield return null;
            var menu = Object.FindObjectsByType<PlaySettingsMenu>().Single();
            var dropdown = (Dropdown)typeof(PlaySettingsMenu).GetField("loadLastSessionDropdown",
                BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(menu);
            Assert.IsTrue(dropdown.gameObject.activeInHierarchy);
            Assert.AreEqual(Enum.GetNames(typeof(LastSessionLoading)).Length, dropdown.options.Count);
            Assert.AreEqual((int)before, dropdown.value);
            dropdown.value = (int)after;
            Assert.AreEqual(after, PlaySettings.GetLoadLastSession(CardGameManager.Current.Id));
            menu.Hide();
        }

        [UnityTest]
        public IEnumerator NothingIsAskedWithoutASession()
        {
            yield return OpenSoloTable();
            var wasAsked = false;
            yield return WaitUntil(() =>
            {
                wasAsked |= IsAsking;
                AnswerStartPrompts();
                return Table.Drawer.HasCards;
            }, "The start decks are loaded");
            Assert.IsFalse(wasAsked);
        }

        [UnityTest]
        public IEnumerator RunsThatDoNotSaveAlsoDoNotAsk()
        {
            GameSessionRecorder.IsDisabled = true;
            yield return OpenWithSessions();
            var wasAsked = false;
            yield return WaitUntil(() =>
            {
                wasAsked |= IsAsking;
                AnswerStartPrompts();
                return Table.Drawer.HasCards;
            }, "The start decks are loaded");
            Assert.IsFalse(wasAsked);
            yield return new WaitForSeconds(2 * GameSessionRecorder.SecondsPerCheck);
            Assert.AreEqual(2, Saved.Count);
        }
    }
}
#endif
