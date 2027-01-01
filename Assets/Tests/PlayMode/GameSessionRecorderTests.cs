/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System.Collections;
using System.IO;
using System.Linq;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>The current table is always saved, without the player doing anything.</summary>
    public class GameSessionRecorderTests : SavedTableTests
    {
        private static GameSession Current => Store.Read(Table.Recorder.SessionId);

        private static int? SavedPoints => Current?.Seats[0].Points;

        private static IEnumerator ChangePoints(int points)
        {
            Table.Scoreboard.ChangePoints(points.ToString());
            yield return WaitUntil(() => SavedPoints == points, "A change is saved within 5 seconds", 5);
        }

        private static int CountCards(GameSession session) => session.Cards.Count +
            session.Stacks.Sum(stack => stack.Cards.Count) +
            session.Seats.Sum(seat => seat.Hands.Sum(hand => hand.Cards.Count));

        [UnityTest]
        public IEnumerator ChangesAreSavedByThemselvesAndNothingElseIs()
        {
            yield return OpenLocalTable();
            yield return ChangePoints(31);
            var sequence = Current.Sequence;
            yield return new WaitForSeconds(3 * GameSessionRecorder.SecondsPerCheck);
            Assert.AreEqual(sequence, Current.Sequence, "Nothing is written while nothing changes");
            Assert.AreEqual(1, Saved.Count);
            yield return ChangePoints(32);
            Assert.AreEqual(1, Saved.Count, "It is still the same session");
        }

        [UnityTest]
        public IEnumerator AnEmptyTableIsNotSaved()
        {
            yield return OpenLocalTable();
            Table.Recorder.Close();
            Directory.Delete(SessionsPath, true);
            Table.ResetPlayArea();
            Table.Drawer.SetLocalHands(new SessionHand[0], 0);
            yield return null;
            Table.Recorder.BeginNew();
            yield return new WaitForSeconds(2 * GameSessionRecorder.SecondsPerCheck);
            Table.Recorder.Flush();
            Assert.IsEmpty(Saved);
        }

        [UnityTest]
        public IEnumerator ACardThatThePlayerHoldsIsSavedWhereItWas([Values] bool isHosted)
        {
            yield return OpenLocalTable();
            if (isHosted)
                yield return LetHostingStart();
            CardModel card = null;
            yield return PutCardOnTable(Table, added => card = added);
            yield return new WaitForSeconds(0.5f);
            Table.Recorder.Flush();
            var before = Current;
            var count = CountCards(before);

            var drag = BeginDrag(card, Vector2.zero);
            yield return DragTo(drag, drag.position + new Vector2(60, 60));
            Assert.IsFalse(GameSessionCapture.IsPossible(Table), "A card is being moved");
            Table.Recorder.Flush();
            Assert.AreEqual(before.Sequence, Current.Sequence, "The table from before is kept");

            Drop(drag);
            Table.Recorder.Flush();
            Assert.AreEqual(before.Sequence, Current.Sequence, "It is not on the table until it lands");
            yield return new WaitForSeconds(1);
            Table.Recorder.Flush();
            Assert.Greater(Current.Sequence, before.Sequence, "The card's new place is saved");
            Assert.AreEqual(count, CountCards(Current));
            Assert.AreNotEqual(before.Cards.Single().X, Current.Cards.Single().X);
        }

        [UnityTest]
        public IEnumerator GoingToTheBackgroundSavesAtOnceAndKeepsSavingLater()
        {
            yield return OpenLocalTable();
#if UNITY_ANDROID || UNITY_IOS || UNITY_WEBGL || UNITY_EDITOR
            Table.Scoreboard.ChangePoints("41");
            Table.Recorder.OnApplicationFocus(false);
            Assert.AreEqual(41, SavedPoints);
#endif
            Table.Scoreboard.ChangePoints("42");
            Table.Recorder.SendMessage("OnApplicationPause", true);
            Assert.AreEqual(42, SavedPoints);
            yield return ChangePoints(43);
        }

        [UnityTest]
        public IEnumerator QuittingAndLeavingSaveTheLatestTable([Values] bool isQuitting)
        {
            yield return OpenLocalTable();
            var id = Table.Recorder.SessionId;
            Table.Scoreboard.ChangePoints("51");
            if (isQuitting)
                Table.Recorder.SendMessage("OnApplicationQuit");
            else
                Table.BackToMainMenu();
            Assert.AreEqual(51, Store.Read(id).Seats[0].Points);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ANetworkFailureSavesTheHostedTableWithTheHand()
        {
            yield return OpenLocalTable();
            yield return LetHostingStart();
            var id = Table.Recorder.SessionId;
            var hand = HandCardIds(Table, 0);
            Assert.IsNotEmpty(hand);
            CgsNetManager.Instance.LocalPlayer.RequestPointsUpdate(61);
            CgsNetManager.Instance.Shutdown();
            yield return WaitUntil(() => !CgsNetManager.Instance.IsListening, "Hosting stops");
            yield return null;
            var saved = Store.Read(id);
            Assert.AreEqual(61, saved.Seats[0].Points);
            CollectionAssert.AreEqual(hand, saved.Seats[0].Hands[0].Cards);
            Assert.IsNotEmpty(saved.Stacks, "The table is saved before it is taken down");
            Assert.IsFalse(Table.Recorder.IsRecording);
        }

        [UnityTest]
        public IEnumerator RestartingKeepsTheOldTableAndStartsAnotherSession([Values] bool isHosted)
        {
            yield return OpenLocalTable();
            if (isHosted)
                yield return LetHostingStart();
            else
                yield return ChangePoints(70);
            var id = Table.Recorder.SessionId;
            var tableId = Table.Recorder.TableId;
            if (isHosted)
                CgsNetManager.Instance.LocalPlayer.RequestPointsUpdate(71);
            else
                Table.Scoreboard.ChangePoints("71");
            CardGameManager.Instance.Messenger.OkClose();
            Table.PromptRestart();
            CardGameManager.Instance.Messenger.ChooseYes();
            yield return WaitUntil(() => Table.Recorder.SessionId != id, "Another session starts");
            var old = Store.Read(id);
            Assert.AreEqual(71, old.Seats[0].Points, "The table is saved as it was before restarting");
            Assert.IsNotEmpty(old.Stacks);
            Assert.AreEqual(tableId, Table.Recorder.TableId, "The players are still recognized");

            yield return WaitUntil(() =>
            {
                AnswerStartPrompts();
                return Current != null && Current.Seats[0].Hands.Any(hand => hand.Cards.Count > 0);
            }, "The new table is saved");
            Assert.AreEqual(old.ToJson(), Store.Read(id).ToJson(), "The old table does not change any more");
            Assert.AreNotEqual(71, Current.Seats[0].Points);
        }

        [UnityTest]
        public IEnumerator AFailedLastSaveIsReported()
        {
            yield return OpenLocalTable();
            Table.Recorder.Close();
            Directory.Delete(SessionsPath, true);
            File.WriteAllText(SessionsPath, string.Empty);
            var messenger = CardGameManager.Instance.Messenger;
            messenger.OkClose();
            Table.Recorder.BeginNew();
            Table.Recorder.Close();
            Assert.AreEqual("play.session.save.error", messenger.CurrentMessageKey);
            messenger.OkClose();
        }

        [UnityTest]
        public IEnumerator AFailedSaveIsReportedOnceAndTriedAgain()
        {
            yield return OpenLocalTable();
            Table.Recorder.Close();
            Directory.Delete(SessionsPath, true);
            // Saving fails while a file is in the place of the folder
            File.WriteAllText(SessionsPath, string.Empty);
            var messenger = CardGameManager.Instance.Messenger;
            Table.Recorder.BeginNew();
            messenger.OkClose();
            yield return WaitUntil(() => messenger.CurrentMessageKey == "play.session.save.error",
                "The player is told");
            messenger.OkClose();
            messenger.Show("Keeping the table busy");
            Table.Scoreboard.ChangePoints("81");
            yield return new WaitForSeconds(2 * GameSessionRecorder.SecondsPerCheck);
            messenger.OkClose();
            Assert.AreNotEqual("play.session.save.error", messenger.CurrentMessageKey, "The player is told only once");
            messenger.Show("Keeping the table busy");

            File.Delete(SessionsPath);
            yield return ChangePoints(82);
        }
    }
}
#endif
