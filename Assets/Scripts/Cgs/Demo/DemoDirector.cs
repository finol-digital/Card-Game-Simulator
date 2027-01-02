/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.IO;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Cards;
using Cgs.Decks;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using Cgs.Play.Sessions;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Demo
{
    public sealed partial class DemoTrial
    {
        private const string DeckSearch = "2 of";
        private const string DeckName = "Deuces";
        private const string CustomGameId = "Arcmage@www.cardgamesimulator.com";

        [Serializable]
        private sealed class Shot
        {
            public string id = "";
            public string game = "";
            [UsedImplicitly(ImplicitUseKindFlags.Assign)] public bool browse;
            public Gesture[] steps = Array.Empty<Gesture>();
        }

        [Serializable]
        private sealed class Gesture
        {
            public string action = "";
            public string target = "";
            [UsedImplicitly(ImplicitUseKindFlags.Assign)] public int frames;
            public string expect = "";
        }

        private int _frame;
        private string _draggedId;
        private int _gameCount = 3;
        private static SearchResults Results => FindAnyObjectByType<SearchResults>();

        private static InputField DeckNameField
        {
            get
            {
                var menu = FindAnyObjectByType<DeckSaveMenu>();
                return menu == null ? null : menu.GetComponentInChildren<InputField>();
            }
        }

        private IEnumerator RunShot(string json)
        {
            var shot = JsonUtility.FromJson<Shot>(json);
            if (shot.steps.Length == 0 || shot.steps.Any(step => !Valid(step)) ||
                !string.IsNullOrEmpty(shot.game) && shot.game != CustomGameId)
            {
                Fail("Invalid or unsafe storyboard step");
                yield break;
            }
            Settings.DeveloperMode = shot.id == "create";
            Step(shot.id + " preload");
            while (!MenuReady())
                yield return null;
            if (!string.IsNullOrEmpty(shot.game))
            {
                Step(shot.id + " install " + shot.game);
                if (!InstallGame(shot.game, !shot.browse))
                    yield break;
                while (!MenuReady())
                    yield return null;
            }
            // Go straight from the menu to the table, without the prompt to load the default deck.
            PlaySettings.SetAlwaysLoadStartDecks(CardGameManager.Current.Id, true);
            GameSessionRecorder.IsDisabled = true;
            yield return _end;
            _mouse = InputSystem.AddDevice<Mouse>();
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _pointer = new Vector2(Screen.width * 0.72f, Screen.height * 0.55f);
            Time.captureFramerate = 30;
            _drawing = shot.id != "home";
            foreach (var gesture in shot.steps)
            {
                Step($"{shot.id} {gesture.action} {gesture.target}", _gestureTimeout);
                yield return Perform(gesture);
                if (_finished)
                    yield break;
                Step($"{shot.id} expect {gesture.expect}");
                while (!Matches(gesture.expect))
                    yield return null;
                Signal($"solo.{_frame:D4}.event", _step);
            }
            if (_onPreviewEnd != null)
            {
                _finished = true;
                Time.captureFramerate = 0;
                InputSystem.RemoveDevice(_mouse);
                InputSystem.RemoveDevice(_keyboard);
                _onPreviewEnd();
                yield break;
            }
            Signal("solo.done", _frame.ToString());
            Step("finish");
            while (!File.Exists(Marker("finish")))
                yield return null;
            _finished = true;
            Application.Quit();
        }

        private static bool Valid(Gesture step)
        {
            if (step.frames is < 15 or > 300)
                return false;
            return step.action switch
            {
                "click" => step.target is "SelectPrevious" or "StartGame" or "Confirm" or "ViewMore" or
                    "EditDeck" or "Hide" or "query" or "result" or "ShowDeckSaveMenu" or "AttemptSaveAndHide" or
                    "ExploreCards" or "ShowGamesManagementMenu" or "name",
                "move" or "hold" => true,
                "long" or "double" => step.target is "result" or "second",
                "key" => step.target == "Enter",
                "drag" => step.target == "hand",
                "type" => step.target is DeckSearch or DeckName,
                _ => false
            };
        }

        /// <summary>Adds a game saved with the recording tools, so that the recording never waits for a download.</summary>
        private bool InstallGame(string id, bool select)
        {
#if UNITY_EDITOR
            var games = Path.Combine(Application.dataPath, "../tools/demo-video/games");
#else
            var games = Environment.GetEnvironmentVariable("CGS_DEMO_GAMES") ?? "";
#endif
            var source = Path.Combine(games, id);
            if (!File.Exists(Path.Combine(source, "cgs.json")))
            {
                Fail("Missing game " + id);
                return false;
            }
            UnityFileMethods.CopyDirectory(source, Path.Combine(UnityCardGame.GamesDirectoryPath, id));
            var game = new UnityCardGame(CardGameManager.Instance, id);
            game.ReadProperties();
            if (!string.IsNullOrEmpty(game.Error) || game.Id != id)
            {
                Fail($"Invalid game {id}: {game.Error}");
                return false;
            }
            CardGameManager.Instance.AllCardGames[id] = game;
            _gameCount++;
            // Selecting the current game again adds the new one to the menu for browsing.
            CardGameManager.Instance.Select(select ? id : CardGameManager.Current.Id);
            return true;
        }

        private static bool DeckSaved() =>
            Directory.Exists(CardGameManager.Current.DecksDirectoryPath) &&
            Directory.GetFiles(CardGameManager.Current.DecksDirectoryPath, DeckName + ".*").Length == 1;

        private bool MenuReady() =>
            CardGameManager.IsCurrentContentReady && FindAnyObjectByType<MainMenu>() != null &&
            CardGameManager.Instance.AllCardGames.Count == _gameCount &&
            CardGameManager.Instance.AllCardGames.Values.All(game => game.HasDecodedPreviewArtwork);

        private bool Matches(string condition) => condition switch
        {
            "menu" => MenuReady(),
            "mahjong" => CardGameManager.Current.Id.StartsWith("Mahjong@", StringComparison.Ordinal),
            "dominoes" => CardGameManager.Current.Id.StartsWith("Dominoes@", StringComparison.Ordinal),
            "arcmage" => CardGameManager.Current.Id == CustomGameId,
            "dealer" => FindAnyObjectByType<HandDealer>() != null,
            "dealt" => Table != null && Table.Drawer.HasCards,
            "hand" => FindDealtCard() != null,
            "played" => Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Any(card => card.Id == _draggedId && card.Value.ImageSprite != null),
            "loader" => FindAnyObjectByType<DeckLoadMenu>() != null,
            "results" => CardGameManager.Instance.ModalCanvas == null && ResultsReady(),
            "focused" => Results.InputField.isFocused,
            "typed" => Results.InputField.text == DeckSearch,
            "twos" => ResultsReady() && Result(0).Id.StartsWith("2_of_", StringComparison.Ordinal),
            "added" => FindAnyObjectByType<DeckEditor>().CardModels.Count == 1,
            "two" => FindAnyObjectByType<DeckEditor>().CardModels.Count == 2,
            "save" => FindAnyObjectByType<DeckSaveMenu>() != null,
            "naming" => DeckNameField != null && DeckNameField.isFocused,
            "named" => DeckNameField != null && DeckNameField.text == DeckName,
            "saved" => DeckSaved() && CardGameManager.Instance.ModalCanvas == null,
            "selected" => CardViewer.Instance.SelectedCardModel != null,
            "tools" => ButtonFor("CreateNew") != null && ButtonFor("Share") != null,
            _ => throw new ArgumentException("Unknown demo expectation " + condition)
        };

        // Capture is paused while this waits, so that no card is filmed before its artwork loads.
        private static bool ResultsReady()
        {
            var results = Results;
            if (results == null)
                return false;
            var cards = results.LayoutArea.GetComponentsInChildren<CardModel>();
            return cards.Length > 0 && cards.All(card => card.Value.ImageSprite != null);
        }

        private static CardModel Result(int index)
        {
            var results = Results;
            if (results == null)
                return null;
            var cards = results.LayoutArea.GetComponentsInChildren<CardModel>();
            return cards.Length > index && cards[index].Value.ImageSprite != null ? cards[index] : null;
        }

        private static Button ButtonFor(string method)
        {
            foreach (var button in FindObjectsByType<Button>())
            {
                if (!button.IsInteractable() || !button.enabled)
                    continue;
                for (var i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                    if (button.onClick.GetPersistentMethodName(i) == method &&
                        (method != "Hide" || button.name.StartsWith("Close", StringComparison.Ordinal) &&
                         button.GetComponentInParent<DeckLoadMenu>() != null))
                        return button;
            }
            return null;
        }

        private static Component Target(string name) => name switch
        {
            "query" => Results.InputField,
            "name" => DeckNameField,
            "result" => Result(0),
            "second" => Result(1),
            "hand" => FindDealtCard(),
            _ => ButtonFor(name)
        };

        private IEnumerator Perform(Gesture gesture)
        {
            var origin = _pointer;
            var destination = origin;
            Component target = null;
            if (gesture.action == "drag")
            {
                var card = FindDealtCard();
                if (card == null || CardAt(origin) != card)
                {
                    Fail("Hand card moved before drag");
                    yield break;
                }
                _draggedId = card.Id;
                destination = Center(Table.PlayArea.viewport != null
                    ? Table.PlayArea.viewport : (RectTransform)Table.PlayArea.transform);
            }
            else if (gesture.action is not ("hold" or "type" or "key"))
            {
                while ((target = Target(gesture.target)) == null)
                    yield return null;
                destination = Center((RectTransform)target.transform);
            }

            for (var i = 0; i < gesture.frames; i++)
            {
                // A menu can still be laying out when it opens, so follow the control until the pointer reaches it.
                if (target != null && i < gesture.frames - Reserve(gesture))
                    destination = Center((RectTransform)target.transform);
                QueueGesture(gesture, i, origin, destination);
                yield return null;
                yield return _end;
                if (!Capture(_frame++))
                    yield break;
            }
        }

        // Frames at the end of a gesture when the pointer has arrived and clicks
        private static int Reserve(Gesture gesture) =>
            gesture.action switch { "double" => 12, "long" => gesture.frames / 2, _ => 6 };

        private void QueueGesture(Gesture gesture, int index, Vector2 origin, Vector2 destination)
        {
            var remaining = gesture.frames - index;
            var progress = Mathf.SmoothStep(0, 1, index / (float)(gesture.frames - Reserve(gesture)));
            var next = Vector2.Lerp(origin, destination, progress);
            _pressed = gesture.action switch
            {
                "click" => remaining is 5 or 4,
                "double" => remaining is 11 or 10 or 5 or 4,
                "drag" => remaining > 4,
                "long" => index >= gesture.frames / 2 && remaining > 3,
                _ => false
            };
            var state = new MouseState { position = next, delta = next - _pointer };
            InputSystem.QueueStateEvent(_mouse, state.WithButton(MouseButton.Left, _pressed));
            _pointer = next;
            if (gesture.action == "type" && index % 4 == 0 && index / 4 < gesture.target.Length)
            {
                var character = gesture.target[index / 4];
                var field = gesture.target == DeckName ? DeckNameField : Results.InputField;
                field.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
                field.ForceLabelUpdate();
            }
            if (gesture.action == "key" && gesture.expect == "twos" && remaining == 5)
            {
                // A queued key does not reach a focused text field, so submit the search as Enter does.
                Results.InputField.onSubmit.Invoke(Results.InputField.text);
                Results.InputField.DeactivateInputField();
            }
            else if (gesture.action == "key" && remaining is 5 or 3)
                InputSystem.QueueStateEvent(_keyboard, remaining == 5 ? new KeyboardState(Key.Enter) : new KeyboardState());
        }
    }
}
