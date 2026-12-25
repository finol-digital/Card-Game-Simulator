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
using Cgs.Play;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>
    /// Players see the cards that the others move. The other player runs in this process, so what they see shows on
    /// the same table as what the host sees.
    /// </summary>
    public class CardMotionNetworkTests : SoloTableTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        // Runs after everything else in a frame, also in batch mode, which never gets to WaitForEndOfFrame
        [DefaultExecutionOrder(32000)]
        private sealed class FrameEnd : MonoBehaviour
        {
            public Action Check { get; set; }

            private void LateUpdate() => Check?.Invoke();
        }

        private class JoinedPlayerHandler : INetworkPrefabInstanceHandler
        {
            public NetworkObject Prefab { get; set; }

            public NetworkObject Instantiate(ulong ownerClientId, Vector3 position, Quaternion rotation) =>
                Object.Instantiate(Prefab, position, rotation);

            public void Destroy(NetworkObject networkObject) => Object.Destroy(networkObject.gameObject);
        }

        private static PlayController Controller => PlayController.Instance;

        private static CgsNetPlayer Host => CgsNetManager.Instance.LocalPlayer;

        private static List<CardModel> HandCards => Controller.Drawer
            .GetCardZoneTransform(Controller.Drawer.SelectedHandIndex).GetComponentsInChildren<CardModel>().ToList();

        private static T Get<T>(object target, string field) =>
            (T)target.GetType().GetField(field, Private).GetValue(target);

        // The host's own cards never move to or from another player's hand
        private static bool IsToHand(CardFlight flight) => Get<CardFlightEnd>(flight, "_to").IsHidden;

        private static bool IsFromHand(CardFlight flight) => Get<CardFlightEnd>(flight, "_from").IsHidden;

        private bool IsForClient(CardFlight flight)
        {
            var card = Get<CardFlightEnd>(flight, "_to").Card;
            return IsToHand(flight) || IsFromHand(flight) || card != null && card.NetworkManager == Client;
        }

        private static CardFace FaceOf(CardFlight flight) => Get<CardFace>(flight, "_fromFace");

        private static Vector2 StartOf(CardFlight flight) => Get<CardPose>(flight, "_start").Position;

        private static IEnumerator WaitUntil(Func<bool> condition, string message)
        {
            for (var frame = 0; frame < TimeoutFrames && !condition(); frame++)
                yield return null;
            Assert.IsTrue(condition(), message);
        }

        private T Replica<T>(NetworkBehaviour original) where T : Component =>
            Client.SpawnManager.SpawnedObjects.TryGetValue(original.NetworkObjectId, out var replica)
                ? replica.GetComponent<T>()
                : null;

        private IEnumerator OpenSharedTable()
        {
            yield return OpenSoloTable();
            yield return WaitForHostedTable();
            yield return new WaitForSeconds(1);
            yield return WaitForCards();
            var isAnySeen = WatchFlights(_ => true);
            yield return JoinAsAnotherPlayer();
            yield return WaitUntil(() => Replica<CardStack>(Controller.CurrentDeckStack) != null, "The deck is shared");
            yield return new WaitForSeconds(CardArrivals.OthersWaitSeconds + 0.5f);
            Assert.IsFalse(isAnySeen(), "Joining does not replay what happened before");
        }

        // Checks every frame, since a flight can be over before a later check. Call the result to stop watching.
        private static Func<bool> WatchFlights(Func<CardFlight, bool> isWatched)
        {
            var isAnySeen = false;
            var frameEnd = new GameObject("Frame End").AddComponent<FrameEnd>();
            frameEnd.Check = () => isAnySeen |= CardFlight.Active.Any(isWatched);
            return () =>
            {
                Object.Destroy(frameEnd.gameObject);
                return isAnySeen;
            };
        }

        private static IEnumerator WaitForCards()
        {
            yield return WaitUntil(() => CardFlight.Active.Count == 0, "Every card arrives");
            Assert.IsEmpty(Object.FindObjectsByType<CardFlight>());
        }

        private static List<CardModel> HostCards(Component container) => container.GetComponentsInChildren<CardModel>()
            .Where(card => card.transform.parent == container.transform && card.NetworkManager == CgsNetManager.Instance)
            .ToList();

        private static IEnumerator AddTableCard(string cardId, Vector2 position, Action<CardModel> onAdded)
        {
            var before = HostCards(Controller.PlayAreaCardZone);
            Host.RequestNewCard(cardId, position, Quaternion.identity, false, false);
            yield return WaitUntil(() => HostCards(Controller.PlayAreaCardZone).Count > before.Count, "The card is made");
            yield return new WaitForSeconds(0.3f);
            onAdded(HostCards(Controller.PlayAreaCardZone).Except(before).Single());
        }

        [UnityTest]
        public IEnumerator OtherPlayersSeeCardsDealtToAHandButNotWhichCards([Values] bool isFaceup)
        {
            yield return OpenSharedTable();
            var deck = Controller.CurrentDeckStack;
            deck.IsTopFaceup = isFaceup;
            yield return new WaitForSeconds(0.5f);

            Controller.DealHand(3);
            yield return WaitUntil(() => CardFlight.Active.Count(IsToHand) == 3, "The other player sees every card");
            foreach (var flight in CardFlight.Active.Where(IsToHand))
            {
                Assert.Less(Vector2.Distance(deck.transform.position, StartOf(flight)), 1f);
                Assert.IsNull(FaceOf(flight).Card, "The other player is not told which card it is");
                Assert.IsEmpty(FaceOf(flight).BackFaceId);
            }

            yield return WaitForCards();
        }

        [UnityTest]
        public IEnumerator OtherPlayersSeeCardsMovedWithTheMenu()
        {
            yield return OpenSharedTable();
            var row = (CardZone)Controller.CreateZone(new GamePlayZoneParams
            {
                Type = nameof(GamePlayZoneType.Horizontal), Name = "Row", Position = new Vector2(0, 700),
                Rotation = Quaternion.identity, Size = new Vector2(800, 400), Face = nameof(FacePreference.Any),
                Action = string.Empty
            });
            yield return WaitUntil(() => Replica<CardZone>(row) != null, "The row is shared");

            var handCard = HandCards[0];
            var id = handCard.Id;
            Host.RequestHandMove(0, 0, id, false, Controller, handCard);
            yield return WaitUntil(() => CardFlight.Active.Any(IsFromHand), "The card comes out of the hand");
            var flight = CardFlight.Active.Single(IsFromHand);
            Assert.IsNull(FaceOf(flight).Card, "Nobody could see the card in the hand");
            Assert.AreSame(Client, Get<CardFlightEnd>(flight, "_to").Card.NetworkManager);
            yield return WaitForCards();

            // Faceup on the table before and after, so there is nothing to hide
            var tableCard = HostCards(Controller.PlayAreaCardZone).Single();
            Host.RequestTableMove(tableCard, row);
            yield return WaitUntil(() => CardFlight.Active.Count(IsForClient) == 1, "The card moves to the row");
            Assert.AreEqual(id, FaceOf(CardFlight.Active.Single(IsForClient)).Card?.Id);
            yield return WaitForCards();
            Assert.IsEmpty(HostCards(Controller.PlayAreaCardZone));
            var rowCard = HostCards(row).Single();
            Assert.AreEqual(id, rowCard.Id);

            Host.RequestTableMove(rowCard, Controller.Drawer);
            yield return WaitUntil(() => CardFlight.Active.Any(IsToHand), "The card moves to the hand");
            Assert.IsNull(FaceOf(CardFlight.Active.Single(IsToHand)).Card);
            yield return WaitForCards();
            Assert.AreEqual(id, HandCards[0].Id);
            Assert.IsEmpty(HostCards(row));
        }

        [UnityTest]
        public IEnumerator AJoinedPlayerPlaysSeveralCardsFromOneStack()
        {
            yield return OpenSharedTable();
            var prefab = new GameObject("Joined player").AddComponent<NetworkObject>();
            prefab.gameObject.AddComponent<GameContentNetworkTestPlayer>();
            typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic |
                                                                 BindingFlags.Public).SetValue(prefab, 987654321u);
            // The table is already hosted, so it is too late to register a prefab
            Client.PrefabHandler.AddHandler(987654321u, new JoinedPlayerHandler { Prefab = prefab });
            var hostSide = Object.Instantiate(prefab);
            hostSide.SpawnWithOwnership(Client.LocalClientId);
            var deck = Controller.CurrentDeckStack;
            yield return WaitUntil(() => Client.SpawnManager.SpawnedObjects.ContainsKey(hostSide.NetworkObjectId),
                "The joined player has a player object");
            var joined = Client.SpawnManager.SpawnedObjects[hostSide.NetworkObjectId].GetComponent<CgsNetPlayer>();
            Assert.IsTrue(joined.IsOwner && !joined.IsServer);

            var replica = Replica<CardStack>(deck);
            var expected = deck.Cards.Select(card => card.Id).ToList();
            var plays = new[] { 9, 5, 2 }.Select((index, i) => new StackCardPlay
            {
                Index = index, CardId = expected[index], Position = new Vector2(-400 + 400 * i, -300)
            }).ToArray();
            joined.RequestPlayStackCards(replica, plays);
            var playedIds = plays.Select(played => played.CardId.ToString()).ToList();
            foreach (var index in plays.Select(played => played.Index))
                expected.RemoveAt(index);
            yield return WaitUntil(() => HostCards(Controller.PlayAreaCardZone).Count == 3, "Every card is played");
            CollectionAssert.AreEquivalent(playedIds, HostCards(Controller.PlayAreaCardZone).Select(card => card.Id));
            CollectionAssert.AreEqual(expected, deck.Cards.Select(card => card.Id), "Exactly these cards left the deck");
            // Three for the player who plays them, and three for the host
            yield return WaitUntil(() => CardFlight.Active.Count == 6, "Both players see each card move once");
            yield return WaitForCards();

            // Another player has changed the deck, so the card is no longer where the request says
            var moved = deck.Cards[4].Id;
            expected.Remove(moved);
            var play = new StackCardPlay { Index = 0, CardId = moved, Position = new Vector2(400, 300) };
            var request = typeof(CgsNetPlayer).GetMethod("PlayStackCardsServerRpc", Private);
            var source = new NetworkObjectReference(replica.NetworkObject);
            request.Invoke(joined, new object[] { source, new[] { play } });
            yield return WaitUntil(() => HostCards(Controller.PlayAreaCardZone).Count == 4, "The card is found");
            Assert.IsTrue(HostCards(Controller.PlayAreaCardZone).Any(card => card.Id == moved));
            CollectionAssert.AreEqual(expected, deck.Cards.Select(card => card.Id));
            yield return new WaitForSeconds(0.5f);
            yield return WaitForCards();

            // It is gone now, so the other card is not played either
            var other = new StackCardPlay { Index = 1, CardId = deck.Cards[1].Id, Position = new Vector2(0, 300) };
            var isAnySeen = WatchFlights(_ => true);
            request.Invoke(joined, new object[] { source, new[] { other, play } });
            yield return new WaitForSeconds(CardArrivals.OthersWaitSeconds + 0.5f);
            CollectionAssert.AreEqual(expected, deck.Cards.Select(card => card.Id));
            Assert.AreEqual(4, HostCards(Controller.PlayAreaCardZone).Count);
            Assert.IsFalse(isAnySeen(), "Nothing moves if the server refuses");
            Object.Destroy(prefab.gameObject);
        }

        [UnityTest]
        public IEnumerator ACardTakenFromTheTableMovesToTheHandForTheOthers()
        {
            yield return OpenSharedTable();
            CardModel tableCard = null;
            yield return AddTableCard(Controller.CurrentDeckStack.Cards[0].Id, new Vector2(-300, 100),
                card => tableCard = card);
            var from = (Vector2)tableCard.transform.position;

            // So fast that the others never see it being dragged
            var slot = (Vector2)HandCards[0].transform.position;
            var eventData = BeginDrag(tableCard, Vector2.zero);
            eventData.position = slot;
            Hover(eventData, TopHit(eventData));
            ExecuteEvents.Execute(eventData.pointerDrag, eventData, ExecuteEvents.dragHandler);
            Drop(eventData);
            yield return WaitUntil(() => CardFlight.Active.Any(IsToHand), "The others see it move to the hand");
            var flight = CardFlight.Active.Single(IsToHand);
            // The last place that was shared, a moment after it was lifted
            Assert.Less(Vector2.Distance(from, StartOf(flight)), 50f);
            Assert.IsNull(FaceOf(flight).Card);
            yield return WaitForCards();

            // Between hands, the card was never on the table
            Controller.Drawer.AddTab();
            yield return WaitUntil(() => Host.HandCards.Count == 2, "There is another hand");
            Controller.Drawer.SelectTab(0);
            yield return new WaitForSeconds(0.5f);
            var handCard = HandCards[0];
            var movedId = handCard.Id;
            var counts = Host.HandCards.Select(hand => hand.Count).ToList();
            eventData = BeginDrag(handCard, Vector2.zero);
            yield return DragTo(eventData, Controller.PlayAreaCardZone.transform.position);
            Assert.IsNotNull(CardModel.GetPointerDrag(eventData));
            var isAnnounced = WatchFlights(IsToHand);
            var tab = Controller.Drawer.GetComponentsInChildren<Toggle>().Single(toggle =>
                toggle.TryGetComponent<CardDropArea>(out var area) && area.Index == 1);
            yield return DragTo(eventData, tab.transform.position);
            Drop(eventData);
            yield return WaitUntil(() => Host.HandCards[1].Count == counts[1] + 1, "The card is in the other hand");
            Assert.AreEqual(movedId, Host.HandCards[1][^1].Id);
            Assert.AreEqual(counts[0] - 1, Host.HandCards[0].Count);
            yield return new WaitForSeconds(1);
            Assert.IsFalse(isAnnounced(), "Nothing is announced");
        }

        [UnityTest]
        public IEnumerator OtherPlayersSeeCardsAndStacksJoinAStack()
        {
            yield return OpenSharedTable();
            var deck = Controller.CurrentDeckStack;
            var count = deck.Cards.Count;
            var ids = deck.Cards.Take(3).Select(card => card.Id).ToList();

            // The player who moves it and the other player each see it once, from the same place
            IEnumerator AssertBothSeeOne(Vector2 from, string message)
            {
                yield return WaitUntil(() => CardFlight.Active.Count == 2, message);
                foreach (var flight in CardFlight.Active)
                    Assert.Less(Vector2.Distance(from, StartOf(flight)), 1f);
                yield return WaitForCards();
            }

            CardModel card = null;
            yield return AddTableCard(ids[0], new Vector2(-600, 300), added => card = added);
            var start = (Vector2)card.transform.position;
            deck.OnDrop(card);
            yield return AssertBothSeeOne(start, "A card joins the deck");
            Assert.AreEqual(count + 1, deck.Cards.Count);

            CardModel target = null;
            yield return AddTableCard(ids[1], new Vector2(-600, 300), added => target = added);
            yield return AddTableCard(ids[2], new Vector2(-100, 300), added => card = added);
            start = card.transform.position;
            target.OnDrop(card);
            yield return AssertBothSeeOne(start, "Two cards make a stack");
            var stack = Object.FindObjectsByType<CardStack>().Single(other =>
                other.NetworkManager == CgsNetManager.Instance && other != deck);
            Assert.AreEqual(2, stack.Cards.Count);
            Assert.IsEmpty(HostCards(Controller.PlayAreaCardZone));

            start = stack.transform.position;
            stack.OnDrop(deck);
            yield return AssertBothSeeOne(start, "One card stands for a stack");
            Assert.AreEqual(count + 3, deck.Cards.Count);
        }

        [UnityTest]
        public IEnumerator ADroppedCardStaysVisibleWhileItIsReplaced()
        {
            yield return OpenSharedTable();
            var handCard = HandCards[0];
            var id = handCard.Id;
            var target = (Vector2)Controller.PlayAreaCardZone.transform.position + new Vector2(-150, 60);
            var eventData = BeginDrag(handCard, Vector2.zero);
            yield return DragTo(eventData, target);
            yield return DragTo(eventData, target);
            var dragged = CardModel.GetPointerDrag(eventData);
            Drop(eventData);

            var isReplaced = false;
            var counts = new List<int>();
            var frameEnd = new GameObject("Frame End").AddComponent<FrameEnd>();
            // What is on the screen for the host, just before it is drawn
            frameEnd.Check = () =>
            {
                var isDraggedVisible = dragged != null && dragged.gameObject.activeInHierarchy;
                var standIns = Object.FindObjectsByType<CardArt>().Count(art => art.name == "Dropped Card");
                var replacements = HostCards(Controller.PlayAreaCardZone)
                    .Where(card => card != dragged && card.GetComponent<CanvasGroup>().alpha > 0.9f).ToList();
                counts.Add((isDraggedVisible ? 1 : 0) + standIns + replacements.Count);
                isReplaced |= replacements.Count == 1;
            };
            yield return new WaitForSeconds(1.5f);
            Object.Destroy(frameEnd.gameObject);
            Assert.IsNotEmpty(counts);
            Assert.IsTrue(counts.All(count => count == 1),
                $"The card is visible exactly once in every frame: {string.Join(" ", counts)}");
            Assert.IsTrue(isReplaced);
            var replacement = HostCards(Controller.PlayAreaCardZone).Single();
            Assert.AreEqual(id, replacement.Id);
            Assert.IsTrue(replacement.IsSpawned);
        }

        [UnityTest]
        public IEnumerator CardsAndTheirOriginsMatchInEitherOrder()
        {
            yield return OpenSharedTable();
            var arrivals = Controller.Arrivals;
            var network = CgsNetManager.Instance;
            var from = CardFlightEnd.OnTable(new Vector2(-500, 0), Quaternion.identity);
            var to = CardFlightEnd.OnTable(new Vector2(500, 0), Quaternion.identity);
            var back = CardFace.Back(string.Empty);
            CardModel card = null;
            yield return AddTableCard(Controller.CurrentDeckStack.Cards[0].Id, Vector2.zero, added => card = added);

            var first = new CardOperation(77, 1);
            arrivals.ExpectOther(network, first, from, back, to, 0);
            Assert.IsEmpty(CardFlight.Active);
            arrivals.OnCardReady(card, first);
            Assert.IsTrue(card.IsArriving);
            card.FinishArriving();
            arrivals.OnCardReady(card, first);
            arrivals.ExpectOther(network, first, from, back, to, 0);
            Assert.IsTrue(card.IsArriving);
            card.FinishArriving();

            // The card never comes
            arrivals.ExpectOther(network, new CardOperation(77, 2), from, back, to, 0);
            yield return new WaitForSecondsRealtime(CardArrivals.OthersWaitSeconds - 0.3f);
            Assert.IsEmpty(CardFlight.Active);
            yield return WaitUntil(() => CardFlight.Active.Count == 1, "It is shown without the card");
            arrivals.OnCardReady(card, new CardOperation(77, 2));
            Assert.IsTrue(card.IsArriving, "The card comes after all, and is not shown twice");
            Assert.AreEqual(1, CardFlight.Active.Count);
            yield return WaitForCards();
            Assert.IsFalse(card.IsArriving);
            Assert.AreEqual(1f, card.GetComponent<CanvasGroup>().alpha, "The card is fully visible again");

            // The replacement of a dropped card never comes, and then it does
            var late = new CardOperation(77, 3);
            var art = CardArt.Create("Dropped Card", Controller.PlayAreaCardZone.transform, CardArt.CardSize);
            arrivals.AddStandIn(network, late, art);
            yield return new WaitForSecondsRealtime(CardArrivals.OwnWaitSeconds - 0.5f);
            Assert.IsTrue(art != null, "The card shows while it can still come");
            yield return new WaitForSecondsRealtime(1);
            Assert.IsTrue(art == null, "The card does not show forever");
            arrivals.OnCardReady(card, late);
            Assert.IsEmpty(CardFlight.Active, "A late card just appears");

            // Leaving the table
            art = CardArt.Create("Dropped Card", Controller.PlayAreaCardZone.transform, CardArt.CardSize);
            arrivals.AddStandIn(network, new CardOperation(77, 4), art);
            arrivals.ExpectOther(network, new CardOperation(77, 5), from, back, to, 0);
            Controller.DealHand(3);
            yield return WaitUntil(() => CardFlight.Active.Count > 0, "Cards move");
            CgsNetManager.Instance.Stop();
            yield return null;
            yield return null;
            Assert.IsTrue(art == null);
            Assert.IsEmpty(Object.FindObjectsByType<CardFlight>());
            yield return new WaitForSecondsRealtime(CardArrivals.OthersWaitSeconds + 0.2f);
            Assert.IsEmpty(Object.FindObjectsByType<CardFlight>(), "Nothing is left to show");
        }

        [UnityTest]
        public IEnumerator AnnouncedMotionsAreCheckedAndKeepSecrets()
        {
            yield return OpenSharedTable();
            var deck = Controller.CurrentDeckStack;
            CardModel card = null;
            yield return AddTableCard(deck.Cards[0].Id, new Vector2(-300, 100), added => card = added);
            var from = CardMotionEnd.Of(card);
            var to = CardMotionEnd.Of(deck);
            var isAnnounced = false;
            IEnumerator Announce(CgsNetPlayable source, CardMotionEnd start, CardMotionEnd end, CgsNetPlayable target)
            {
                Host.AnnounceMotion(source, start, end, target);
                isAnnounced = false;
                for (var time = 0f; time < 0.4f && !isAnnounced; time += Time.deltaTime)
                {
                    yield return null;
                    isAnnounced = CardFlight.Active.Count > 0;
                }
            }

            foreach (var position in new[] { new Vector2(float.NaN, 0), new Vector2(0, float.PositiveInfinity), new Vector2(1e6f, 0) })
            {
                yield return Announce(card, new CardMotionEnd { Position = position }, to, deck);
                Assert.IsFalse(isAnnounced, "A place that is not on the table is refused");
            }

            yield return Announce(card, from, to, deck);
            Assert.IsTrue(isAnnounced);
            Assert.IsNull(FaceOf(CardFlight.Active[0]).Card, "The card ends up facedown");
            yield return WaitForCards();

            deck.IsTopFaceup = true;
            yield return new WaitForSeconds(0.3f);
            yield return Announce(card, from, to, deck);
            Assert.AreEqual(card.Id, FaceOf(CardFlight.Active[0]).Card?.Id, "Everyone saw it before and after");
            yield return WaitForCards();

            yield return Announce(null, from, to, deck);
            Assert.IsTrue(isAnnounced);
            Assert.IsNull(FaceOf(CardFlight.Active[0]).Card, "The server no longer knows what it was");
            yield return WaitForCards();

            yield return Announce(card, from, CardMotionEnd.Hand, null);
            Assert.IsNull(FaceOf(CardFlight.Active[0]).Card, "Hands are secret");
            yield return WaitForCards();

            // The other face of a double-faced card is a card too
            var game = CardGameManager.Current;
            var front = new UnityCard(game, "front", "Front", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false, true, "back");
            game.Add(front, false);
            game.Add(new UnityCard(game, "back", "Back", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false, true, "front"), false);
            var motion = CardMotion.Of(front, false, from, to);
            Assert.IsTrue(motion.IsFacedown);
            Assert.IsEmpty(motion.ArtId.ToString());
        }

        [UnityTest]
        public IEnumerator EachPlayersHandIsAtTheirSideOfTheTable()
        {
            yield return OpenSoloTable();
            yield return WaitForHostedTable();
            var game = CardGameManager.Current;
            var rotations = typeof(UnityCardGame).GetProperty(nameof(UnityCardGame.GamePlayPlayerRotations));
            rotations.SetValue(game, new List<float> { 0, 90, 180, 270 });
            var seat = Get<NetworkVariable<int>>(Host, "_seatIndex");
            var table = Controller.PlayAreaCardZone.transform;
            for (var i = 0; i < 4; i++)
            {
                seat.Value = i;
                // As this player sees their own table
                Controller.PlayArea.CurrentRotation = i * 90;
                Assert.IsTrue(CardFlightEnd.AtHandOf(Host).TryGetPose(out var pose));
                var direction = ((Vector2)(pose.Position - table.position)).normalized;
                Assert.Less(Vector2.Distance(Vector2.down, direction), 0.01f, $"Seat {i} is at the bottom");
                Assert.Less(Quaternion.Angle(Quaternion.identity, pose.Rotation), 1f);

                // As the others see it, however they have turned their view
                var onTable = (Vector2)table.InverseTransformPoint(pose.Position);
                Controller.PlayArea.CurrentRotation = 45;
                Assert.IsTrue(CardFlightEnd.AtHandOf(Host).TryGetPose(out pose));
                Assert.Less(Vector2.Distance(onTable, table.InverseTransformPoint(pose.Position)), 1f);
                var half = new Vector2(game.PlayMatSize.X, game.PlayMatSize.Y) * CardGameManager.PixelsPerInch / 2;
                Assert.IsTrue(Mathf.Abs(Mathf.Abs(onTable.x) - half.x) < 1 || Mathf.Abs(Mathf.Abs(onTable.y) - half.y) < 1,
                    "It is on the edge of the table");
            }

            rotations.SetValue(game, new List<float>());
            Assert.IsTrue(CardFlightEnd.AtHandOf(Host).TryGetPose(out var bottom));
            Assert.Less(((Vector2)table.InverseTransformPoint(bottom.Position)).normalized.y, -0.99f);
        }

        [TearDown]
        public void ResetTime() => Time.captureDeltaTime = 0;

        [UnityTest]
        public IEnumerator PiecesThatOthersMoveDoNotJump()
        {
            yield return OpenSharedTable();
            var deck = Controller.CurrentDeckStack;
            var replica = Replica<CardStack>(deck);
            var start = (Vector2)replica.transform.localPosition;
            var target = start + new Vector2(-400, 0);
            // One slow frame would be longer than the whole move
            Time.captureDeltaTime = 1 / 60f;
            deck.Position = target;
            yield return WaitUntil(() => replica.Position == target, "The other player gets the position");
            var isBetween = false;
            for (var time = 0f; time < 0.5f; time += Time.deltaTime)
            {
                var x = replica.transform.localPosition.x;
                isBetween |= x < start.x - 1 && x > target.x + 1;
                yield return null;
            }

            Assert.IsTrue(isBetween, "The stack moves there");
            Assert.Less(Vector2.Distance(target, replica.transform.localPosition), 1f);
        }

        [UnityTest]
        public IEnumerator APieceEndsUpWhereItsOwnerSeesItIfSomeoneElseMovesIt()
        {
            yield return OpenSharedTable();
            var deck = Controller.CurrentDeckStack;
            var replica = Replica<CardStack>(deck);
            deck.NetworkObject.ChangeOwnership(Client.LocalClientId);
            yield return WaitUntil(() => replica.IsOwner, "The other player holds the deck");

            var requested = deck.Position + new Vector2(-400, 0);
            replica.Position = requested;
            yield return WaitUntil(() => deck.Position == requested, "The host sees it move");
            // Not from the owner, and soon after they moved it
            var final = requested + new Vector2(0, 200);
            deck.Position = final;
            yield return WaitUntil(() => replica.Position == final, "The new position arrives");
            yield return WaitUntil(() => Vector2.Distance(final, replica.transform.localPosition) < 1f &&
                                         Vector2.Distance(final, deck.transform.localPosition) < 1f,
                "Both players see it in the same place");
        }

        [UnityTest]
        public IEnumerator AMovedCardLeavesTheHandWhateverArrivesFirst([Values] bool isAccepted,
            [Values] bool isListFirst, [Values] bool isOtherChangeBetween)
        {
            yield return OpenSoloTable();
            yield return WaitForHostedTable();
            yield return new WaitForSeconds(1);
            var deck = Controller.CurrentDeckStack;
            var (a, b, c) = (deck.Cards[0].Id, deck.Cards[1].Id, deck.Cards[2].Id);
            var hands = Get<NetworkList<CgsNetStringList>>(Host, "_handCards");
            void SetHand(params string[] ids) =>
                hands[0] = CgsNetStringList.Of(ids.Select(id => (CgsNetString)id));
            SetHand(a, b, a, c);
            yield return null;
            yield return null;
            var cards = HandCards;
            CollectionAssert.AreEqual(new[] { a, b, a, c }, cards.Select(card => card.Id));

            // The server's side of moving the first copy, one step at a time
            var move = cards[0];
            var result = typeof(CgsNetPlayer).GetMethod("MoveResultClientRpc", Private);
            var operation = Get<int>(Host, "_lastOperation") + 1;
            typeof(CgsNetPlayer).GetField("_lastOperation", Private).SetValue(Host, operation);
            var pendingType = typeof(CgsNetPlayer).GetNestedType("PendingMove", BindingFlags.NonPublic);
            var pending = Activator.CreateInstance(pendingType);
            pendingType.GetField("Model").SetValue(pending, move);
            Get<IDictionary>(Host, "_pendingMoves").Add(operation, pending);
            move.SetMovePending(true);
            void SendResult() => result.Invoke(Host,
                new object[] { operation, isAccepted, Host.OwnerClientRpcParams });
            void SendList()
            {
                if (isAccepted)
                    SetHand(isOtherChangeBetween ? new[] { b, a } : new[] { b, a, c });
            }

            if (isOtherChangeBetween)
                SetHand(a, b, a);
            yield return null;
            if (isListFirst)
                SendList();
            else
                SendResult();
            yield return null;
            yield return null;
            if (isListFirst)
                SendResult();
            else
                SendList();
            yield return new WaitForSeconds(0.3f);

            var expected = isAccepted ? new List<string> { b, a } : new List<string> { a, b, a };
            if (!isOtherChangeBetween)
                expected.Add(c);
            CollectionAssert.AreEqual(expected, HandCards.Select(card => card.Id));
            CollectionAssert.AreEqual(expected, Host.HandCards[0].Select(card => card.Id));
            Assert.IsFalse(HandCards.Any(card => card.IsMovePending), "No card stays locked");
            Assert.AreEqual(isAccepted, move == null, "The moved card is the one that leaves");
            Assert.IsTrue(cards[1] != null, "The other cards stay");
            Assert.IsTrue(cards[2] != null, "The other copy stays");
            CollectionAssert.IsSubsetOf(HandCards, cards);
        }

        [UnityTest]
        public IEnumerator APlaceHolderInAStackViewerStaysWhenTheStackChanges()
        {
            yield return OpenSoloTable();
            yield return WaitForHostedTable();
            yield return new WaitForSeconds(1);
            var deck = Controller.CurrentDeckStack;
            deck.View();
            yield return null;
            yield return null;
            Assert.IsTrue(deck.Viewer.TryGetRow(null, out var row));
            var handCard = HandCards[0];
            var id = handCard.Id;
            var count = deck.Cards.Count;
            var eventData = BeginDrag(handCard, Vector2.zero);
            var visible = row.GetComponentsInChildren<CardModel>()[1].transform.position;
            yield return DragTo(eventData, visible);
            var dragged = CardModel.GetPointerDrag(eventData);
            Assert.AreSame(row, dragged.PlaceHolderCardZone);
            var placeHolder = dragged.PlaceHolder;

            deck.OwnerRemoveAt(0);
            yield return null;
            Assert.IsTrue(placeHolder != null && placeHolder.parent == row.transform, "The placeholder stays");
            Drop(eventData);
            yield return WaitUntil(() => deck.Cards.Count == count, "The card joins the stack");
            Assert.IsTrue(deck.Cards.Any(card => card.Id == id));
            yield return new WaitForSeconds(0.5f);
            CollectionAssert.AreEqual(deck.Cards.Reverse().Select(card => card.Id),
                row.GetComponentsInChildren<CardModel>().Select(card => card.Id));
        }
    }
}
#endif
