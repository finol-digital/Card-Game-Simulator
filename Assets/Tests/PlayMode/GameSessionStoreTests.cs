/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cgs.GameContent;
using Cgs.Play.Sessions;
using FinolDigital.Cgs.Json.Unity;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Tests.PlayMode
{
    /// <summary>The form of saved sessions, and keeping the last complete save whatever happens while saving.</summary>
    public class GameSessionStoreTests
    {
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Application.temporaryCachePath, "sessions-" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        private static GameSession Create(string id, int points = 0, long sequence = 1) => new()
        {
            Id = id, TableId = "table", GameId = "game", Sequence = sequence,
            SavedAt = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(sequence),
            Seats = { new SessionSeat { Name = "Ana", Points = points } },
            Dice = { new SessionDie { Max = 6, Value = 3 } }
        };

        private static int PointsOf(GameSession session) => session.Seats.Single().Points;

        private static GameSession CreateFull() => new()
        {
            Id = "full", TableId = "table", Sequence = 7, GameId = "game@example.com", AppVersion = "1.0",
            SavedAt = new DateTime(2027, 1, 2, 3, 4, 5, DateTimeKind.Utc), SoloDeckLoads = 2,
            Seats =
            {
                new SessionSeat
                {
                    Index = 1, PlayerKey = "key", Name = "Ana", Points = 20, CurrentDeck = 0, CurrentHand = 1,
                    IsDeckShared = true,
                    Hands =
                    {
                        new SessionHand { Name = "Hand", Cards = { "a", "a", "b" } },
                        new SessionHand { Name = "Drawer" }
                    }
                }
            },
            Boards = { new SessionBoard { Id = "board", X = 1, Width = 2, Height = 3 } },
            Stacks =
            {
                new SessionStack
                {
                    Name = "Deck", Label = new GameContentLabel { Kind = "authoredDeck", Key = "Deck" },
                    Cards = { "c", "d" }, IsTopFaceup = true, IsDeckShared = true, X = -1.5f, Y = 2.25f, Rotation = 90,
                    Order = 1, OwnerSeat = 1
                }
            },
            Cards =
            {
                new SessionCard
                {
                    Id = "e", IsFacedown = true, IsShared = true,
                    Zone = new SessionZonePlace { Index = 2, Type = "Horizontal", Name = "Row", Place = 3, Rotation = 90 }
                }
            },
            Dice = { new SessionDie { Max = 20, Value = 7, Color = "FF0000" } },
            Counters = { new SessionCounter { Value = 4, Color = "00FF00" } }
        };

        [Test]
        public void ASessionIsTheSameAfterBeingSavedAndRead()
        {
            var session = CreateFull();
            new GameSessionStore(_directory).Write(session);
            Assert.AreEqual(session.ToJson(), new GameSessionStore(_directory).Read(session.Id).ToJson());
        }

#if UNITY_EDITOR
        [Test]
        public void TheDocumentedExampleCanBeLoaded()
        {
            var text = File.ReadAllText("developer-docs/saved-sessions.md");
            var start = text.IndexOf("```json", StringComparison.Ordinal) + "```json".Length;
            var example = text.Substring(start, text.IndexOf("```", start, StringComparison.Ordinal) - start);
            var session = GameSession.FromJson(example);
            Assert.IsTrue(JToken.DeepEquals(Normalize(JObject.Parse(example)),
                Normalize(JObject.Parse(session.ToJson()))), "Every field of the example is known");
        }

        // Numbers can be written with or without a decimal point
        private static JToken Normalize(JToken token) => token switch
        {
            JObject fields => new JObject(fields.Properties().OrderBy(field => field.Name, StringComparer.Ordinal)
                .Select(field => new JProperty(field.Name, Normalize(field.Value)))),
            JArray items => new JArray(items.Select(Normalize)),
            { Type: JTokenType.Integer } => new JValue((double)token),
            _ => token
        };
#endif

        [Test]
        public void FieldsThatAreNotKnownAreIgnored()
        {
            var json = JObject.Parse(CreateFull().ToJson());
            json["addedLater"] = new JObject { ["value"] = 1 };
            json["cards"]![0]!["addedLater"] = "value";
            Assert.AreEqual(CreateFull().ToJson(), GameSession.FromJson(json.ToString()).ToJson());
        }

        [Test]
        public void MissingListsAreEmpty()
        {
            var session = GameSession.FromJson("{\"version\":1,\"id\":\"a\",\"seats\":[{\"hands\":null},null],\"cards\":null}");
            Assert.IsTrue(session.IsEmpty);
            Assert.AreEqual(1, session.Seats.Count);
            Assert.IsEmpty(session.Seats[0].Hands);
        }

        [Test]
        public void ASessionFromANewerVersionIsNotLoadedOrRemoved()
        {
            var store = new GameSessionStore(_directory);
            store.Write(Create("newer"));
            var path = Path.Combine(_directory, "newer.a.json");
            File.WriteAllText(path, "{\"version\":2,\"id\":\"newer\",\"seats\":\"another form\"}");
            for (var i = 0; i < GameSessionStore.MaxSessions + 1; i++)
                store.Write(Create("session" + i, sequence: i + 10));
            store.Prune();

            Assert.IsNull(store.Read("newer"));
            Assert.IsTrue(File.Exists(path), "A session from a newer version is kept");
            Assert.AreEqual(GameSessionStore.MaxSessions, store.List().Count, "It does not count toward the limit");
        }

        [Test]
        public void ASessionWithOneSaveFromANewerVersionIsNotLoadedOrRemoved()
        {
            var store = new GameSessionStore(_directory);
            store.Write(Create("mixed", sequence: 10));
            var older = Path.Combine(_directory, "mixed.a.json");
            var newer = Path.Combine(_directory, "mixed.b.json");
            File.WriteAllText(newer, "{\"version\":2,\"id\":\"mixed\",\"sequence\":11}");
            for (var i = 0; i < GameSessionStore.MaxSessions + 1; i++)
                store.Write(Create("session" + i, sequence: i + 1));
            store.Prune();

            Assert.IsNull(store.Read("mixed"), "Continuing from the older save would overwrite the newer one");
            Assert.IsFalse(store.List().Any(session => session.Id == "mixed"));
            Assert.IsTrue(File.Exists(older));
            Assert.IsTrue(File.Exists(newer));
        }

        [Test]
        public void TheOriginalOfAKeptSessionIsNotRemoved()
        {
            var store = new GameSessionStore(_directory);
            for (var i = 0; i < GameSessionStore.MaxSessions; i++)
                store.Write(Create("session" + i, sequence: i + 1));
            var continued = Create("continued", sequence: 100);
            continued.OriginalId = "session0";
            store.Write(continued);
            store.Prune();
            Assert.IsNotNull(store.Read("session0"), "The oldest session was continued without what is missing");
            Assert.AreEqual(GameSessionStore.MaxSessions + 1, store.List().Count);

            for (var i = 0; i < GameSessionStore.MaxSessions; i++)
                store.Write(Create("later" + i, sequence: 200 + i));
            store.Prune();
            Assert.IsNull(store.Read("continued"));
            Assert.IsNull(store.Read("session0"), "It is only kept for as long as the session that continued it");
        }

        [Test]
        public void TheNewestSaveIsReadAndTheLastSessionIsFirst()
        {
            var store = new GameSessionStore(_directory);
            for (var i = 1; i <= 5; i++)
            {
                store.Write(Create("first", i, i));
                Assert.AreEqual(i, PointsOf(store.Read("first")));
            }

            store.Write(Create("second", sequence: 9));
            CollectionAssert.AreEqual(new[] { "second", "first" }, store.List().Select(session => session.Id));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(40)]
        public void AnInterruptedSaveLeavesTheOneBeforeIt(int writtenLength)
        {
            new GameSessionStore(_directory).Write(Create("session", 1));
            new GameSessionStore(_directory).Write(Create("session", 2, 2));

            // Interrupted again right after recovering, the recovered save must still be there
            for (var i = 0; i < 3; i++)
            {
                var interrupted = new GameSessionStore(_directory, (path, text) =>
                {
                    File.WriteAllText(path, text.Substring(0, writtenLength));
                    throw new IOException("Interrupted");
                });
                Assert.Throws<IOException>(() => interrupted.Write(Create("session", 3, 3)));
                Assert.AreEqual(2, PointsOf(new GameSessionStore(_directory).Read("session")));
            }

            new GameSessionStore(_directory).Write(Create("session", 4, 4));
            Assert.AreEqual(4, PointsOf(new GameSessionStore(_directory).Read("session")));
        }

        [Test]
        public void ASessionWithOnlyDamagedSavesIsNotListed()
        {
            var store = new GameSessionStore(_directory);
            store.Write(Create("good"));
            store.Write(Create("bad", sequence: 2));
            store.Write(Create("bad", sequence: 3));
            foreach (var path in Directory.GetFiles(_directory, "bad*"))
                File.WriteAllText(path, "{\"version\":1,\"id\":\"ba");

            Assert.IsNull(store.Read("bad"));
            Assert.AreEqual("good", store.List().Single().Id);
        }

        [Test]
        public void OnlyTheSessionsSavedLongestAgoAreRemoved()
        {
            var store = new GameSessionStore(_directory);
            for (var i = 0; i < GameSessionStore.MaxSessions + 2; i++)
            {
                store.Write(Create("session" + i, sequence: i + 1));
                store.Write(Create("session" + i, sequence: i + 1));
            }

            store.Prune();
            CollectionAssert.AreEqual(Enumerable.Range(2, GameSessionStore.MaxSessions).Reverse().Select(i => "session" + i),
                store.List().Select(session => session.Id));
            Assert.AreEqual(GameSessionStore.MaxSessions * 2, Directory.GetFiles(_directory).Length);
        }

        [Test]
        public void AFolderThatDoesNotExistHasNoSessions()
        {
            Assert.IsEmpty(new GameSessionStore(_directory).List());
            Assert.IsNull(new GameSessionStore(_directory).Read("session"));
            Assert.IsFalse(Directory.Exists(_directory));
        }

        [Test]
        public void AnUnchangedTableIsNotSavedAgain()
        {
            var saves = 0;
            var writer = new GameSessionWriter(new GameSessionStore(_directory, (_, _) => saves++));
            writer.Flush(Create("session", 1));
            writer.Flush(Create("session", 1));
            Assert.AreEqual(1, saves);
            writer.Flush(Create("session", 2));
            Assert.AreEqual(2, saves);
        }

        [Test]
        public void AFailedSaveIsReportedAndTriedAgain()
        {
            var isFull = true;
            var saved = new List<string>();
            var writer = new GameSessionWriter(new GameSessionStore(_directory, (_, text) =>
            {
                if (isFull)
                    throw new IOException("Disk full");
                saved.Add(text);
            }));
            writer.Flush(Create("session", 1));
            Assert.IsInstanceOf<IOException>(writer.Error);

            isFull = false;
            writer.Flush(Create("session", 1));
            Assert.IsNull(writer.Error);
            Assert.AreEqual(1, PointsOf(GameSession.FromJson(saved.Single())));
        }

        [Test]
        public void AFolderThatCannotBeCreatedIsReported()
        {
            File.WriteAllText(_directory, "A file is in the way");
            try
            {
                var writer = new GameSessionWriter(new GameSessionStore(_directory));
                writer.Flush(Create("session", 1));
                Assert.IsNotNull(writer.Error);
            }
            finally
            {
                File.Delete(_directory);
            }
        }

        [Test]
        public void ASlowSaveDoesNotReplaceANewerOne()
        {
            using var isSaving = new ManualResetEventSlim();
            using var isReleased = new ManualResetEventSlim();
            var isFirst = true;
            var store = new GameSessionStore(_directory, (path, text) =>
            {
                if (isFirst)
                {
                    isFirst = false;
                    isSaving.Set();
                    Assert.IsTrue(isReleased.Wait(5000));
                }

                File.WriteAllText(path, text);
            });
            var writer = new GameSessionWriter(store);
            writer.Submit(Create("session", 1));
            Assert.IsTrue(isSaving.Wait(5000), "The first capture is being saved");
            // This one waits, and must be dropped rather than saved after the newer one
            writer.Submit(Create("session", 2));
            var flush = Task.Run(() => writer.Flush(Create("session", 3)));
            Assert.IsFalse(flush.Wait(50), "Saving at once waits for the save in progress");
            isReleased.Set();
            Assert.IsTrue(flush.Wait(5000));

            Assert.AreEqual(3, PointsOf(new GameSessionStore(_directory).Read("session")));
            writer.Flush();
            Assert.AreEqual(3, PointsOf(new GameSessionStore(_directory).Read("session")));
        }

        [Test]
        public void SavingAtOnceIncludesWhatTheBackgroundHasTaken()
        {
            var store = new GameSessionStore(_directory);
            var writer = new GameSessionWriter(store);
            for (var i = 1; i <= 200; i++)
            {
                writer.Submit(Create("session", i));
                if (i % 2 == 0)
                    Thread.Yield();
                writer.Flush();
                Assert.AreEqual(i, PointsOf(store.Read("session")));
            }
        }

        [Test]
        public void ASaveThatLacksAStackIsNotLoaded()
        {
            Assert.Throws<JsonSerializationException>(() =>
                GameSession.FromJson("{\"version\":1,\"id\":\"a\",\"stacks\":[null,{\"name\":\"Deck\"}]}"));
        }

        [Test]
        public void ACardIsPutBackBelowWhatCoveredIt()
        {
            var session = new GameSession
            {
                Cards =
                {
                    new SessionCard { Id = "A", Order = 0, Zone = new SessionZonePlace { Place = 0 } },
                    new SessionCard { Id = "C", Order = 1, Zone = new SessionZonePlace { Place = 1 } }
                },
                Dice = { new SessionDie { Order = 2 } }
            };
            var held = new SessionCard { Id = "B", Order = 1, Zone = new SessionZonePlace { Place = 1 } };
            session.Insert(held);
            CollectionAssert.AreEqual(new[] { "A", "B", "C" },
                session.Cards.OrderBy(card => card.Order).Select(card => card.Id));
            CollectionAssert.AreEqual(new[] { 0, 1, 2 },
                session.Cards.OrderBy(card => card.Order).Select(card => card.Zone.Place));
            Assert.AreEqual(3, session.Dice.Single().Order);
            Assert.AreNotSame(held, session.Cards.Last(), "The next save puts it back again");
        }

        [Test]
        public void HeldCardsGoBackAroundThoseThatLanded()
        {
            var random = new System.Random(1);
            for (var run = 0; run < 2000; run++)
            {
                var expected = Enumerable.Range(0, 7).ToList();
                var cards = expected.ToList();
                var held = new List<(int Card, HeldPlace Place)>();
                for (var i = 0; i < 4; i++)
                {
                    var index = random.Next(cards.Count);
                    held.Add((cards[index], new HeldPlace("list", index)));
                    cards.RemoveAt(index);
                }

                while (held.Count > 1)
                {
                    var index = random.Next(held.Count);
                    var (card, origin) = held[index];
                    held.RemoveAt(index);
                    var places = held.Select(other => other.Place).ToList();
                    if (random.Next(2) == 0)
                    {
                        // Back to where it was
                        var place = cards.Count(other => other < card);
                        cards.Insert(place, card);
                        HeldPlace.Land(places, index, origin, new HeldPlace("list", place));
                    }
                    else
                    {
                        expected.Remove(card);
                        HeldPlace.Land(places, index, origin, new HeldPlace("other list", 0));
                    }

                    var restored = cards.ToList();
                    for (var i = held.Count - 1; i >= 0; i--)
                        restored.Insert(held[i].Place.Index, held[i].Card);
                    CollectionAssert.AreEqual(expected, restored, $"Run {run}");
                }
            }
        }

        [Test]
        public void ContinuingASessionReplacesItsOldestSave()
        {
            new GameSessionWriter(new GameSessionStore(_directory)).Flush(Create("session", 1));
            var saved = new GameSessionStore(_directory).Read("session");
            new GameSessionWriter(new GameSessionStore(_directory), saved.Sequence).Flush(Create("session", 2));
            Assert.AreEqual(2, PointsOf(new GameSessionStore(_directory).Read("session")));
            Assert.AreEqual(1, new GameSessionStore(_directory).List().Count);
        }

        [Test]
        public void SessionsFollowAGameWhoseIdChanges()
        {
            var oldName = "SessionsOld" + Guid.NewGuid().ToString("N");
            var newName = "SessionsNew" + Guid.NewGuid().ToString("N");
            var game = new UnityCardGame(null, oldName);
            var directories = new List<string> { game.GameDirectoryPath, game.SessionsDirectoryPath };
            try
            {
                new GameSessionStore(game.SessionsDirectoryPath).Write(Create("session"));
                Directory.CreateDirectory(game.GameDirectoryPath);
                File.WriteAllText(game.GameFilePath, "{\"name\":\"" + newName + "\"}");
                game.ReadProperties();
                directories.Add(game.GameDirectoryPath);
                directories.Add(game.SessionsDirectoryPath);

                Assert.AreEqual(newName, game.Id);
                Assert.AreEqual("session", new GameSessionStore(game.SessionsDirectoryPath).List().Single().Id);
            }
            finally
            {
                foreach (var directory in directories.Where(Directory.Exists).ToList())
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SessionsFollowAGameToAFolderThatAlreadyHasSome()
        {
            var oldName = "SessionsOld" + Guid.NewGuid().ToString("N");
            var newName = "SessionsNew" + Guid.NewGuid().ToString("N");
            var game = new UnityCardGame(null, oldName);
            var directories = new List<string>
            {
                game.GameDirectoryPath, game.SessionsDirectoryPath,
                new UnityCardGame(null, newName).GameDirectoryPath, new UnityCardGame(null, newName).SessionsDirectoryPath
            };
            try
            {
                var old = new GameSessionStore(game.SessionsDirectoryPath);
                old.Write(Create("moved", 1));
                old.Write(Create("moved", 2, 2));
                old.Write(Create("both", 1));
                new GameSessionStore(directories[3]).Write(Create("both", 7));
                Directory.CreateDirectory(game.GameDirectoryPath);
                File.WriteAllText(game.GameFilePath, "{\"name\":\"" + newName + "\"}");
                game.ReadProperties();

                var store = new GameSessionStore(game.SessionsDirectoryPath);
                Assert.AreEqual(2, PointsOf(store.Read("moved")));
                Assert.AreEqual(7, PointsOf(store.Read("both")), "Nothing is overwritten");
                Assert.AreEqual(1, PointsOf(old.Read("both")), "What could not be moved is still there");
            }
            finally
            {
                foreach (var directory in directories.Where(Directory.Exists).ToList())
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void SessionsAreNotInTheFolderThatIsExported()
        {
            var game = new UnityCardGame(null, "game");
            StringAssert.DoesNotStartWith(Path.GetFullPath(UnityCardGame.GamesDirectoryPath),
                Path.GetFullPath(game.SessionsDirectoryPath));
        }
    }
}
