/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Drawer;
using Cgs.Play.Sessions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>A table is the same after it is saved and loaded, for one player and when it is hosted.</summary>
    public class GameSessionRestoreTests : SavedTableTests
    {
        private IEnumerator LoadEverything()
        {
            yield return OpenLocalTable();
            AddRow();
            var session = CreateSession();
            var ids = CardGameManager.Current.Cards.Keys.Skip(20).Take(2).ToList();
            for (var i = 0; i < ids.Count; i++)
                session.Cards.Add(new SessionCard
                {
                    Id = ids[i], IsFacedown = i == 1, Order = 0,
                    Zone = new SessionZonePlace { Index = 0, Type = "Horizontal", Name = "Row", Place = i }
                });
            Assert.IsTrue(Table.TryLoadSession(session));
            // Everything has started, and the row is laid out
            yield return new WaitForSeconds(1.5f);
        }

        [UnityTest]
        public IEnumerator EveryPartOfTheTableIsSaved()
        {
            yield return LoadEverything();
            var expected = CreateSession();
            var saved = GameSessionCapture.Capture(Table);

            Assert.AreEqual(expected.SoloDeckLoads, saved.SoloDeckLoads);
            CollectionAssert.AreEqual(
                expected.Seats.Select(seat => (seat.Index, seat.PlayerKey, seat.Name, seat.Points, seat.CurrentHand,
                    seat.IsDeckShared, string.Join("/", seat.Hands.Select(hand => hand.Name + string.Join(",", hand.Cards))))),
                saved.Seats.Select(seat => (seat.Index, seat.PlayerKey, seat.Name, seat.Points, seat.CurrentHand,
                    seat.IsDeckShared, string.Join("/", seat.Hands.Select(hand => hand.Name + string.Join(",", hand.Cards))))));
            CollectionAssert.AreEqual(new[] { "Deck", "Ben's deck" },
                saved.Seats.Select(seat => saved.Stacks[seat.CurrentDeck!.Value].Name));

            var expectedPieces = expected.Stacks.Select(stack => (SessionPiece)stack).Concat(expected.Cards)
                .Concat(expected.Dice).Concat(expected.Counters).OrderBy(piece => piece.Order).ToList();
            var pieces = saved.Stacks.Select(stack => (SessionPiece)stack)
                .Concat(saved.Cards.Where(card => card.Zone == null)).Concat(saved.Dice).Concat(saved.Counters)
                .OrderBy(piece => piece.Order).ToList();
            CollectionAssert.AreEqual(expectedPieces.Select(Describe), pieces.Select(Describe));

            var row = saved.Cards.Where(card => card.Zone != null).ToList();
            CollectionAssert.AreEqual(new[] { 0, 1 }, row.Select(card => card.Zone.Place));
            CollectionAssert.AreEqual(new[] { false, true }, row.Select(card => card.IsFacedown));
            Assert.AreEqual("Row", row[0].Zone.Name);
        }

        private static string Describe(SessionPiece piece)
        {
            var place = $"{piece.X} {piece.Y} {piece.Rotation} {piece.OwnerSeat} ";
            return place + piece switch
            {
                SessionStack stack => $"{stack.Name} {string.Join(",", stack.Cards)} {stack.IsTopFaceup} {stack.IsDeckShared}",
                SessionCard card => $"{card.Id} {card.IsFacedown} {card.IsShared}",
                SessionDie die => $"{die.Max} {die.Value} {die.Color}",
                SessionCounter counter => $"{counter.Value} {counter.Color}",
                _ => piece.ToString()
            };
        }

        [UnityTest]
        public IEnumerator ALoadedTableIsSavedTheSame()
        {
            yield return LoadEverything();
            var saved = Capture();
            Assert.IsTrue(Table.TryLoadSession(WithId(saved)));
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(saved, Capture());
        }

        private static GameSession WithId(string json)
        {
            var parsed = Newtonsoft.Json.Linq.JObject.Parse(json);
            parsed["id"] = "again";
            return GameSession.FromJson(parsed.ToString());
        }

        [UnityTest]
        public IEnumerator HostingAndFailingToListTheGameKeepTheTable()
        {
            yield return LoadEverything();
            var saved = Capture();
            yield return LetHostingStart();
            Assert.AreEqual(saved, Capture(), "Hosting keeps the table");
            Assert.IsTrue(CgsNetManager.Instance.LocalPlayer.IsSpawned);

            var sessionId = Table.Recorder.SessionId;
            yield return CgsNetManager.Instance.StopHostingButKeepTable();
            Assert.IsFalse(CgsNetManager.Instance.IsOnline);
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(saved, Capture(), "The table is kept when hosting fails later");
            Assert.AreEqual(sessionId, Table.Recorder.SessionId, "It is still the same session");
            Assert.IsTrue(Table.Recorder.IsRecording);
        }

        [UnityTest]
        public IEnumerator HostingThatFailsBeforeTheFirstSaveKeepsTheTable()
        {
            yield return LoadEverything();
            var saved = Capture();
            yield return LetHostingStart();
            Table.Recorder.Continue(WithId(saved));
            // Nothing can be captured while a card is being moved
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            Assert.IsFalse(GameSessionCapture.IsPossible(Table));
            yield return CgsNetManager.Instance.StopHostingButKeepTable();
            Object.Destroy(held);
            yield return new WaitForSeconds(1.5f);
            Assert.AreEqual(saved, Capture());
            Assert.AreEqual("again", Table.Recorder.SessionId);
            Assert.IsTrue(Table.Recorder.IsRecording);
        }

        [UnityTest]
        public IEnumerator HostingThatFailsWithNothingToSaveGoesOnSaving()
        {
            yield return OpenLocalTable();
            yield return LetHostingStart();
            Table.Recorder.BeginNew();
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            var tableId = Table.Recorder.TableId;
            yield return CgsNetManager.Instance.StopHostingButKeepTable();
            Object.Destroy(held);
            yield return null;
            Assert.IsTrue(Table.Recorder.IsRecording);
            Assert.AreEqual(tableId, Table.Recorder.TableId);
        }

        [UnityTest]
        public IEnumerator WhatTheGameNoLongerHasIsLeftOutAndTheOriginalIsKept()
        {
            yield return OpenLocalTable();
            var session = CreateSession();
            session.Seats[0].Hands[0].Cards.Insert(1, "gone");
            session.Stacks[0].Cards.Clear();
            session.Stacks[0].Cards.Add("gone");
            session.Cards.Add(new SessionCard { Id = "gone" });
            session.Cards[0].Zone = new SessionZonePlace { Index = 0, Type = "Horizontal", Name = "Gone" };
            session.Boards.Add(new SessionBoard { Id = "gone", Width = 1, Height = 1 });
            Store.Write(session);
            var original = Store.Read(session.Id).ToJson();

            var restorable = RestorableSession.Of(session);
            Assert.AreEqual(3, restorable.MissingCardCount);
            Assert.IsTrue(restorable.IsIncomplete);

            Assert.IsTrue(Table.TryLoadSession(session));
            Assert.AreNotEqual(session.Id, Table.Recorder.SessionId);
            Assert.AreEqual(session.TableId, Table.Recorder.TableId, "Its players are still recognized");
            yield return new WaitForSeconds(0.5f);
            Table.Recorder.Flush();
            Assert.AreEqual(original, Store.Read(session.Id).ToJson(), "The original stays as it was");

            var saved = Store.Read(Table.Recorder.SessionId);
            Assert.IsNotNull(saved);
            Assert.AreEqual(session.Id, saved.OriginalId, "The original is kept for as long as this is");
            Assert.AreEqual("Deck", saved.Stacks.Single().Name);
            Assert.AreEqual(0, saved.Seats[0].CurrentDeck);
            Assert.IsNull(saved.Seats[1].CurrentDeck);
            Assert.AreEqual(3, saved.Seats[0].Hands[0].Cards.Count);
            var moved = saved.Cards.Single(card => card.Id == session.Cards[0].Id);
            Assert.IsNull(moved.Zone);
            Assert.AreEqual(session.Cards[0].X, moved.X);
        }

        [UnityTest]
        public IEnumerator ACardFromARowThatIsGoneIsNotTakenByAnotherRow()
        {
            yield return OpenLocalTable();
            AddRow();
            var session = CreateSession();
            session.Cards[0].X = 0;
            session.Cards[0].Y = 8;
            session.Cards[0].IsFacedown = true;
            session.Cards[0].Zone = new SessionZonePlace { Index = 3, Type = "Horizontal", Name = "Gone" };
            Assert.IsTrue(Table.TryLoadSession(session));
            yield return new WaitForSeconds(0.5f);
            var saved = GameSession.FromJson(Capture().Insert(1, "\"id\":\"a\","))
                .Cards.Single(card => card.Id == session.Cards[0].Id);
            Assert.IsNull(saved.Zone);
            Assert.IsTrue(saved.IsFacedown);
            Assert.AreEqual(90, saved.Rotation);
        }

        [UnityTest]
        public IEnumerator TabsFollowTheHands()
        {
            yield return OpenLocalTable();
            var session = CreateSession();
            session.Seats[0].Hands.Add(new SessionHand { Name = "Reserve" });
            Assert.IsTrue(Table.TryLoadSession(session));
            var drawer = Table.Drawer;
            Assert.AreEqual(3, drawer.GetLocalHandCardIds().Count);
            typeof(CardDrawer).GetMethod("RemoveTab", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(drawer, new object[] { 1 });
            Assert.AreEqual("Reserve", drawer.GetLocalHandName(1), "The names stay with their hands");

            drawer.SetTabCount(1);
            drawer.SelectTab(0);
            Assert.AreEqual(1, drawer.GetLocalHandCardIds().Count);
            Assert.AreEqual(3, drawer.GetLocalHandCardIds()[0].Count);
        }

        [UnityTest]
        public IEnumerator ASessionThatFailsPartWayLeavesAnEmptyTable()
        {
            yield return OpenLocalTable();
            var prefab = typeof(Cgs.Play.PlayController).GetField("counterPrefab",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var counterPrefab = prefab!.GetValue(Table);
            prefab.SetValue(Table, null);
            try
            {
                Assert.IsFalse(Table.TryLoadSession(CreateSession()));
            }
            finally
            {
                prefab.SetValue(Table, counterPrefab);
            }

            yield return null;
            Assert.IsEmpty(Table.PlayAreaCardZone.GetComponentsInChildren<CgsNetPlayable>()
                .Where(playable => playable is CardModel or CardStack or Die or Counter));
            Assert.IsEmpty(Table.HeldSeats.Seats);
            Assert.IsFalse(Table.Drawer.HasCards);
            Assert.IsFalse(Directory.Exists(SessionsPath) && Saved.Any(session => session.Id == "saved"));
        }
    }
}
#endif
