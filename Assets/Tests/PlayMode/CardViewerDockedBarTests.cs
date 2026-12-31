/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Localization;
using Cgs.Play;
using Cgs.UI;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Tests.PlayMode
{
    public class CardViewerDockedBarTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string ViewerPath = "Assets/Prefabs/CardGameView/Viewer/Card Docked Viewer.prefab";
        private const string BarPath = "Assets/Prefabs/CardGameView/Viewer/Docked.prefab";

        private GameObject _root;
        private CardViewer _viewer;
        private UnityCardGame _game;
        private UnityCardGame _previousGame;

        [SetUp]
        public void SetUp()
        {
            _previousGame = CardGameManager.Current;
            _game = new UnityCardGame(null, "docked_bar_tests");
            _game.CardProperties.Add(new PropertyDef("cost", PropertyType.String, "Cost"));
            _game.CardProperties.Add(new PropertyDef("rules", PropertyType.String, "Rules"));
            SetCurrent(_game);
            _root = new GameObject("Docked bar tests", typeof(Canvas));
            _root.SetActive(false);
            _viewer = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ViewerPath), _root.transform)
                .GetComponent<CardViewer>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            SetCurrent(_previousGame);
        }

        [Test]
        public void ArrowsSelectCardsAndTheDropdownIsGone()
        {
            var bar = AssetDatabase.LoadAssetAtPath<GameObject>(BarPath);
            Assert.That(bar.GetComponentsInChildren<Dropdown>(true), Is.Empty);
            var methods = bar.GetComponentsInChildren<Button>(true)
                .SelectMany(button => Enumerable.Range(0, button.onClick.GetPersistentEventCount())
                    .Select(index => button.onClick.GetPersistentMethodName(index))).ToList();
            Assert.That(methods, Does.Contain(nameof(CardViewer.SelectPreviousCard)));
            Assert.That(methods, Does.Contain(nameof(CardViewer.SelectNextCard)));
            Assert.That(methods, Has.None.Contains("Property"));
        }

        [Test]
        public void DockedViewerHasNoMaximalView()
        {
            var bar = AssetDatabase.LoadAssetAtPath<GameObject>(BarPath);
            Assert.That(bar.GetComponentsInChildren<Button>(true).Select(button => button.name),
                Has.None.EqualTo("Maximize Button"));
            Assert.That(_viewer.transform.Find("Maximal"), Is.Null);

            _viewer.SetMode((int)CardViewerMode.Maximal);

            Assert.That(_viewer.Mode, Is.EqualTo(CardViewerMode.Expanded));
        }

        [Test]
        public void SelectingCardsUsesTheZoomViewButtons()
        {
            var previous = 0;
            var next = 0;
            _viewer.PreviousButton.onClick.AddListener(() => previous++);
            _viewer.NextButton.onClick.AddListener(() => next++);

            _viewer.SelectPreviousCard();
            _viewer.SelectNextCard();
            _viewer.SelectNextCard();

            Assert.That(previous, Is.EqualTo(1));
            Assert.That(next, Is.EqualTo(2));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ShortcutSelectsCardsOnlyWhereTheScreenSupportsIt(bool canSelectCards)
        {
            _viewer.ButtonsPanel.gameObject.SetActive(canSelectCards);

            Assert.That(typeof(CardViewer).GetProperty("CanSelectCards", PrivateInstance).GetValue(_viewer),
                Is.EqualTo(canSelectCards));
        }

        [Test]
        public void BarListsEveryPropertyOfTheSelectedCard()
        {
            var list = new GameObject("List", typeof(RectTransform)).AddComponent<Text>();
            list.transform.SetParent(_root.transform);
            SetField(_viewer, "propertyListText", list);
            SetField(_viewer, "_isVisible", true);
            SetField(_viewer, "_selectedCardModel", CreateCard());
            foreach (var (name, values) in new[]
                     {
                         ("PropertyPaths", new[] { "Set", "Id", "cost", "rules" }),
                         ("PropertyLabels", new[] { "Set", "Id", "Cost", "Rules" })
                     })
                ((List<string>)typeof(CardViewer).GetProperty(name, PrivateInstance).GetValue(_viewer))
                    .AddRange(values);

            typeof(CardViewer).GetMethod("ResetPropertyListText", PrivateInstance).Invoke(_viewer, null);

            var lines = list.text.Split('\n');
            Assert.That(lines, Has.Length.EqualTo(4));
            Assert.That(lines[0], Does.StartWith("<b>"));
            Assert.That(lines[1], Does.StartWith("<b>").And.EndsWith("</b> card-1"));
            Assert.That(lines[2], Is.EqualTo("<b><color=#FFD27F>Cost:</color></b> 3"));
            Assert.That(lines[3], Is.EqualTo("<b><color=#FFD27F>Rules:</color></b> Draw a card"));
        }

        [TestCase("Set: Core (C1)", "Core (C1)", "Set:", " ")]
        [TestCase("Identifiant : 42", "42", "Identifiant :", " ")]
        [TestCase("ID：42", "42", "ID：", "")]
        [TestCase("Cost: ", "", "Cost:", " ")]
        [TestCase("Cost: ", null, "Cost:", " ")]
        public void OnlyThePropertyNameIsEmphasized(string line, string value, string label, string space)
        {
            var formatted = LabeledText.FormatLine(line, value);

            Assert.That(formatted, Is.EqualTo("<b><color=#FFD27F>" + label + "</color></b>" + space + value));
        }

        [TestCase("Pan: Drag.\r\nZoom / Rotate: Press T: hold.",
            "<b><color=#FFD27F>Pan:</color></b> Drag.\n<b><color=#FFD27F>Zoom / Rotate:</color></b> Press T: hold.")]
        [TestCase("Zoomer : pincez.", "<b><color=#FFD27F>Zoomer :</color></b> pincez.")]
        [TestCase("ズーム：ピンチ。", "<b><color=#FFD27F>ズーム：</color></b>ピンチ。")]
        [TestCase("No label", "No label")]
        public void EveryLineOfHelpEmphasizesItsLabel(string text, string expected)
        {
            Assert.That(LabeledText.FormatLines(text), Is.EqualTo(expected));
        }

        [Test]
        public void PlayHelpEmphasizesItsLabels()
        {
            var menu = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Menus/Play Help Menu.prefab")
                .GetComponent<PlayHelpMenu>();
            var prefabText = (Text)typeof(PlayHelpMenu).GetField("helpText", PrivateInstance).GetValue(menu);
            Assert.That(prefabText.supportRichText, Is.True);
            Assert.That(prefabText.font.name, Is.EqualTo("OpenSans-Regular"));

            var text = Object.Instantiate(prefabText, _root.transform);
            LocalizedUiText.Set(text, new UiMessage("test.missing", "Pan: Drag."), LabeledText.FormatLines);

            Assert.That(text.text, Is.EqualTo("<b><color=#FFD27F>Pan:</color></b> Drag."));
        }

        [TestCase("Draw a card", "Draw a card")]
        [TestCase("<b>Flash</b> <i>(Fast)</i>", "<b>Flash</b> <i>(Fast)</i>")]
        [TestCase("<Flash> 1 < 2", "<Flash> 1 < 2")]
        [TestCase("<b>Tap</b> <quad size=20 />", "<b>Tap</b> <quad size=20 />")]
        [TestCase("<b>Flash", "<<b></b>b>Flash")]
        [TestCase("Flash</i>", "Flash<<b></b>/i>")]
        [TestCase("<b><i>x</b></i>", "<<b></b>b><<b></b>i>x<<b></b>/b><<b></b>/i>")]
        public void UnbalancedMarkupInCardDataIsShownLiterally(string text, string expected)
        {
            var safe = LabeledText.SafeMarkup(text);

            Assert.That(safe, Is.EqualTo(expected));
        }

        [TestCase(Tags.ViewerSelectPrevious)]
        [TestCase(Tags.ViewerSelectNext)]
        public void SelectingCardsDoesNotShareAShortcutWithEditingOrDeletingThem(string selectAction)
        {
            var paths = InputSystem.actions.FindAction(selectAction).bindings.Select(binding => binding.path).ToList();
            foreach (var action in new[] { Tags.CardsEdit, Tags.PlayerDelete })
                Assert.That(InputSystem.actions.FindAction(action).bindings.Select(binding => binding.path)
                    .Intersect(paths), Is.Empty, action);
        }

        [Test]
        public void MoreAndLessScrollTheList()
        {
            var area = new GameObject("Area", typeof(RectTransform)).AddComponent<ScrollRect>();
            area.transform.SetParent(_root.transform, false);
            ((RectTransform)area.transform).sizeDelta = new Vector2(100, 100);
            var list = new GameObject("List", typeof(RectTransform)).AddComponent<Text>();
            list.transform.SetParent(area.transform, false);
            list.rectTransform.sizeDelta = new Vector2(100, 500);
            area.viewport = (RectTransform)area.transform;
            area.content = list.rectTransform;
            SetField(_viewer, "propertyListText", list);
            _viewer.gameObject.SetActive(false);
            _root.SetActive(true);
            area.verticalNormalizedPosition = 1;
            var scroll = typeof(CardViewer).GetMethod("ScrollPropertyList", PrivateInstance);

            scroll.Invoke(_viewer, new object[] { -0.8f });
            Assert.That(area.verticalNormalizedPosition, Is.EqualTo(0.8f).Within(0.01f));
            scroll.Invoke(_viewer, new object[] { 0.8f });
            Assert.That(area.verticalNormalizedPosition, Is.EqualTo(1).Within(0.01f));
        }

        [Test]
        public void BarTooltipsHideWithoutASelectedCard()
        {
            var tooltips = AssetDatabase.LoadAssetAtPath<GameObject>(BarPath).GetComponentsInChildren<ToolTip>(true);
            Assert.That(tooltips, Is.Not.Empty);
            foreach (var tooltip in tooltips)
                Assert.That(new SerializedObject(tooltip).FindProperty("hideWithoutSelectedCard").boolValue, Is.True);
        }

        private CardModel CreateCard()
        {
            var cardObject = new GameObject("Card", typeof(RectTransform));
            cardObject.transform.SetParent(_root.transform);
            cardObject.AddComponent<Image>();
            cardObject.AddComponent<NetworkObject>();
            var model = cardObject.AddComponent<CardModel>();
            var label = new GameObject("Card name", typeof(RectTransform)).AddComponent<Text>();
            label.transform.SetParent(cardObject.transform);
            SetField(model, "nameLabel", label.gameObject);
            SetField(model, "nameText", label);
            var properties = new Dictionary<string, PropertyDefValuePair>
            {
                ["cost"] = new() { Def = _game.CardProperties[0], Value = "3" },
                ["rules"] = new() { Def = _game.CardProperties[1], Value = "Draw a card" }
            };
            var card = new UnityCard(_game, "card-1", "First card", Set.DefaultCode, properties, false);
            _game.Add(card, false);
            model.Value = card;
            return model;
        }

        private static void SetField(object target, string name, object value) =>
            target.GetType().GetField(name, PrivateInstance).SetValue(target, value);

        private static void SetCurrent(UnityCardGame game) =>
            typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current)).SetValue(null, game);
    }
}
#endif
