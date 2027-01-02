/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Cgs.Demo
{
    public sealed partial class DemoTrial : MonoBehaviour
    {
        private const int FrameCount = 330;
        private const int DropFrame = 98;
        private WaitForEndOfFrame _end = new();
        private string _role;
        private string _root;
        private string _step;
        private double _deadline;
        private Mouse _mouse;
        private Keyboard _keyboard;
        private Vector2 _pointer;
        private bool _drawing;
        private bool _pressed;
        private bool _finished;

        private int _gestureTimeout = 120;
        private Action _onPreviewEnd;

        private void OnDestroy()
        {
            // An interrupted Editor preview must not leave later sessions on capture timing.
            Time.captureFramerate = 0;
            if (_mouse != null && _mouse.added)
                InputSystem.RemoveDevice(_mouse);
            if (_keyboard != null && _keyboard.added)
                InputSystem.RemoveDevice(_keyboard);
        }

#if UNITY_EDITOR
        public void Preview(string shot, Action onEnd, bool render = true, int gestureTimeout = 120)
        {
            if (!UnityExtensionMethods.PreviewProfile.Active || onEnd == null)
                throw new InvalidOperationException("Preview requires an isolated profile and a completion handler.");
            if (!render)
                _end = null;
            _role = "solo";
            _gestureTimeout = gestureTimeout;
            _onPreviewEnd = onEnd;
            StartCoroutine(PreviewShot(shot));
        }

        private IEnumerator PreviewShot(string shot)
        {
            using (DemoBootstrap.UseShuffleSeed(42))
                yield return RunShot(shot);
        }
#endif

        private bool Guest => _role == "guest";
        private static PlayController Table => PlayController.Instance;

        public void Begin(string role)
        {
            _role = role;
            _root = Environment.GetEnvironmentVariable("CGS_DEMO_RUN");
            if (string.IsNullOrEmpty(_root) || !Directory.Exists(_root))
            {
                Debug.LogError("CGS_DEMO_FAILED: Missing trial directory.");
                Application.Quit(1);
                return;
            }
            StartCoroutine(Run());
        }

        private void Step(string step, int seconds = 120)
        {
            _step = step;
            if (_onPreviewEnd == null)
                File.WriteAllText(Marker(_role + ".step"), step);
            _deadline = Time.realtimeSinceStartupAsDouble + seconds;
            Debug.Log($"CGS_DEMO {_role} {step}");
        }

        private void Update()
        {
            if (!_finished && Time.realtimeSinceStartupAsDouble > _deadline)
                Fail("Timeout");
        }

        private void Fail(string reason)
        {
            if (_finished)
                return;
            _finished = true;
            StopAllCoroutines();
            Debug.LogError($"CGS_DEMO_FAILED {_role} {_step}: {reason}");
            if (_onPreviewEnd != null)
                _onPreviewEnd();
            else
                StartCoroutine(QuitAfterScreenshot());
        }

        private IEnumerator QuitAfterScreenshot()
        {
            yield return _end;
            Capture(9999);
            Application.Quit(1);
        }

        private string Marker(string fileName) => Path.Combine(_root, fileName);

        private void Signal(string fileName, string value)
        {
            if (_onPreviewEnd != null)
                return;
            var path = Marker(fileName);
            File.WriteAllText(path + ".tmp", value);
            File.Move(path + ".tmp", path);
        }

        private IEnumerator Run()
        {
            Step("menu");
            Signal(_role + ".version", Application.version);
            var shot = Environment.GetEnvironmentVariable("CGS_DEMO_SHOT");
            if (_role == "solo" && !string.IsNullOrEmpty(shot))
            {
                yield return RunShot(shot);
                yield break;
            }
            if (_role == "solo")
            {
                while (!CardGameManager.IsCurrentContentReady)
                    yield return null;
                Time.captureFramerate = 30;
                var started = Time.realtimeSinceStartupAsDouble;
                for (var frame = 0; frame < 30; frame++)
                {
                    yield return _end;
                    if (!Capture(frame))
                        yield break;
                }
                Signal("solo.seconds", (Time.realtimeSinceStartupAsDouble - started)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));
                _finished = true;
                Application.Quit();
                yield break;
            }
            while (!CardGameManager.IsCurrentContentReady || FindAnyObjectByType<MainMenu>() == null)
                yield return null;

            PlaySettings.SetAlwaysLoadStartDecks(CardGameManager.Current.Id, true);
            GameSessionRecorder.IsDisabled = true;
            FindAnyObjectByType<MainMenu>().JoinGame();
            Step("lobby");
            while (Table == null || FindAnyObjectByType<LobbyMenu>() == null)
                yield return null;
            var lobby = Table.Lobby;
            lobby.IsLanConnectionSource = true;
            if (Guest)
            {
                while (!File.Exists(Marker("listening")))
                    yield return null;
                lobby.SetTargetIpAddress("127.0.0.1");
                lobby.Join();
            }
            else
                lobby.Host();

            Step("deal");
            var net = CgsNetManager.Instance;
            while (net.LocalPlayer == null || !Table.Drawer.HasCards || CardGameManager.Instance.ModalCanvas != null)
            {
                var dialog = CardGameManager.Instance.Messenger;
                if (dialog.CurrentMessageKey == "network.share.deck")
                    dialog.ChooseNo();
                var dealer = FindAnyObjectByType<HandDealer>();
                if (dealer != null)
                    dealer.Confirm();
                yield return null;
            }

            Table.Drawer.SemiShow();
            Table.Drawer.ViewMore();
            if (!Guest)
                Signal("listening", "ready");
            Step("hand");
            CardModel hand;
            do
            {
                yield return _end;
                hand = FindDealtCard();
            } while (hand == null);

            var exchange = shot == "shared";
            if (Guest || exchange)
                Signal(Guest ? "card" : "response", hand.Id);
            Signal(_role + ".ready", "ready");
            Step("start");
            while (!File.Exists(Marker("start")))
                yield return null;

            if (Guest || exchange)
            {
                _mouse = InputSystem.AddDevice<Mouse>();
                _keyboard = InputSystem.AddDevice<Keyboard>();
            }
            var from = Center(hand);
            var viewport = Table.PlayArea.viewport != null
                ? Table.PlayArea.viewport
                : (RectTransform)Table.PlayArea.transform;
            var to = Center(viewport);
            if (Guest && CardAt(from) != hand)
            {
                Fail("Hand changed before capture");
                yield break;
            }
            var id = File.ReadAllText(Marker("card"));
            var response = exchange ? File.ReadAllText(Marker("response")) : null;
            var answered = !exchange;
            CardModel played = null;
            var flipped = false;
            Time.captureFramerate = 30;
            // Pace wall time below the measured paired throughput. Game time stays at 30 fps.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 3;
            Step("capture", 900);
            _drawing = Guest;
            for (var frame = 0; frame < (exchange ? 360 : FrameCount); frame++)
            {
                if (!net.IsOnline || net.LocalPlayer == null)
                {
                    Fail("Disconnected");
                    yield break;
                }
                var gestureFrame = Guest ? frame : frame - 190;
                if ((Guest || exchange) && gestureFrame == 45 && CardAt(from) != hand)
                {
                    Fail("Pointer missed the selected hand card");
                    yield break;
                }
                if (Guest)
                    Drive(frame, from, to, played);
                else if (exchange && gestureFrame >= 0)
                {
                    _drawing = true;
                    Drive(gestureFrame, from, to + Vector2.right * (Screen.width * 0.08f), null);
                }
                yield return null;
                yield return _end;
                if (played == null)
                {
                    played = Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                        .FirstOrDefault(card => card.IsSpawned && card.Id == id && card.Value.ImageSprite != null);
                    if (played != null)
                        Signal(_role + ".drop", $"{played.NetworkObjectId}\n{id}\n{frame}");
                }
                if (played != null && played.IsFacedown && !flipped)
                {
                    Signal(_role + ".flip", frame.ToString());
                    flipped = true;
                }
                if (!answered && frame >= 280)
                    answered = ObserveResponse(response, frame);
                if (!Capture(frame))
                    yield break;
                PaceCapture(frame);
            }
            _drawing = false;
            if (!answered)
            {
                Fail($"Missing host response {response}");
                yield break;
            }
            if (!flipped)
            {
                Fail(played == null ? $"Missing drop of {id}" : $"Missing flip of {id}");
                yield break;
            }
            Signal(_role + ".done", "done");
            Step("finish");
            while (!File.Exists(Marker("finish")))
                yield return null;
            _finished = true;
            Application.Quit();
        }

        private bool ObserveResponse(string id, int frame)
        {
            var response = Table.PlayAreaCardZone.GetComponentsInChildren<CardModel>()
                .FirstOrDefault(card => card.IsSpawned && card.Id == id && card.Value.ImageSprite != null);
            if (response == null)
                return false;
            Signal(_role + ".response", $"{response.NetworkObjectId}\n{id}\n{frame}");
            return true;
        }

        private void PaceCapture(int frame)
        {
            // Never wait for the other process. Give a trailing peer more CPU while
            // still rendering every frame and pumping the network on both clients.
            Signal($"{_role}/{frame:D4}.ready", "");
            var peer = Guest ? "host" : "guest";
            var ahead = frame > 0 && !File.Exists(Marker($"{peer}/{frame - 1:D4}.ready"));
            var rate = ahead ? 2 : 3;
            if (Application.targetFrameRate != rate)
                Application.targetFrameRate = rate;
        }

        private static CardModel FindDealtCard()
        {
            // Standard Playing Cards deals two overlapping cards. Wait for both and target
            // the topmost visible card, which can differ from the first hierarchy entry.
            var cards = Table.Drawer.GetCardZoneTransform(0).GetComponentsInChildren<CardModel>();
            if (cards.Length != 2 || cards.Any(card => card.Value.ImageSprite == null))
                return null;
            return cards.LastOrDefault(card => CardAt(Center(card)) == card);
        }

        private static CardModel CardAt(Vector2 position)
        {
            var hits = new List<RaycastResult>();
            var events = EventSystem.current;
            events.RaycastAll(new PointerEventData(events) { position = position }, hits);
            return hits.Count == 0 ? null : hits[0].gameObject.GetComponentInParent<CardModel>();
        }

        private static Vector2 Center(CardModel card) => Center((RectTransform)card.transform);

        private static Vector2 Center(RectTransform rect)
        {
            var canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.center));
        }

        private void Drive(int frame, Vector2 from, Vector2 to, CardModel played)
        {
            var start = new Vector2(Screen.width * 0.7f, Screen.height * 0.5f);
            var next = frame < 43
                ? Vector2.Lerp(start, from, Mathf.SmoothStep(0, 1, frame / 40f))
                : Vector2.Lerp(from, to, Mathf.SmoothStep(0, 1, (frame - 48) / 46f));
            if (frame >= 125 && played != null)
                next = Vector2.Lerp(to, Center(played), Mathf.SmoothStep(0, 1, (frame - 125) / 20f));
            if (frame >= 190)
                next = Vector2.Lerp(next, start, Mathf.SmoothStep(0, 1, (frame - 190) / 24f));
            _pressed = frame is >= 45 and < DropFrame || Guest && frame is >= 152 and < 156;
            if (Guest && frame is >= 220 and < 224)
                _pressed = true;
            var state = new MouseState { position = next, delta = next - _pointer };
            InputSystem.QueueStateEvent(_mouse, state.WithButton(MouseButton.Left, _pressed));
            _pointer = next;
            if (frame == 190 || frame == 193)
                InputSystem.QueueStateEvent(_keyboard, frame == 190 ? new KeyboardState(Key.F) : new KeyboardState());
        }

        private void OnGUI()
        {
            if (!_drawing || Event.current.type != EventType.Repaint)
                return;
            var size = _pressed ? 14 : 20;
            var rect = new Rect(_pointer.x - size / 2f, Screen.height - _pointer.y - size / 2f, size, size);
            GUI.color = Color.black;
            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, Color.white, 0, size);
            GUI.color = _pressed ? Color.yellow : Color.white;
            GUI.DrawTexture(new Rect(rect.x + 2, rect.y + 2, size - 4, size - 4), Texture2D.whiteTexture,
                ScaleMode.StretchToFill, true, 0, Color.white, 0, size);
            GUI.color = Color.white;
        }

        private bool Capture(int frame)
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            if (frame != 9999)
                return true;
#endif
            if (_onPreviewEnd != null)
                return true;
            Texture2D texture = null;
            try
            {
                texture = ScreenCapture.CaptureScreenshotAsTexture();
                var file = Marker($"{_role}/{frame:D4}.png");
                File.WriteAllBytes(file + ".tmp", texture.EncodeToPNG());
                File.Move(file + ".tmp", file);
                return true;
            }
            catch (Exception error)
            {
                Fail(error.Message);
                return false;
            }
            finally
            {
                Destroy(texture);
            }
        }
    }
}
