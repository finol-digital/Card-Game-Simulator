/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cgs.Localization;
using Cgs.Play;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;

namespace Tests.PlayMode
{
    /// <summary>The play settings are not cut off at the sides, whatever the shape of the screen.</summary>
    public class PlaySettingsFitTests
    {
        private const string PrefabPath = "Assets/Prefabs/Menus/Play Settings Menu.prefab";

        private string _language;
        private string _savedLanguage;
        private GameObject _menu;
        private Camera _camera;
        private RenderTexture _texture;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _savedLanguage = PlayerPrefs.HasKey(CgsLocaleSelector.PreferenceKey)
                ? PlayerPrefs.GetString(CgsLocaleSelector.PreferenceKey)
                : null;
            yield return LocalizationSettings.InitializationOperation;
            _language = LocalizationSettings.SelectedLocale.Identifier.Code;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            CloseMenu();
            yield return SelectLanguage(_language);
            // Without a saved language, CGS follows the device
            if (_savedLanguage != null)
                PlayerPrefs.SetString(CgsLocaleSelector.PreferenceKey, _savedLanguage);
            else
                PlayerPrefs.DeleteKey(CgsLocaleSelector.PreferenceKey);
            PlayerPrefs.Save();
        }

        private static IEnumerator SelectLanguage(string code)
        {
            CgsLocalization.SelectLanguage(code);
            for (var frame = 0; frame < 600 && LocalizationSettings.SelectedLocale.Identifier.Code != code; frame++)
                yield return null;
            Assert.AreEqual(code, LocalizationSettings.SelectedLocale.Identifier.Code);
            // Until then, the texts stay as they were
            yield return LocalizationSettings.StringDatabase.GetTableAsync(CgsLocalization.TableName);
        }

        private void OpenMenu(int width, int height)
        {
            _texture = new RenderTexture(width, height, 24);
            _camera = new GameObject("Play Settings Camera").AddComponent<Camera>();
            _camera.orthographic = true;
            _camera.targetTexture = _texture;
            _menu = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath));
            // Only the layout is used, without a game
            _menu.GetComponent<PlaySettingsMenu>().enabled = false;
            _menu.SetActive(true);
            var canvas = _menu.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = _camera;
            canvas.planeDistance = 10;
        }

        private void CloseMenu()
        {
            if (_menu != null)
                Object.DestroyImmediate(_menu);
            if (_camera != null)
                Object.DestroyImmediate(_camera.gameObject);
            if (_texture != null)
                Object.DestroyImmediate(_texture);
        }

        private static (float Left, float Right) EdgesOf(RectTransform rect, Transform relativeTo)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return (relativeTo.InverseTransformPoint(corners[0]).x, relativeTo.InverseTransformPoint(corners[2]).x);
        }

        [UnityTest]
        public IEnumerator NothingIsCutOffInAnyLanguage()
        {
            var problems = new List<string>();
            var languages = LocalizationSettings.AvailableLocales.Locales.Select(locale => locale.Identifier.Code);
            foreach (var language in languages.ToList())
            {
                yield return SelectLanguage(language);
                foreach (var (width, height) in new[] { (1080, 2520), (1080, 2340), (1080, 1920), (1536, 2048), (1920, 1080) })
                {
                    OpenMenu(width, height);
                    for (var frame = 0; frame < 5; frame++)
                        yield return null;
                    var title = _menu.GetComponentInChildren<CgsLocalizeStringEvent>().GetComponent<Text>();
                    Assert.AreEqual(language == "en", title.text == "Play Settings", "The language is shown");
                    Canvas.ForceUpdateCanvases();
                    FindProblems($"{language} at {width}x{height}", problems);
                    CloseMenu();
                }
            }

            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        private void FindProblems(string screen, List<string> problems)
        {
            var scroll = _menu.GetComponentInChildren<ScrollRect>();
            var view = EdgesOf(scroll.viewport, scroll.viewport);
            Assert.Greater(scroll.content.childCount, 5);
            foreach (var part in new[] { scroll.viewport }.Concat(_menu.GetComponentsInChildren<Button>()
                         .Select(button => (RectTransform)button.transform)))
            {
                var (left, right) = EdgesOf(part, _menu.transform);
                var canvas = ((RectTransform)_menu.transform).rect;
                if (left < canvas.xMin - 0.5f || right > canvas.xMax + 0.5f)
                    problems.Add($"{screen}: {part.name} is off the screen, at {left} to {right} of {canvas}");
            }

            foreach (var graphic in scroll.content.GetComponentsInChildren<Graphic>().Where(graphic => graphic.enabled))
            {
                var (left, right) = EdgesOf(graphic.rectTransform, scroll.viewport);
                var parent = graphic.transform.parent;
                var description = $"{screen}: {parent.parent.name}/{parent.name}/{graphic.name}";
                if (left < view.Left - 0.5f || right > view.Right + 0.5f)
                    problems.Add($"{description} is at {left} to {right} of {view.Left} to {view.Right}");
                if (graphic is Text text && !string.IsNullOrEmpty(text.text))
                    FindTextProblems(text, description, problems);
            }

            var title = (Text)_menu.GetComponentInChildren<CgsLocalizeStringEvent>().OnUpdateString.GetPersistentTarget(0);
            FindTextProblems(title, screen + ": title", problems);
        }

        private static void FindTextProblems(Text text, string description, List<string> problems)
        {
            if (text.cachedTextGenerator.characterCountVisible < text.text.Length)
                problems.Add($"{description} does not show all of {text.text}");
            var widest = WidestWord(text);
            if (widest > text.rectTransform.rect.width)
                problems.Add($"{description} breaks a word of {text.text}: {widest} > {text.rectTransform.rect.width}");
        }

        // A word that is wider than its text is broken in the middle
        private static float WidestWord(Text text)
        {
            // Chinese and Japanese have no spaces and can be broken anywhere
            if (text.text.Any(character => character is >= '\u3040' and <= '\u9fff'))
                return 0;
            var settings = text.GetGenerationSettings(Vector2.zero);
            if (text.resizeTextForBestFit)
            {
                settings.resizeTextForBestFit = false;
                settings.fontSize = text.cachedTextGenerator.fontSizeUsedForBestFit;
                settings.scaleFactor = 1;
            }

            return text.text.Split(' ').Max(word =>
                text.cachedTextGeneratorForLayout.GetPreferredWidth(word, settings)) / text.pixelsPerUnit;
        }
    }
}
#endif
