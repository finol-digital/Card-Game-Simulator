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
using Cgs.Play.Drawer;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace Cgs.Demo
{
    public sealed partial class DemoTrial
    {
        [Serializable]
        private sealed class Shot
        {
            public string id = "";
            public Gesture[] steps = Array.Empty<Gesture>();
        }

        [Serializable]
        private sealed class Gesture
        {
            public string action = "";
            public string target = "";
            public int frames = 0;
            public string expect = "";
        }

        private int _frame;
        private string _draggedId;
        private int _initialDeckCount;
        private static SearchResults Results => FindAnyObjectByType<SearchResults>();

        private IEnumerator RunShot(string json)
        {
            var shot = JsonUtility.FromJson<Shot>(json);
            if (shot.steps.Length == 0 || shot.steps.Any(step => !Valid(step)))
            {
                Fail("Invalid or unsafe storyboard step");
                yield break;
            }
            Settings.DeveloperMode = shot.id == "create";
            Step(shot.id + " preload");
            while (!MenuReady())
                yield return null;
            yield return _end;
            _initialDeckCount = DeckCount();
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
                    "ExploreCards" or "ShowGamesManagementMenu",
                "move" or "hold" => true,
                "long" or "double" => step.target is "result" or "second",
                "key" => step.target == "Enter",
                "drag" => step.target == "hand",
                "type" => step.target == "Ace",
                _ => false
            };
        }

        private static int DeckCount()
        {
            var path = CardGameManager.Current.DecksDirectoryPath;
            return Directory.Exists(path) ? Directory.GetFiles(path).Length : 0;
        }

        private static bool MenuReady() =>
            CardGameManager.IsCurrentContentReady && FindAnyObjectByType<MainMenu>() != null &&
            CardGameManager.Instance.AllCardGames.Count == 3 &&
            CardGameManager.Instance.AllCardGames.Values.All(game => game.HasDecodedPreviewArtwork);

        private bool Matches(string condition) => condition switch
        {
            "menu" => MenuReady(),
            "mahjong" => CardGameManager.Current.Id.StartsWith("Mahjong@", StringComparison.Ordinal),
            "dominoes" => CardGameManager.Current.Id.StartsWith("Dominoes@", StringComparison.Ordinal),
            "load" => CardGameManager.Instance.Messenger.CurrentMessageKey == "play.load.decks",
            "dealer" => FindAnyObjectByType<HandDealer>() != null,
            "dealt" => Table != null && Table.Drawer.HasCards,
            "hand" => FindDealtCard() != null,
            "played" => Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .Any(card => card.Id == _draggedId && card.Value.ImageSprite != null),
            "loader" => FindAnyObjectByType<DeckLoadMenu>() != null,
            "results" => CardGameManager.Instance.ModalCanvas == null && Result(0) != null,
            "focused" => Results.InputField.isFocused,
            "typed" => Results.InputField.text == "Ace",
            "aces" => Result(0) != null && Result(0).Id.StartsWith("ace", StringComparison.OrdinalIgnoreCase),
            "added" => FindAnyObjectByType<DeckEditor>().CardModels.Count == 1,
            "two" => FindAnyObjectByType<DeckEditor>().CardModels.Count == 2,
            "save" => FindAnyObjectByType<DeckSaveMenu>() != null,
            "saved" => DeckCount() > _initialDeckCount && CardGameManager.Instance.ModalCanvas == null,
            "selected" => CardViewer.Instance.SelectedCardModel != null,
            "tools" => ButtonFor("CreateNew") != null && ButtonFor("Share") != null,
            _ => throw new ArgumentException("Unknown demo expectation " + condition)
        };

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
            "result" => Result(0),
            "second" => Result(1),
            "hand" => FindDealtCard(),
            _ => ButtonFor(name)
        };

        private IEnumerator Perform(Gesture gesture)
        {
            var origin = _pointer;
            var destination = origin;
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
                Component target;
                while ((target = Target(gesture.target)) == null)
                    yield return null;
                destination = Center((RectTransform)target.transform);
            }

            for (var i = 0; i < gesture.frames; i++)
            {
                QueueGesture(gesture, i, origin, destination);
                yield return null;
                yield return _end;
                if (!Capture(_frame++))
                    yield break;
            }
        }

        private void QueueGesture(Gesture gesture, int index, Vector2 origin, Vector2 destination)
        {
            var remaining = gesture.frames - index;
            var reserve = gesture.action switch { "double" => 12, "long" => gesture.frames / 2, _ => 6 };
            var progress = Mathf.SmoothStep(0, 1, index / (float)(gesture.frames - reserve));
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
            if (gesture.action == "type" && index % 5 == 0 && index / 5 < gesture.target.Length)
            {
                var character = gesture.target[index / 5];
                Results.InputField.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
                Results.InputField.ForceLabelUpdate();
            }
            if (gesture.action == "key" && gesture.expect == "aces" && remaining == 5)
                Results.InputField.DeactivateInputField();
            else if (gesture.action == "key" && remaining is 5 or 3)
                InputSystem.QueueStateEvent(_keyboard, remaining == 5 ? new KeyboardState(Key.Enter) : new KeyboardState());
        }
    }
}
