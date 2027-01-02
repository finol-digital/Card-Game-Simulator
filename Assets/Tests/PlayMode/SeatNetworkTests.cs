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
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>Guests get back their seat, hands and pieces, and no card is lost or saved twice because of them.</summary>
    public class SeatNetworkTests : SavedTableTests
    {
        private const uint PrefabHash = 987654322u;
        private const string GiveSeatKey = "network.seat.give";
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private sealed class GuestHandler : INetworkPrefabInstanceHandler
        {
            public NetworkObject Prefab { get; set; }

            public NetworkObject Instantiate(ulong ownerClientId, Vector3 position, Quaternion rotation) =>
                Object.Instantiate(Prefab, position, rotation);

            public void Destroy(NetworkObject networkObject) => Object.Destroy(networkObject.gameObject);
        }

        private sealed class Guest
        {
            public NetworkManager Manager { get; set; }

            /// <summary>What the host has.</summary>
            public SeatTestPlayer OnHost { get; set; }

            /// <summary>What the guest has.</summary>
            public SeatTestPlayer Own { get; set; }
        }

        private NetworkObject _prefab;

        private static Dialog Messenger => CardGameManager.Instance.Messenger;

        private static bool IsAsking => Messenger.CurrentMessageKey == GiveSeatKey;

        private static HeldSeats HeldSeats => Table.HeldSeats;

        // Hosting would complain about it if it already existed then
        private void CreateGuestPrefab()
        {
            _prefab = new GameObject("Guest").AddComponent<NetworkObject>();
            _prefab.gameObject.AddComponent<SeatTestPlayer>();
            typeof(NetworkObject).GetField("GlobalObjectIdHash", Private | BindingFlags.Public)!
                .SetValue(_prefab, PrefabHash);
        }

        [TearDown]
        public void DestroyGuestPrefab()
        {
            if (_prefab != null)
                Object.Destroy(_prefab.gameObject);
        }

        private IEnumerator OpenHostedTable(bool isSaved = false)
        {
            yield return OpenLocalTable();
            if (isSaved)
                Assert.IsTrue(Table.TryLoadSession(CreateSession()));
            yield return LetHostingStart();
            CreateGuestPrefab();
        }

        // The identity is the same for the same guest, who then has the same key
        private IEnumerator Join(string identity, Action<Guest> onJoined, bool isSeatExpected = true)
        {
            yield return JoinAsAnotherPlayer(client =>
                client.PrefabHandler.AddHandler(PrefabHash, new GuestHandler { Prefab = _prefab }));
            var guest = new Guest { Manager = Client };
            guest.OnHost = Object.Instantiate(_prefab).GetComponent<SeatTestPlayer>();
            guest.OnHost.NetworkObject.SpawnAsPlayerObject(guest.Manager.LocalClientId);
            var id = guest.OnHost.NetworkObjectId;
            yield return WaitUntil(() => guest.Manager.SpawnManager.SpawnedObjects.ContainsKey(id), "The guest spawns");
            guest.Own = guest.Manager.SpawnManager.SpawnedObjects[id].GetComponent<SeatTestPlayer>();
            guest.Own.RequestNameUpdate(identity);
            typeof(CgsNetPlayer).GetField("_tableId", Private)!.SetValue(guest.Own, identity);
            guest.Own.RequestSeat();
            onJoined(guest);
            if (!isSeatExpected)
                yield break;
            yield return WaitUntil(() => guest.Own.HasKeptSeat != null && guest.OnHost.HandCards.Count > 0,
                "The guest gets a seat");
        }

        private static IEnumerator WaitUntilGone(Guest guest)
        {
            yield return Leave(guest.Manager);
            yield return WaitUntil(() => guest.OnHost == null || !guest.OnHost.IsSpawned, "The host sees them leave");
            yield return null;
        }

        // What the guests have is on the host's table here, so leave it out of what is saved
        private static void HideReplicas()
        {
            foreach (var playable in Table.PlayAreaCardZone.GetComponentsInChildren<CgsNetPlayable>())
                if (playable.IsSpawned && playable.NetworkManager != CgsNetManager.Instance)
                    typeof(CgsNetPlayable).GetProperty(nameof(CgsNetPlayable.ToDelete))!.SetValue(playable, true);
        }

        private static GameSession CaptureTable()
        {
            HideReplicas();
            return GameSessionCapture.Capture(Table);
        }

        private static int CountCards()
        {
            var session = CaptureTable();
            return session.Cards.Count + session.Stacks.Sum(stack => stack.Cards.Count) +
                   session.Seats.Sum(seat => seat.Hands.Sum(hand => hand.Cards.Count));
        }

        private static string[] HandOf(CgsNetPlayer player, int hand = 0) =>
            player.HandCards[hand].Select(card => card.Id).ToArray();

        private static IEnumerator Deal(Guest guest, int count)
        {
            var before = HandOf(guest.OnHost).Length;
            guest.Own.RequestDeal(Replica(guest, Table.CurrentDeckStack), count);
            yield return WaitUntil(() => HandOf(guest.OnHost).Length == before + count, "The guest gets cards");
        }

        private static NetworkObject Replica(Guest guest, NetworkBehaviour original) =>
            guest.Manager.SpawnManager.SpawnedObjects[original.NetworkObjectId];

        private static IEnumerator AddDie(Guest guest, Action<Die> onAdded)
        {
            guest.Own.RequestNewDie(new Vector2(100, 100), Quaternion.identity, 6, 4, Vector3.one);
            Die die = null;
            yield return WaitUntil(() => (die = Table.PlayAreaCardZone.GetComponentsInChildren<Die>()
                    .FirstOrDefault(d => d.NetworkManager == CgsNetManager.Instance &&
                                         d.OwnerClientId == guest.Manager.LocalClientId)) != null, "The guest has a die");
            yield return new WaitForSeconds(1.5f);
            onAdded(die);
        }

        [UnityTest]
        public IEnumerator AGuestWhoLosesTheConnectionGetsEverythingBackWithoutAQuestion()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            Assert.IsFalse(guest.Own.HasKeptSeat);
            Assert.AreEqual(1, guest.OnHost.SeatIndex);
            yield return Deal(guest, 3);
            guest.Own.RequestPointsUpdate(9);
            Die die = null;
            yield return AddDie(guest, added => die = added);
            var hand = HandOf(guest.OnHost);
            var saved = CaptureTable();
            var seat = saved.Seats.Single(s => s.Index == 1);
            Assert.AreEqual(PlayerKey.For("Ben"), seat.PlayerKey);
            Assert.AreEqual(9, seat.Points);
            CollectionAssert.AreEqual(hand, seat.Hands.Single().Cards);
            Assert.AreEqual(1, saved.Dice.Single().OwnerSeat);

            yield return WaitUntilGone(guest);
            Assert.IsTrue(HeldSeats.IsHeld(1));
            Assert.AreEqual(saved.ToJson(), CaptureTable().ToJson(), "Leaving changes nothing saved");
            Assert.AreEqual(NetworkManager.ServerClientId, die.OwnerClientId);

            yield return Join("Ben", joined => guest = joined);
            Assert.IsTrue(guest.Own.HasKeptSeat);
            Assert.IsFalse(Messenger.IsShowing, "A recognized guest needs no question");
            Assert.AreEqual(1, guest.OnHost.SeatIndex);
            Assert.AreEqual(9, guest.OnHost.Points);
            CollectionAssert.AreEqual(hand, HandOf(guest.OnHost));
            Assert.AreEqual(guest.Manager.LocalClientId, die.OwnerClientId, "The guest has their die again");
            Assert.IsEmpty(HeldSeats.Seats);
            Assert.AreEqual(saved.ToJson(), CaptureTable().ToJson());
        }

        [UnityTest]
        public IEnumerator NoCardIsEverMissingWhileAGuestIsDealtCardsOrLeavesRightAfter()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            var count = CountCards();
            guest.Own.RequestDeal(Replica(guest, Table.CurrentDeckStack), 5);
            yield return WaitUntil(() =>
            {
                Assert.AreEqual(count, CountCards());
                return HandOf(guest.OnHost).Length == 5;
            }, "The guest gets cards");
            yield return WaitUntilGone(guest);
            Assert.AreEqual(count, CountCards());
            Assert.AreEqual(5, HeldSeats.Seats.Single().Describe().Hands.Single().Cards.Count);
        }

        [UnityTest]
        public IEnumerator CardsThatAGuestHoldsAreWhereTheyWereUntilTheyAreDropped()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            yield return Deal(guest, 3);
            guest.Own.RequestNewCard(HandOf(guest.OnHost)[0], new Vector2(-200, 200), Quaternion.identity, false, false);
            CardModel card = null;
            yield return WaitUntil(() => (card = Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .FirstOrDefault(c => c.NetworkManager == CgsNetManager.Instance)) != null, "The guest plays a card");
            yield return new WaitForSeconds(0.5f);
            var before = CaptureTable().ToJson();
            var deck = Table.CurrentDeckStack;
            var deckCount = deck.Cards.Count;

            // The guest's held card is on the screen that they share with the host here
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            guest.Own.RequestRemoveAt(Replica(guest, deck).gameObject, 4);
            guest.Own.RequestHandEdit(0, HandOf(guest.OnHost)[1], 1, -1);
            guest.Own.OnLiftedCard();
            typeof(CgsNetPlayable).GetMethod("DeleteServerRpc", Private)!.Invoke(
                Replica(guest, card).GetComponent<CardModel>(), new object[] { true, default(RpcParams) });
            yield return WaitUntil(() => deck.Cards.Count == deckCount - 1 && HandOf(guest.OnHost).Length == 2 &&
                                         card == null, "The guest lifts three cards");
            Assert.AreEqual(before, CaptureTable().ToJson());

            yield return WaitUntilGone(guest);
            Object.Destroy(held);
            yield return null;
            Assert.AreEqual(deckCount, deck.Cards.Count, "The card is in the deck again");
            Assert.AreEqual(3, HeldSeats.Seats.Single().Describe().Hands.Single().Cards.Count);
            Assert.AreEqual(Sorted(before), Sorted(CaptureTable().ToJson()));
        }

        // A card that is put back on the table can be above what it was below
        private static string Sorted(string json)
        {
            var session = GameSession.FromJson(json.Insert(1, "\"id\":\"a\","));
            foreach (var piece in session.Cards.Cast<SessionPiece>().Concat(session.Stacks))
                piece.Order = 0;
            return session.ToJson();
        }

        [UnityTest]
        public IEnumerator DroppingOneOfSeveralCardsSavesItOnce()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            yield return Deal(guest, 2);
            var count = CountCards();
            var deck = Table.CurrentDeckStack;
            var dropped = HandOf(guest.OnHost)[0];
            var kept = deck.Cards[4].Id;
            yield return WaitUntil(() => guest.Own.HandCards.Count > 0 && HandOf(guest.Own).Length == 2, "The guest has the hand");
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            guest.Own.RequestHandEdit(0, dropped, 0, -1);
            guest.Own.RequestRemoveAt(Replica(guest, deck).gameObject, 4);
            yield return WaitUntil(() => HandOf(guest.OnHost).Length == 1 && deck.Cards.All(card => card.Id != kept),
                "The guest lifts two cards");
            guest.Own.RequestNewCard(dropped, new Vector2(-200, 200), Quaternion.identity, false, false);
            yield return WaitUntil(() => CaptureTable().Cards.Any(card => card.Id == dropped), "The guest drops one");
            Assert.AreEqual(count, CountCards());
            Assert.AreEqual(1, CaptureTable().Seats.Single(seat => seat.Index == 1).Hands.Single().Cards.Count);

            yield return WaitUntilGone(guest);
            Object.Destroy(held);
            yield return null;
            Assert.AreEqual(count, CountCards());
            Assert.AreEqual(kept, deck.Cards[4].Id, "Only the card that was still held goes back");
        }

        [UnityTest]
        public IEnumerator CardsFromTheSameDeckGoBackAroundTheDroppedOnes()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            var deck = Table.CurrentDeckStack;
            var before = deck.GetCardIds();
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            // The cards that were at 4, 5 and 3
            foreach (var index in new[] { 4, 4, 3 })
                guest.Own.RequestRemoveAt(Replica(guest, deck).gameObject, index);
            yield return WaitUntil(() => deck.Cards.Count == before.Count - 3, "The guest lifts three cards");

            var expected = before.ToList();
            foreach (var dropped in new[] { before[5], before[3] })
            {
                guest.Own.RequestNewCard(dropped, new Vector2(-200, 200), Quaternion.identity, false, false);
                yield return WaitUntil(() => CaptureTable().Cards.Any(card => card.Id == dropped), "The guest drops one");
                expected.Remove(dropped);
                CollectionAssert.AreEqual(expected, CaptureTable().Stacks.Single().Cards);
            }

            // The one that was at 4 goes back below the one that was at 6, after that is put back in the deck
            var above = before[6];
            guest.Own.RequestRemoveAt(Replica(guest, deck).gameObject, 3);
            yield return WaitUntil(() => deck.Cards.All(card => card.Id != above), "The guest lifts another card");
            guest.Own.RequestInsert(Replica(guest, deck).gameObject, 3, above);
            yield return WaitUntil(() => deck.Cards.Any(card => card.Id == above), "The guest puts it back");
            CollectionAssert.AreEqual(expected, CaptureTable().Stacks.Single().Cards);

            yield return WaitUntilGone(guest);
            Object.Destroy(held);
            yield return null;
            CollectionAssert.AreEqual(expected, deck.GetCardIds());
        }

        [UnityTest]
        public IEnumerator CardsGoBackInTheHandBeforeOneThatWasAddedLast()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            yield return Deal(guest, 4);
            yield return WaitUntil(() => guest.Own.HandCards.Count > 0 && HandOf(guest.Own).Length == 4,
                "The guest has the hand");
            var ids = HandOf(guest.OnHost).ToList();
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            guest.Own.RequestHandEdit(0, ids[1], 1, -1);
            guest.Own.RequestHandEdit(0, ids[2], 1, -1, new[] { ids[0], ids[2], ids[3] });
            guest.Own.RequestHandEdit(0, ids[0], 0, -1, new[] { ids[0], ids[3] });
            yield return WaitUntil(() => HandOf(guest.OnHost).Length == 1, "The guest lifts three cards");
            // As when the hand is not shown
            guest.Own.RequestHandEdit(0, ids[0], -1, int.MaxValue);
            yield return WaitUntil(() => HandOf(guest.OnHost).Length == 2, "The guest puts one at the end");
            CollectionAssert.AreEqual(new[] { ids[1], ids[2], ids[3], ids[0] },
                CaptureTable().Seats.Single(seat => seat.Index == 1).Hands.Single().Cards);

            yield return WaitUntilGone(guest);
            Object.Destroy(held);
            CollectionAssert.AreEqual(new[] { ids[1], ids[2], ids[3], ids[0] },
                HeldSeats.Seats.Single().Describe().Hands.Single().Cards);
        }

        [UnityTest]
        public IEnumerator CardsFromTheTableGoBackAroundTheDroppedOne()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            yield return Deal(guest, 3);
            var ids = HandOf(guest.OnHost).ToList();
            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                guest.Own.RequestNewCard(id, new Vector2(-300 + 200 * i, 200), Quaternion.identity, false, false);
                yield return WaitUntil(() => CaptureTable().Cards.Any(card => card.Id == id), "The guest plays a card");
            }

            yield return new WaitForSeconds(0.5f);
            var order = CaptureTable().Cards.ToDictionary(card => card.Id, card => card.Order);
            var held = new GameObject("Held card", typeof(RectTransform), typeof(CardModel));
            held.GetComponent<CardModel>().enabled = false;
            held.transform.SetParent(CardGameManager.Instance.CardCanvases.First(canvas => canvas != null).transform);
            guest.Own.OnLiftedCard();
            foreach (var id in new[] { ids[1], ids[0] })
            {
                var card = Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                    .First(model => model.NetworkManager == CgsNetManager.Instance && model.Id == id);
                typeof(CgsNetPlayable).GetMethod("DeleteServerRpc", Private)!.Invoke(
                    Replica(guest, card).GetComponent<CardModel>(), new object[] { true, default(RpcParams) });
                yield return WaitUntil(() => card == null, "The guest lifts a card");
            }

            guest.Own.RequestHandEdit(0, ids[0], -1, 0);
            yield return WaitUntil(() => HandOf(guest.OnHost).Contains(ids[0]), "The guest takes one in hand");
            var after = CaptureTable().Cards.ToDictionary(card => card.Id, card => card.Order);
            Assert.AreEqual(2, after.Count);
            Assert.AreEqual(order[ids[1]] - 1, after[ids[1]]);
            Assert.AreEqual(order[ids[2]] - 1, after[ids[2]]);

            guest.Own.RequestNewCard(ids[1], new Vector2(-100, 200), Quaternion.identity, false, false);
            yield return WaitUntil(() => Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Count(model => model.NetworkManager == CgsNetManager.Instance) == 2, "The guest drops the other one");
            after = CaptureTable().Cards.ToDictionary(card => card.Id, card => card.Order);
            Assert.AreEqual(2, after.Count);
            Assert.Greater(after[ids[1]], after[ids[2]], "It is on top where it was dropped");
            Object.Destroy(held);
        }

        [UnityTest]
        public IEnumerator DroppingACardForgetsWhereItWas()
        {
            yield return OpenHostedTable();
            Guest guest = null;
            yield return Join("Ben", joined => guest = joined);
            var count = CountCards();
            guest.Own.RequestRemoveAt(Replica(guest, Table.CurrentDeckStack).gameObject, 4);
            yield return WaitUntil(() => CountCards() == count - 1, "A card that is not held or put anywhere is gone");
        }

        [UnityTest]
        public IEnumerator AGuestRestartsWithEveryHandSavedBeforeAndEmptyAfter()
        {
            yield return OpenHostedTable(true);
            Guest guest = null;
            yield return Join("Ann", joined => guest = joined, false);
            yield return WaitUntil(() => IsAsking, "The host is asked");
            Messenger.ChooseNo();
            yield return WaitUntil(() => guest.OnHost.HandCards.Count > 0, "The guest starts");
            yield return Deal(guest, 2);
            guest.Own.RequestNewHand("Side");
            yield return WaitUntil(() => guest.OnHost.HandCards.Count == 2, "The guest has two hands");
            var id = Table.Recorder.SessionId;
            var hand = HandOf(guest.OnHost);
            HideReplicas();
            // What the guest has of the table is also on the host's here, where it cannot be removed
            LogAssert.ignoreFailingMessages = true;
            var tableId = Table.Recorder.TableId;

            guest.Own.RequestRestart();
            yield return WaitUntil(() => Table.Recorder.SessionId != id, "The game restarts");
            var old = Store.Read(id);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, old.Seats.Select(seat => seat.Index));
            CollectionAssert.AreEqual(hand, old.Seats[1].Hands[0].Cards);
            Assert.AreEqual(2, old.Seats[2].Hands[0].Cards.Count, "The seat that was kept is in the old save");
            Assert.AreEqual(tableId, Table.Recorder.TableId);
            Assert.IsEmpty(HeldSeats.Seats, "No seat is kept for the new game");
            Assert.AreEqual(2, guest.OnHost.HandCards.Count);
            Assert.IsEmpty(HandOf(guest.OnHost));

            // From before the guest knew about the restart
            typeof(CgsNetPlayer).GetMethod("EditHandServerRpc", Private)!.Invoke(guest.Own,
                new object[] { 0, hand[0], -1, 0, string.Empty, 0 });
            yield return new WaitForSeconds(0.5f);
            Assert.IsEmpty(HandOf(guest.OnHost), "A late change of the old hand is ignored");
        }

        [UnityTest]
        public IEnumerator TheHostDecidesWhoContinuesForSomeoneElse([Values("yes", "no", "close")] string answer)
        {
            yield return OpenHostedTable(true);
            var deck = Table.PlayAreaCardZone.GetComponentsInChildren<CardStack>().Single(s => s.Name == "Ben's deck");
            Guest guest = null;
            yield return Join("Ann", joined => guest = joined, false);
            yield return WaitUntil(() => IsAsking && guest.Own.IsWaiting, "The host is asked while the guest waits");
            Assert.IsFalse(CaptureTable().Seats.Any(seat => seat.Index == 1),
                "A guest without a seat is not saved");
            switch (answer)
            {
                case "yes":
                    Messenger.ChooseYes();
                    break;
                case "no":
                    Messenger.ChooseNo();
                    break;
                default:
                    Messenger.OkClose();
                    break;
            }

            yield return WaitUntil(() => guest.Own.HasKeptSeat != null && guest.OnHost.HandCards.Count > 0,
                "The guest gets a seat");
            Assert.AreEqual(answer == "yes", guest.Own.HasKeptSeat);
            Assert.AreEqual(answer == "yes" ? 2 : 1, guest.OnHost.SeatIndex);
            Assert.AreEqual(answer != "yes", HeldSeats.IsHeld(2));
            Assert.AreEqual(answer == "yes" ? guest.Manager.LocalClientId : NetworkManager.ServerClientId,
                deck.OwnerClientId);
            if (answer != "yes")
                yield break;
            Assert.AreEqual(7, guest.OnHost.Points);
            Assert.AreEqual(2, HandOf(guest.OnHost).Length);
            Assert.AreEqual(deck.NetworkObject, guest.OnHost.CurrentDeck);

            // From now on, this guest is the one who is recognized
            yield return WaitUntilGone(guest);
            yield return Join("Ann", joined => guest = joined);
            Assert.AreEqual(2, guest.OnHost.SeatIndex);
        }

        [UnityTest]
        public IEnumerator WaitingGuestsAreAskedAboutOneAtATimeAndCanLeave()
        {
            yield return OpenHostedTable(true);
            Guest first = null;
            Guest second = null;
            yield return Join("Ann", joined => first = joined, false);
            yield return WaitUntil(() => IsAsking, "The host is asked about the first guest");
            yield return Join("Cem", joined => second = joined, false);
            yield return WaitUntil(() => second.Own.IsWaiting, "The second guest waits");
            yield return WaitUntilGone(first);
            yield return WaitUntil(() => Table.SeatAsker == second.OnHost && IsAsking,
                "The question about the guest who left is replaced");
            Assert.IsTrue(HeldSeats.IsHeld(2));
            Messenger.ChooseYes();
            yield return WaitUntil(() => second.Own.HasKeptSeat == true, "The second guest gets the seat");
            Assert.AreEqual(2, second.OnHost.SeatIndex);
            Assert.IsFalse(Messenger.IsShowing);
        }

        [UnityTest]
        public IEnumerator SeatsAreKeptInAnyOrderButOnlyForThoseWhoPlayed()
        {
            yield return OpenHostedTable();
            Guest ben = null;
            Guest ann = null;
            Guest cem = null;
            yield return Join("Ben", joined => ben = joined);
            yield return Join("Ann", joined => ann = joined);
            yield return Join("Cem", joined => cem = joined);
            Assert.AreEqual(3, cem.OnHost.SeatIndex);
            ben.Own.RequestPointsUpdate(5);
            yield return Deal(ann, 1);
            var annId = ann.OnHost.NetworkObjectId;
            var key = typeof(CgsNetPlayer).GetField("_playerKey", Private)!;
            Assert.AreEqual(PlayerKey.For("Ann"), key.GetValue(ann.OnHost));
            Assert.IsNull(key.GetValue(ben.Manager.SpawnManager.SpawnedObjects[annId].GetComponent<CgsNetPlayer>()),
                "Other guests do not learn the key");

            yield return WaitUntilGone(ben);
            yield return WaitUntilGone(ann);
            yield return WaitUntilGone(cem);
            CollectionAssert.AreEqual(new[] { 1, 2 }, HeldSeats.Seats.Select(seat => seat.Index),
                "A guest who did nothing leaves no seat");

            yield return Join("Ann", joined => ann = joined);
            Assert.AreEqual(2, ann.OnHost.SeatIndex);
            yield return Join("Dan", joined => cem = joined, false);
            yield return WaitUntil(() => IsAsking, "The host is asked");
            Messenger.ChooseNo();
            yield return WaitUntil(() => cem.Own.HasKeptSeat == false, "Dan starts anew");
            Assert.AreEqual(3, cem.OnHost.SeatIndex, "Ben's seat is not given away");
            yield return Join("Ben", joined => ben = joined);
            Assert.AreEqual(1, ben.OnHost.SeatIndex);
            Assert.AreEqual(5, ben.OnHost.Points);

            var id = Table.Recorder.SessionId;
            CgsNetManager.Instance.Shutdown();
            yield return WaitUntil(() => !CgsNetManager.Instance.IsListening, "Hosting stops");
            var seats = Store.Read(id).Seats;
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, seats.Select(seat => seat.Index),
                "Stopping saves each seat once");
            Assert.AreEqual(5, seats[1].Points);
            Assert.AreEqual(1, seats[2].Hands.Single().Cards.Count);
        }

        [UnityTest]
        public IEnumerator APieceThatSomeoneElseTookStaysWithThem()
        {
            yield return OpenHostedTable();
            Guest ben = null;
            Guest ann = null;
            yield return Join("Ben", joined => ben = joined);
            yield return Join("Ann", joined => ann = joined);
            Die die = null;
            yield return AddDie(ben, added => die = added);
            yield return WaitUntilGone(ben);
            die.NetworkObject.ChangeOwnership(ann.Manager.LocalClientId);
            yield return Join("Ben", joined => ben = joined);
            Assert.IsTrue(ben.Own.HasKeptSeat);
            Assert.AreEqual(ann.Manager.LocalClientId, die.OwnerClientId);
            Assert.AreEqual(ann.OnHost.SeatIndex, CaptureTable().Dice.Single().OwnerSeat);
        }

        [Test]
        public void KeysDifferBetweenTablesAndPlayersButStayTheSame()
        {
            Assert.AreEqual(PlayerKey.For("table"), PlayerKey.For("table"));
            Assert.AreNotEqual(PlayerKey.For("table"), PlayerKey.For("another"));
            Assert.AreNotEqual(PlayerKey.For("secret", "table"), PlayerKey.For("another", "table"));
            Assert.IsEmpty(PlayerKey.For(string.Empty));
        }
    }
}
#endif
