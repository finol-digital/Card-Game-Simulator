/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Cgs;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.UI;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace Tests.PlayMode
{
    public class ActionPanelViewportFitTests
    {
        // Each panel check waits about 220 frames across ten screen sizes and five tooltips, which can take longer
        // than the default three minutes where frames are slow, as in an Editor running in the background
        private const int PanelCheckTimeoutMs = 900000;

        private GameObject _container;
        private GameObject _eventSystem;
        private RenderTexture _cameraTarget;
        private bool _tooltipsEnabled;

        [SetUp]
        public void SetUp()
        {
            _tooltipsEnabled = Settings.ButtonTooltipsEnabled;
            Settings.ButtonTooltipsEnabled = true;
            _container = new GameObject("Action panel test");
            _container.SetActive(false);
            if (EventSystem.current == null)
                _eventSystem = new GameObject("Action panel events", typeof(EventSystem));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_container);
            if (_eventSystem != null)
                Object.DestroyImmediate(_eventSystem);
            if (_cameraTarget != null)
                Object.DestroyImmediate(_cameraTarget);
            Settings.ButtonTooltipsEnabled = _tooltipsEnabled;
        }

        [UnityTest]
        [Timeout(PanelCheckTimeoutMs)]
        public IEnumerator CardActionsAndTooltipsStayInViewport()
        {
            yield return CheckPanel("Card Viewer", "Card Action Panel");
        }

        [UnityTest]
        [Timeout(PanelCheckTimeoutMs)]
        public IEnumerator DockedCardActionsAndTooltipsStayInViewport()
        {
            yield return CheckPanel("Card Docked Viewer", "Card Action Panel");
        }

        [UnityTest]
        [Timeout(PanelCheckTimeoutMs)]
        public IEnumerator StackActionsAndTooltipsStayInViewport()
        {
            yield return CheckPanel("Playable Viewer", "Stack Action Panel");
        }

        [UnityTest]
        public IEnumerator AllActionPanelsAvoidMovingAndRotatedSelections()
        {
            foreach (var entry in new[] { ("Card Viewer", "Card Action Panel"),
                         ("Card Docked Viewer", "Card Action Panel"), ("Playable Viewer", "Stack Action Panel"),
                         ("Playable Viewer", "Die Action Panel"), ("Playable Viewer", "Counter Action Panel") })
            {
                _container.SetActive(false);
                var viewer = CreateViewer(entry.Item1);
                var viewport = (RectTransform)viewer.transform;
                viewport.sizeDelta = new Vector2(3200, 1800);
                var panel = viewer.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == entry.Item2);
                var fit = panel.GetComponent<ActionPanelViewportFit>();
                Assert.IsNotNull(fit, entry.ToString());
                panel.gameObject.SetActive(true);
                var target = (RectTransform)new GameObject("Selected object", typeof(RectTransform)).transform;
                target.SetParent(viewport, false);
                target.sizeDelta = new Vector2(240, 340);
                viewer.SetActive(true);
                _container.SetActive(true);
                yield return null;
                yield return null;
                var preferred = panel.anchoredPosition;
                var preferredBounds = BoundsIn(viewport, panel);
                target.localPosition = preferredBounds.center;
                fit.SetAvoidanceTarget(target);
                yield return null;
                AssertClearOfSelection(viewport, panel, target);
                Assert.AreEqual(preferred.y, panel.anchoredPosition.y, 0.1f, "Move horizontally only.");
                Assert.AreEqual(Vector3.one, panel.localScale, "Do not shrink when a side has room.");

                // Re-evaluate visual bounds after rotation, zoom, and movement without reselecting.
                target.localRotation = Quaternion.Euler(0, 0, 45);
                target.localScale = Vector3.one * 1.5f;
                yield return null;
                AssertClearOfSelection(viewport, panel, target);
                target.localPosition = new Vector2(viewport.rect.xMin + 250, preferredBounds.center.y);
                yield return null;
                AssertClearOfSelection(viewport, panel, target);
                target.localPosition = new Vector2(viewport.rect.xMax - 250, preferredBounds.center.y);
                yield return null;
                AssertClearOfSelection(viewport, panel, target);

                // A flip squeezes the card's width to nothing and back, which must not pull the panel along.
                target.localRotation = Quaternion.Euler(0, 0, 30);
                target.localScale = Vector3.one;
                target.localPosition = preferredBounds.center;
                yield return null;
                var beforeFlip = panel.anchoredPosition;
                Assert.AreNotEqual(preferred.x, beforeFlip.x);
                foreach (var flipScale in new[] { 0.5f, 0f, 0.5f, 1f })
                {
                    target.localScale = new Vector3(flipScale, 1, 1);
                    yield return null;
                    Assert.AreEqual(beforeFlip.x, panel.anchoredPosition.x, 0.1f, $"{entry} at flip {flipScale}");
                    Assert.AreEqual(beforeFlip.y, panel.anchoredPosition.y, 0.1f, $"{entry} at flip {flipScale}");
                }

                // The panel keeps the size its viewport gives it, whatever the selection's size or position.
                viewport.sizeDelta = new Vector2(800, 1800);
                fit.SetAvoidanceTarget(null);
                yield return null;
                yield return null;
                var narrowScale = panel.localScale;
                var narrowPosition = panel.anchoredPosition;
                fit.SetAvoidanceTarget(target);
                target.localRotation = Quaternion.identity;
                target.localScale = Vector3.one;
                foreach (var selection in new[] { new Vector2(240, 340), new Vector2(400, 800),
                             new Vector2(740, 200), new Vector2(800, 200), new Vector2(1000, 200) })
                {
                    target.sizeDelta = selection;
                    foreach (var x in new[] { viewport.rect.xMin + 150, viewport.rect.center.x, viewport.rect.xMax - 150 })
                    {
                        target.localPosition = new Vector2(x, preferredBounds.center.y);
                        yield return null;
                        Assert.AreEqual(narrowScale, panel.localScale, $"Keep one size for a {selection} selection.");
                        AssertInViewport(viewport, panel);
                    }
                }

                // A full-width selection leaves no room beside it, but shorter panels fit below it at full size.
                if (entry.Item2 != "Card Action Panel")
                {
                    target.sizeDelta = new Vector2(800, 200);
                    target.localPosition = new Vector2(viewport.rect.center.x, BoundsIn(viewport, panel).center.y);
                    fit.SetAvoidanceTarget(null);
                    yield return null;
                    target.localPosition = new Vector2(viewport.rect.center.x, BoundsIn(viewport, panel).center.y);
                    fit.SetAvoidanceTarget(target);
                    yield return null;
                    AssertClearOfSelection(viewport, panel, target);
                    Assert.Less(BoundsIn(viewport, panel).yMax, BoundsIn(viewport, target).yMin, entry.ToString());
                    Assert.AreEqual(narrowScale, panel.localScale, "Move below without shrinking.");
                }

                // No non-overlapping on-screen placement exists for a viewport-filling selection.
                target.sizeDelta = viewport.sizeDelta * 2;
                target.localPosition = viewport.rect.center;
                yield return null;
                Assert.AreEqual(narrowScale, panel.localScale, "Keep pointer actions reachable at full size.");
                Assert.AreEqual(narrowPosition.x, panel.anchoredPosition.x, 0.1f, "Stay put when nothing helps.");
                Assert.AreEqual(narrowPosition.y, panel.anchoredPosition.y, 0.1f, "Stay put when nothing helps.");

                viewport.sizeDelta = new Vector2(3200, 1800);
                target.sizeDelta = new Vector2(400, 800);
                fit.SetAvoidanceTarget(null);
                yield return null;
                Assert.AreEqual(preferred.x, panel.anchoredPosition.x, 0.1f);
                Assert.AreEqual(preferred.y, panel.anchoredPosition.y, 0.1f);
                Assert.AreEqual(Vector3.one, panel.localScale);

                target.localPosition = preferredBounds.center;
                fit.SetAvoidanceTarget(target);
                yield return null;
                AssertClearOfSelection(viewport, panel, target);
                Object.DestroyImmediate(target.gameObject);
                yield return null;
                Assert.AreEqual(preferred.x, panel.anchoredPosition.x, 0.1f,
                    "A deleted selection must release the panel.");
                Object.DestroyImmediate(viewer);
            }
        }

        [UnityTest]
        public IEnumerator AvoidanceUsesScreenBoundsAcrossScaledCanvasesAndCameras()
        {
            var cameraObject = new GameObject("Selection camera", typeof(Camera));
            cameraObject.transform.SetParent(_container.transform, false);
            var camera = cameraObject.GetComponent<Camera>();
            camera.enabled = false;
            camera.transform.localPosition = new Vector3(0, 0, -10);
            camera.orthographic = true;
            camera.orthographicSize = 450;
            _cameraTarget = new RenderTexture(1200, 900, 0);
            camera.targetTexture = _cameraTarget;
            camera.aspect = 1200f / 900;

            var source = new GameObject("Play area canvas", typeof(Canvas)).GetComponent<Canvas>();
            source.transform.SetParent(_container.transform, false);
            source.renderMode = RenderMode.WorldSpace;
            source.worldCamera = camera;
            source.transform.localPosition = Vector3.zero;
            source.transform.localScale = Vector3.one;
            var target = (RectTransform)new GameObject("Selection", typeof(RectTransform)).transform;
            target.SetParent(source.transform, false);
            target.sizeDelta = new Vector2(90, 90);
            target.localPosition = new Vector2(-30, 0);

            var destination = new GameObject("Actions canvas", typeof(Canvas)).GetComponent<Canvas>();
            destination.transform.SetParent(_container.transform, false);
            destination.renderMode = RenderMode.WorldSpace;
            var panelCameraObject = new GameObject("Actions camera", typeof(Camera));
            panelCameraObject.transform.SetParent(_container.transform, false);
            var panelCamera = panelCameraObject.GetComponent<Camera>();
            panelCamera.enabled = false;
            panelCamera.transform.localPosition = new Vector3(600, 450, -10);
            panelCamera.orthographic = true;
            panelCamera.orthographicSize = 450;
            panelCamera.targetTexture = _cameraTarget;
            panelCamera.aspect = 1200f / 900;
            destination.worldCamera = panelCamera;
            var viewport = (RectTransform)destination.transform;
            viewport.sizeDelta = new Vector2(800, 600);
            viewport.localScale = Vector3.one * 1.5f;
            viewport.localPosition = new Vector2(600, 450);
            var panel = (RectTransform)new GameObject("Actions", typeof(RectTransform)).transform;
            panel.SetParent(viewport, false);
            panel.sizeDelta = new Vector2(120, 100);
            var fit = panel.gameObject.AddComponent<ActionPanelViewportFit>();
            fit.SetAvoidanceTarget(target);
            _container.SetActive(true);
            yield return null;
            yield return null;
            Assert.Greater(panel.anchoredPosition.x, 0,
                $"Move right when that is the closer free side. Selection screen position: {camera.WorldToScreenPoint(target.position)}; " +
                $"panel position: {panel.position}; viewport: {viewport.rect}; camera pixels: {camera.pixelRect}.");
            AssertScreenBoundsDoNotOverlap(panel, target, panelCamera, camera);

            target.localPosition = new Vector2(30, 0);
            yield return null;
            Assert.Less(panel.anchoredPosition.x, 0, "Move left when the selection crosses the preferred position.");
            AssertScreenBoundsDoNotOverlap(panel, target, panelCamera, camera);

            source.transform.localScale = Vector3.one * 2;
            camera.orthographicSize = 300;
            yield return null;
            AssertScreenBoundsDoNotOverlap(panel, target, panelCamera, camera);
            panelCamera.transform.position += new Vector3(30, 0, 0);
            panelCamera.orthographicSize = 600;
            yield return null;
            AssertScreenBoundsDoNotOverlap(panel, target, panelCamera, camera);

            camera.transform.position = new Vector3(0, -1000, -10);
            yield return null;
            Assert.AreEqual(Vector2.zero, panel.anchoredPosition,
                "A selection outside the panel's vertical range must not displace the actions.");
        }

        private static ToolTip CreateShortcut(Transform parent, string action = Tags.PlayerCancel)
        {
            var button = new GameObject("Shortcut", typeof(RectTransform));
            button.transform.SetParent(parent, false);
            var tip = button.AddComponent<ToolTip>();
            using var serialized = new SerializedObject(tip);
            serialized.FindProperty("tooltipPrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Components/ToolTip.prefab");
            serialized.FindProperty("tooltip").stringValue = "Close";
            serialized.FindProperty("inputActionId").stringValue = action;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return tip;
        }

        private static string Content(ToolTip tip) => (string)typeof(ToolTip)
            .GetProperty("TooltipTextContent", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(tip);

        [Test]
        public void OnlyTopModalShowsShortcuts()
        {
            var instance = typeof(CardGameManager).GetProperty(nameof(CardGameManager.Instance));
            var previous = typeof(CardGameManager).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
            var managerObject = new GameObject("Manager");
            managerObject.SetActive(false);
            var manager = managerObject.AddComponent<CardGameManager>();
            try
            {
                instance.SetValue(null, manager);
                var scene = CreateShortcut(_container.transform);
                var settings = CreateShortcut(_container.transform, Tags.SettingsToolTips);
                var lower = new GameObject("Lower", typeof(Canvas)).GetComponent<Canvas>();
                var upper = new GameObject("Upper", typeof(Canvas)).GetComponent<Canvas>();
                lower.transform.SetParent(_container.transform);
                upper.transform.SetParent(_container.transform);
                upper.sortingOrder = 1;
                var lowerTip = CreateShortcut(lower.transform);
                var upperTip = CreateShortcut(upper.transform);
                var binding = Content(scene);
                Assert.IsNotEmpty(binding);
                manager.ModalCanvases.Add(lower);
                manager.ModalCanvases.Add(upper);
                Assert.IsEmpty(Content(scene));
                Assert.IsNotEmpty(Content(settings));
                Assert.IsEmpty(Content(lowerTip));
                Assert.AreEqual(binding, Content(upperTip));
                scene.OnPointerEnter(null);
                Assert.AreEqual("Close", Content(scene));
                upper.gameObject.SetActive(false);
                Assert.AreEqual(binding, Content(lowerTip));
                var menu = lower.gameObject.AddComponent<PlaySettingsMenu>();
                var field = new GameObject("Faces", typeof(RectTransform));
                field.transform.SetParent(lower.transform, false);
                var input = field.AddComponent<UnityEngine.UI.InputField>();
                using var serialized = new SerializedObject(menu);
                serialized.FindProperty("dieFaceCountInputField").objectReferenceValue = input;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                EventSystem.current.SetSelectedGameObject(field);
                Assert.IsFalse(input.isFocused);
                Assert.IsEmpty(Content(lowerTip));
                EventSystem.current.SetSelectedGameObject(null);
                Assert.AreEqual(binding, Content(lowerTip));
                lower.gameObject.SetActive(false);
                Assert.AreEqual($"Close\n{binding}", Content(scene));
            }
            finally
            {
                instance.SetValue(null, previous);
                Object.DestroyImmediate(managerObject);
            }
        }

        [UnityTest]
        public IEnumerator ViewerSelectionsMoveTheirActionPanels()
        {
            var showActions = PlaySettings.ShowActionsMenu;
            var previousGame = CardGameManager.Current;
            var currentGameProperty = typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current));
            var testGame = new UnityCardGame(null, "action_panel_selection_test");
            var texture = new Texture2D(2, 2);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.one * 0.5f);
            var card = new UnityCard(testGame, System.Guid.NewGuid().ToString(),
                "Action panel test card", string.Empty, new(), false) { ImageSprite = sprite };
            try
            {
                currentGameProperty.SetValue(null, testGame);
                testGame.Add(card, false);
                PlaySettings.ShowActionsMenu = true;
                var sceneTip = CreateShortcut(_container.transform);
                var dockedTip = CreateShortcut(_container.transform, Tags.ViewerSelectNext);
                var moreTip = CreateShortcut(_container.transform, Tags.ViewerMore);
                var previousPage = CreateShortcut(_container.transform, Tags.CardsPagePrevious);
                var nextPage = CreateShortcut(_container.transform, Tags.CardsPageNext);
                var edit = CreateShortcut(_container.transform, Tags.CardsEdit);
                edit.gameObject.AddComponent<Cgs.Cards.CardEditorManager>().enabled = false;
                var delete = CreateShortcut(_container.transform, Tags.PlayerDelete);
                delete.gameObject.AddComponent<Cgs.Cards.CardDeletionManager>().enabled = false;
                var binding = Content(sceneTip);
                Assert.IsNotEmpty(binding);
                foreach (var isCard in new[] { true, false })
                {
                    _container.SetActive(false);
                    var viewer = CreateViewer(isCard ? "Card Viewer" : "Playable Viewer", true);
                    var viewerTip = CreateShortcut(viewer.transform);
                    var rollTip = isCard ? null : CreateShortcut(viewer.transform, Tags.PlayerSubmit);
                    var zoomViewer = isCard ? null : CreateViewer("Card Viewer", true);
                    var viewport = (RectTransform)viewer.transform;
                    viewport.sizeDelta = new Vector2(3200, 1800);
                    var panelName = isCard ? "Card Action Panel" : "Die Action Panel";
                    var panel = viewer.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == panelName);
                    panel.gameObject.SetActive(true);
                    var prefabName = isCard ? "Card Model" : "Die";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                        $"Assets/Prefabs/CardGameView/Multiplayer/{prefabName}.prefab");
                    var selected = Object.Instantiate(prefab, viewport);
                    foreach (var behaviour in selected.GetComponentsInChildren<MonoBehaviour>(true))
                        behaviour.enabled = false;
                    var selectedRect = (RectTransform)selected.transform;
                    selectedRect.sizeDelta = new Vector2(240, 340);
                    viewer.SetActive(true);
                    selected.SetActive(true);
                    _container.SetActive(true);
                    yield return null;
                    yield return null;
                    var preferred = panel.anchoredPosition;
                    selectedRect.localPosition = BoundsIn(viewport, panel).center;
                    var visual = selectedRect;
                    if (isCard)
                    {
                        var model = selected.GetComponent<CardModel>();
                        model.Value = card;
                        model.DefaultAction = CardActionPanel.Move;
                        Assert.AreSame(viewer.GetComponent<CardViewer>(), CardViewer.Instance);
                        CardViewer.Instance.IsActionable = true;
                        CardViewer.Instance.SelectedCardModel = model;

                        var moveIcon = panel.GetComponentsInChildren<Transform>(true)
                            .Single(t => t.name == "Move Button").GetChild(0).GetChild(0)
                            .GetComponent<UnityEngine.UI.Image>();
                        Assert.AreEqual(Color.green, moveIcon.color);
                        model.DefaultAction = CardActionPanel.Flip;
                        panel.GetComponent<CardActionPanel>().Show();
                        Assert.AreEqual(Color.white, moveIcon.color);
                    }
                    else
                    {
                        visual = selected.GetComponent<LocalPiecePresentation>().Visual.rectTransform;
                        visual.localScale = Vector3.one * 2;
                        Assert.AreSame(viewer.GetComponent<PlayableViewer>(), PlayableViewer.Instance);
                        PlayableViewer.Instance.SelectedPlayable = selected.GetComponent<Die>();
                    }

                    yield return null;
                    Assert.IsEmpty(Content(sceneTip));
                    if (isCard)
                    {
                        Assert.IsNotEmpty(Content(dockedTip));
                        Assert.IsNotEmpty(Content(moreTip));
                        Assert.IsNotEmpty(Content(previousPage));
                        Assert.IsNotEmpty(Content(nextPage));
                        Assert.IsNotEmpty(Content(edit));
                        Assert.IsNotEmpty(Content(delete));
                    }
                    Assert.AreEqual(binding, Content(viewerTip));
                    if (!isCard)
                    {
                        zoomViewer.SetActive(true);
                        var cardViewer = zoomViewer.GetComponent<CardViewer>();
                        Assert.AreSame(cardViewer, CardViewer.Instance);
                        cardViewer.Zoom = true;
                        Assert.IsTrue(CardViewer.IsZoomed);
                        Assert.IsNotEmpty(Content(rollTip));
                        Assert.IsEmpty(Content(sceneTip));
                        Object.DestroyImmediate(zoomViewer);
                        using var serialized = new SerializedObject(PlayableViewer.Instance);
                        var field = (UnityEngine.UI.InputField)serialized.FindProperty("dieValueInputField")
                            .objectReferenceValue;
                        field.enabled = false;
                        EventSystem.current.SetSelectedGameObject(field.gameObject);
                        Assert.IsFalse(field.isFocused);
                        Assert.IsEmpty(Content(viewerTip));
                        EventSystem.current.SetSelectedGameObject(null);
                        Assert.AreEqual(binding, Content(viewerTip));
                    }
                    Assert.IsTrue(panel.GetComponent<CanvasGroup>().interactable);
                    Assert.AreEqual(1, panel.GetComponent<CanvasGroup>().alpha);
                    AssertClearOfSelection(viewport, panel, visual);
                    Assert.AreNotEqual(preferred.x, panel.anchoredPosition.x);
                    if (isCard)
                    {
                        CardViewer.Instance.IsVisible = false;
                        Assert.IsFalse(CardViewer.WasShown);
                        Assert.IsNotEmpty(Content(edit));
                        Assert.IsNotEmpty(Content(delete));
                        CardViewer.Instance.SelectedCardModel = null;
                        Assert.IsEmpty(Content(edit));
                        Assert.IsEmpty(Content(delete));
                    }
                    else
                        PlayableViewer.Instance.SelectedPlayable = null;
                    yield return null;
                    Assert.IsFalse(panel.GetComponent<CanvasGroup>().interactable);
                    Assert.AreEqual(binding, Content(sceneTip));
                    Assert.AreEqual(preferred.x, panel.anchoredPosition.x, 0.1f);
                    Object.DestroyImmediate(viewer);
                }
            }
            finally
            {
                if (CardViewer.Instance != null)
                    CardViewer.Instance.SelectedCardModel = null;
                Object.DestroyImmediate(_container);
                currentGameProperty.SetValue(null, previousGame);
                PlaySettings.ShowActionsMenu = showActions;
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(texture);
            }
        }

        private static void AssertScreenBoundsDoNotOverlap(RectTransform panel, RectTransform target,
            Camera panelCamera, Camera targetCamera)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var points = corners.Select(targetCamera.WorldToScreenPoint).ToArray();
            var selectedBounds = Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y),
                points.Max(p => p.x), points.Max(p => p.y));
            panel.GetWorldCorners(corners);
            points = corners.Select(panelCamera.WorldToScreenPoint).ToArray();
            var panelBounds = Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y),
                points.Max(p => p.x), points.Max(p => p.y));
            Assert.IsFalse(panelBounds.Overlaps(selectedBounds), $"{panelBounds} covers {selectedBounds}");
        }

        private static void AssertClearOfSelection(RectTransform viewport, RectTransform panel, RectTransform target)
        {
            var panelBounds = BoundsIn(viewport, panel);
            var targetBounds = BoundsIn(viewport, target);
            Assert.IsFalse(panelBounds.Overlaps(targetBounds), $"{panel.name}: {panelBounds} covers {targetBounds}");
            AssertInViewport(viewport, panel);
        }

        private static void AssertInViewport(RectTransform viewport, RectTransform panel)
        {
            var panelBounds = BoundsIn(viewport, panel);
            Assert.GreaterOrEqual(panelBounds.xMin, viewport.rect.xMin - 0.1f);
            Assert.LessOrEqual(panelBounds.xMax, viewport.rect.xMax + 0.1f);
            Assert.GreaterOrEqual(panelBounds.yMin, viewport.rect.yMin + 20 - 0.1f);
            Assert.LessOrEqual(panelBounds.yMax, viewport.rect.yMax - 160 + 0.1f);
            Assert.Greater(panel.localScale.x, 0, "Actions must remain visible.");
        }

        private IEnumerator CheckPanel(string prefabName, string panelName)
        {
            var viewer = CreateViewer(prefabName);
            var viewport = (RectTransform)viewer.transform;
            var panel = viewer.GetComponentsInChildren<RectTransform>(true).Single(t => t.name == panelName);
            var preferredPositionX = panel.anchoredPosition.x;
            Assert.IsNotNull(panel.GetComponent<ActionPanelViewportFit>());
            Assert.LessOrEqual(panel.rect.height, 900, "Single-line hints should allow a compact panel.");
            panel.gameObject.SetActive(true);
            viewer.SetActive(true);
            _container.SetActive(true);

            // Includes the review's reference height, a shorter ultrawide canvas, narrow portrait,
            // and a return to the original size to catch cumulative scale/position drift.
            foreach (var size in new[] {new Vector2(3200, 1800), new Vector2(1920, 1080),
                         new Vector2(1280, 800), new Vector2(2560, 820), new Vector2(1080, 1920), new Vector2(800, 1920), new Vector2(480, 1920),
                         new Vector2(320, 1920), new Vector2(1080, 1920), new Vector2(3200, 1800)})
            {
                viewport.sizeDelta = size;
                yield return null;
                yield return null;
                var panelBounds = BoundsIn(viewport, panel);
                Assert.GreaterOrEqual(panelBounds.xMin, viewport.rect.xMin - 0.1f, $"{prefabName} at {size}");
                Assert.LessOrEqual(panelBounds.xMax, viewport.rect.xMax + 0.1f, $"{prefabName} at {size}");
                Assert.GreaterOrEqual(panelBounds.yMin, viewport.rect.yMin + 20 - 0.1f);
                Assert.LessOrEqual(panelBounds.yMax, viewport.rect.yMax - 160 + 0.1f);
                if (panelName == "Card Action Panel")
                {
                    foreach (var viewerMode in viewer.GetComponentsInChildren<RectTransform>(true)
                                 .Where(t => t.name is "Minimal" or "Expanded"))
                    {
                        var viewerBounds = BoundsIn(viewport, viewerMode);
                        Assert.AreEqual(viewerBounds.yMin - 20, panelBounds.yMax, 0.1f,
                            $"{prefabName} {viewerMode.name} must leave a small gap above the actions at {size}.");
                    }
                }

                var buttons = panel.GetComponentsInChildren<UnityEngine.UI.Button>();
                Assert.AreEqual(5, buttons.Length);
                foreach (var button in buttons)
                {
                    var tooltip = button.GetComponentInChildren<ToolTip>();
                    Assert.IsNotNull(tooltip);
                    tooltip.OnPointerEnter(null);
                    yield return null;
                    yield return null;
                    var tipObject = (GameObject)typeof(ToolTip).GetField("_toolTipGameObject",
                        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(tooltip);
                    Assert.IsNotNull(tipObject, $"{prefabName}: {button.name} must create its tooltip.");
                    var tipRect = (RectTransform)tipObject.transform;
                    AssertSingleLine(tipObject);
                    StringAssert.DoesNotContain("…", tipObject.GetComponentInChildren<UnityEngine.UI.Text>().text,
                        "Standard action hints fit the panel and must not be truncated.");
                    var tipBounds = BoundsIn(viewport, tipRect);
                    Assert.GreaterOrEqual(tipBounds.xMin, viewport.rect.xMin - 0.1f, button.name);
                    Assert.LessOrEqual(tipBounds.xMax, viewport.rect.xMax + 0.1f, button.name);
                    Assert.GreaterOrEqual(tipBounds.yMin, viewport.rect.yMin - 0.1f, button.name);
                    Assert.LessOrEqual(tipBounds.yMax, viewport.rect.yMax + 0.1f, button.name);
                    foreach (var other in buttons)
                    {
                        // The tooltip may touch its own button's decorative padding, but not its label.
                        var content = other == button ? other.transform.Find("Label") : other.transform;
                        var buttonBounds = BoundsIn(viewport, (RectTransform)content);
                        var overlapHeight = Mathf.Min(tipBounds.yMax, buttonBounds.yMax)
                                            - Mathf.Max(tipBounds.yMin, buttonBounds.yMin);
                        Assert.LessOrEqual(overlapHeight, 0.1f,
                            $"{button.name} tooltip {tipBounds} overlaps {other.name} {buttonBounds} at {size}.");
                    }
                    tooltip.OnPointerExit(null);
                    yield return null;
                    yield return null;
                    StringAssert.DoesNotContain("…", tipObject.GetComponentInChildren<UnityEngine.UI.Text>().text,
                        "A short shortcut must not be truncated due to fractional text widths.");
                }

                if (Mathf.Approximately(size.y, 1800))
                {
                    Assert.AreEqual(Vector3.one, panel.localScale, "Restore full size when space returns.");
                    Assert.AreEqual(preferredPositionX, panel.anchoredPosition.x, 0.1f,
                        "Restore the preferred horizontal position when space returns.");
                }
            }

            var longTooltip = panel.GetComponentsInChildren<ToolTip>()[0];
            longTooltip.enabled = false;
            var serialized = new SerializedObject(longTooltip);
            // This fixture supplies literal stress text instead of the prefab's
            // localized action description. Rebind after changing that contract.
            serialized.FindProperty("localizationKey").stringValue = string.Empty;
            serialized.FindProperty("tooltip").stringValue = string.Join(" ", Enumerable.Repeat(
                "A long action description that must stay on one line", 10));
            serialized.ApplyModifiedPropertiesWithoutUndo();
            longTooltip.enabled = true;
            longTooltip.OnPointerEnter(null);
            yield return null;
            yield return null;
            var longTipObject = (GameObject)typeof(ToolTip).GetField("_toolTipGameObject",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(longTooltip);
            AssertSingleLine(longTipObject);
            StringAssert.EndsWith("…", longTipObject.GetComponentInChildren<UnityEngine.UI.Text>().text);
            Assert.Greater(((RectTransform)longTipObject.transform).rect.width, 500,
                "Long hints should use the panel width before truncating.");
            var longLabel = longTipObject.GetComponentInChildren<UnityEngine.UI.Text>();
            longLabel.fontSize += 4;
            yield return null;
            yield return null;
            AssertSingleLine(longTipObject);
            StringAssert.EndsWith("…", longLabel.text,
                "Font metric changes must recompute truncation even when content and bounds are unchanged.");
            longTooltip.OnPointerExit(null);
        }

        private GameObject CreateViewer(string prefabName, bool keepSelectionBehaviour = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                $"Assets/Prefabs/CardGameView/Viewer/{prefabName}.prefab");
            var viewer = Object.Instantiate(prefab, _container.transform);
            // Exercise the real UI assets without starting a game or connecting multiplayer.
            foreach (var behaviour in viewer.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (keepSelectionBehaviour && behaviour is CardViewer or PlayableViewer or CardActionPanel)
                {
                    // Keep real selection/redisplay methods without starting a game or subscribing input.
                    behaviour.enabled = false;
                    continue;
                }
                if (behaviour is ToolTip || behaviour is ActionPanelViewportFit
                                        || behaviour is UIBehaviour)
                    continue;
                Object.DestroyImmediate(behaviour);
            }

            viewer.GetComponent<UnityEngine.UI.CanvasScaler>().enabled = false;
            viewer.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var viewport = (RectTransform)viewer.transform;
            viewport.localScale = Vector3.one;
            return viewer;
        }

        private static void AssertSingleLine(GameObject tooltip)
        {
            var text = tooltip.GetComponentInChildren<UnityEngine.UI.Text>();
            Assert.IsNotEmpty(text.text);
            StringAssert.DoesNotContain("\n", text.text);
            Assert.LessOrEqual(text.preferredWidth, text.rectTransform.rect.width + 0.1f,
                "Truncated text must fit horizontally without clipping.");
            Assert.LessOrEqual(((RectTransform)tooltip.transform).rect.height, 60,
                "Hints must occupy only one line, including their shortcut.");
        }

        private static Rect BoundsIn(RectTransform viewport, RectTransform target)
        {
            var corners = new Vector3[4];
            target.GetWorldCorners(corners);
            var points = corners.Select(viewport.InverseTransformPoint).ToArray();
            return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y),
                points.Max(p => p.x), points.Max(p => p.y));
        }
    }
}
#endif
