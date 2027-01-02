/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cgs;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using UnityEngine;

#if !UNITY_WEBGL
namespace Tests.PlayMode
{
    /// <summary>Saves tables, after setting aside what the player of this computer has saved.</summary>
    public abstract class SavedTableTests : SoloTableTests
    {
        protected const string LoadLastKey = "play.session.load.last";

        private static string AsidePath => UnityCardGame.SessionsRootPath + "-set-aside-by-tests";

        private LastSessionLoading _previousLoading;
        private bool _isSetAside;

        protected static PlayController Table => PlayController.Instance;

        protected static string SessionsPath =>
            new UnityCardGame(null, Tags.StandardPlayingCardsDirectoryName).SessionsDirectoryPath;

        protected static GameSessionStore Store => new(SessionsPath);

        protected static IReadOnlyList<GameSession> Saved => Store.List();

        [SetUp]
        public void SetSessionsAside()
        {
            if (Directory.Exists(UnityCardGame.SessionsRootPath))
            {
                Assert.IsFalse(Directory.Exists(AsidePath), "An earlier run was interrupted. " +
                    $"Keep the sessions you need from {AsidePath} and {UnityCardGame.SessionsRootPath} in the second " +
                    "folder, and delete the first.");
                Directory.Move(UnityCardGame.SessionsRootPath, AsidePath);
            }

            _isSetAside = true;
            _previousLoading = PlaySettings.GetLoadLastSession(Tags.StandardPlayingCardsDirectoryName);
            PlaySettings.SetLoadLastSession(Tags.StandardPlayingCardsDirectoryName, LastSessionLoading.Ask);
            GameSessionRecorder.IsDisabled = false;
        }

        [TearDown]
        public void RestoreSessions()
        {
            if (!_isSetAside)
                return;
            _isSetAside = false;
            if (PlayController.Instance != null)
                PlayController.Instance.Recorder.Close();
            GameSessionRecorder.IsDisabled = true;
            PlaySettings.SetLoadLastSession(Tags.StandardPlayingCardsDirectoryName, _previousLoading);
            DeleteSaved();
            if (Directory.Exists(AsidePath))
                Directory.Move(AsidePath, UnityCardGame.SessionsRootPath);
        }

        private static void DeleteSaved()
        {
            if (File.Exists(SessionsPath))
                File.Delete(SessionsPath);
            if (Directory.Exists(UnityCardGame.SessionsRootPath))
                Directory.Delete(UnityCardGame.SessionsRootPath, true);
        }

        protected static IEnumerator WaitUntil(Func<bool> condition, string message, float seconds = 20)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end)
                yield return null;
            Assert.IsTrue(condition(), message);
        }

        protected static string Capture()
        {
            Assert.IsTrue(GameSessionCapture.IsPossible(Table), "The table can be saved");
            return GameSessionCapture.Capture(Table).ToJson();
        }

        // Rows, which the standard cards do not have
        protected static void AddRow()
        {
            CardGameManager.Current.GamePlayZones.Clear();
            CardGameManager.Current.GamePlayZones.Add(new GamePlayZone(FacePreference.Any, CardAction.Flip, null,
                "Row", new Float2(0, 8), 0, new Float2(12, 4), GamePlayZoneType.Horizontal));
        }

        /// <summary>A table with something of everything, with pieces of each type on top of each other.</summary>
        // Dice and counters are always above cards
        protected static GameSession CreateSession()
        {
            var cards = CardGameManager.Current.Cards.Keys.Take(12).ToList();
            return new GameSession
            {
                Id = "saved", TableId = "table", Sequence = 5, GameId = CardGameManager.Current.Id,
                SavedAt = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), SoloDeckLoads = 2,
                Seats =
                {
                    new SessionSeat
                    {
                        Index = 0, Name = Scoreboard.SavedPlayerName, Points = 12, CurrentDeck = 1, CurrentHand = 1,
                        Hands =
                        {
                            new SessionHand { Name = "Hand", Cards = { cards[0], cards[0], cards[1] } },
                            new SessionHand { Name = "Side", Cards = { cards[2] } }
                        }
                    },
                    new SessionSeat
                    {
                        Index = 2, PlayerKey = "key", Name = "Ben", Points = 7, CurrentDeck = 0, IsDeckShared = true,
                        Hands = { new SessionHand { Name = "Hand", Cards = { cards[3], cards[4] } } }
                    }
                },
                Stacks =
                {
                    new SessionStack
                    {
                        Name = "Ben's deck", Cards = { cards[5], cards[6] }, IsTopFaceup = true, IsDeckShared = true,
                        X = 3, Y = -1, Rotation = 90, Order = 2, OwnerSeat = 2
                    },
                    new SessionStack { Name = "Deck", Cards = { cards[7], cards[8] }, X = 3.5f, Y = -1, Order = 3 }
                },
                Cards =
                {
                    new SessionCard { Id = cards[9], X = 3.25f, Y = -1.25f, Rotation = 90, Order = 1, OwnerSeat = 2 },
                    new SessionCard { Id = cards[10], X = -4, Y = 2, Rotation = 180, IsFacedown = true, Order = 4 }
                },
                Dice = { new SessionDie { Max = 20, Value = 13, Color = "FF0000", X = 3, Y = -1, Order = 5 } },
                Counters =
                {
                    new SessionCounter { Value = 4, Color = "00FF00", X = 3, Y = -1.5f, Order = 6, OwnerSeat = 2 }
                }
            };
        }

        protected IEnumerator OpenLocalTable()
        {
            yield return OpenSoloTable();
            yield return WaitForLocalTable();
#if UNITY_EDITOR
            CgsNetManager.Instance.IsUnreachable = true;
#endif
        }

        protected static IEnumerator LetHostingStart()
        {
            // Closes the message that keeps a local table from being hosted
            CardGameManager.Instance.Messenger.OkClose();
            yield return WaitUntil(() => CgsNetManager.Instance.IsHost, "The table is hosted");
            for (var frame = 0; frame < 10; frame++)
                yield return null;
        }
    }
}
#endif
