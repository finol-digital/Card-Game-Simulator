/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR && !CGS_SINGLEGAME
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Cgs;
using Cgs.Demo;
using Cgs.Menu;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using UnityExtensionMethods;
using Object = UnityEngine.Object;

namespace Tests.PlayMode
{
    public sealed class DemoStoryboardTests
    {
        private string _root;
        private bool _enabled;
        private InputSettings.BackgroundBehavior _background;
        private InputSettings.EditorInputBehaviorInPlayMode _input;
        private int _rate;
        private GameObject _runner;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "cgs-smoke-" + Guid.NewGuid().ToString("N"));
            PreviewProfile.Begin(_root);
            _rate = Time.captureFramerate;
            _enabled = InputSystem.actions.enabled;
            _background = InputSystem.settings.backgroundBehavior;
            _input = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.actions.Enable();
        }

        [UnityTest]
        public IEnumerator BrowseToCustomGame()
        {
            yield return Run("games");
            Assert.AreEqual("Arcmage", CardGameManager.Current.Name);
        }

        [UnityTest]
        public IEnumerator DealAndDrag()
        {
            yield return Run("table");
            var manager = CgsNetManager.Instance;
            Assert.IsTrue(manager.IsListening, "The preview table is not hosted");
            Assert.AreEqual("127.0.0.1", manager.Transport.ConnectionData.ServerListenAddress);
            Assert.IsFalse(manager.Discovery.IsRunning, "The preview table is announced on the network");
        }

        [UnityTest]
        public IEnumerator SaveNamedDeck()
        {
            yield return Run("decks");
            var path = Directory.GetFiles(CardGameManager.Current.DecksDirectoryPath, "Deuces.*").Single();
            var deck = File.ReadAllText(path);
            StringAssert.Contains("2 of Clubs", deck);
            StringAssert.Contains("2 of Diamonds", deck);
        }

        [UnityTest]
        public IEnumerator ExploreCustomGame()
        {
            yield return Run("explore");
            Assert.AreEqual("Arcmage", CardGameManager.Current.Name);
        }

        [UnityTest]
        public IEnumerator ShowCustomGameTools()
        {
            yield return Run("create");
            Assert.AreEqual("Arcmage", CardGameManager.Current.Name);
        }

        [UnityTest]
        public IEnumerator MissingControlNamesStep()
        {
            LogAssert.Expect(LogType.Error, "CGS_DEMO_FAILED solo games move MissingControl: Timeout");
            yield return Run("games", true);
        }

        private IEnumerator Run(string name, bool missing = false)
        {
            foreach (var manager in Object.FindObjectsByType<CardGameManager>())
                Object.Destroy(manager.gameObject);
            yield return null;
            yield return SceneManager.LoadSceneAsync(Tags.MainMenuSceneIndex);
            if (name == "games" && !missing)
            {
                // Resolve after a layout change. A click at the old center must miss.
                yield return null;
                var previous = Object.FindObjectsByType<Button>().First(button =>
                    Enumerable.Range(0, button.onClick.GetPersistentEventCount()).Any(index =>
                        button.onClick.GetPersistentMethodName(index) == "SelectPrevious"));
                var rect = (RectTransform)previous.transform;
                rect.anchoredPosition += Vector2.right * rect.rect.width;
            }
            _runner = new GameObject(nameof(DemoStoryboardTests));
            Object.DontDestroyOnLoad(_runner);
            var done = false;
            var shot = missing
                ? @"{""id"":""games"",""steps"":[{""action"":""move"",""target"":""MissingControl"",""frames"":30,""expect"":""menu""}]}"
                : DemoPreview.ReadShot(name);
            _runner.AddComponent<DemoTrial>().Preview(shot, () => done = true, false, missing ? 1 : 120);
            var deadline = Time.realtimeSinceStartupAsDouble + 45;
            while (!done && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.IsTrue(done, $"Storyboard timed out in {name}");
            Assert.IsFalse(Directory.Exists(Path.Combine(_root, "solo")));
        }

        [UnityTest]
        public IEnumerator WaitForBothDecodedImages()
        {
            var game = new UnityCardGame(null, "MissingArt");
            Directory.CreateDirectory(game.GameDirectoryPath);
            game.LoadPreviewImages();
            Assert.IsTrue(game.HasPreviewImages);
            Assert.IsFalse(game.HasDecodedPreviewArtwork);
            var source = Path.Combine(Application.streamingAssetsPath, "Mahjong@www.cardgamesimulator.com");
            File.Copy(Path.Combine(source, "Banner.png"), game.BannerImageFilePath);
            yield return null;
            game.LoadPreviewImages();
            Assert.IsFalse(game.HasDecodedPreviewArtwork);
            File.Copy(Path.Combine(source, "CardBack.png"), game.CardBackImageFilePath);
            yield return null;
            game.LoadPreviewImages();
            Assert.IsTrue(game.HasDecodedPreviewArtwork);
            Object.Destroy(game.BannerImageSprite.texture);
            Object.Destroy(game.BannerImageSprite);
            Object.Destroy(game.CardBackImageSprite.texture);
            Object.Destroy(game.CardBackImageSprite);
        }

        [Test]
        public void PreferencesRemainPrivate()
        {
            var saved = UnityEngine.PlayerPrefs.GetInt("DeveloperMode", 0);
            Settings.DeveloperMode = saved != 1;
            Assert.AreEqual(saved, UnityEngine.PlayerPrefs.GetInt("DeveloperMode", 0));
            Assert.AreEqual(saved != 1, Settings.DeveloperMode);
            Assert.AreEqual(_root, PreviewProfile.DataPath);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_runner != null)
                Object.Destroy(_runner);
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();
            foreach (var manager in Object.FindObjectsByType<CardGameManager>())
                Object.Destroy(manager.gameObject);
            var empty = SceneManager.CreateScene("DemoCleanup" + Guid.NewGuid());
            var current = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(empty);
            if (current != empty)
                yield return SceneManager.UnloadSceneAsync(current);
            yield return null;
            Time.captureFramerate = _rate;
            if (!_enabled)
                InputSystem.actions.Disable();
            InputSystem.settings.backgroundBehavior = _background;
            InputSystem.settings.editorInputBehaviorInPlayMode = _input;
            PreviewProfile.End();
            Directory.Delete(_root, true);
        }
    }
}
#endif
