/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Cgs;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.GameContent;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Tests.PlayMode
{
    public class SearchResultDragTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const float PruneWaitSeconds = 1f;

        private GameObject _root;
        private GameObject _eventsObject;
        private RectTransform _results;
        private UnityCardGame _game;
        private UnityCardGame _previousGame;
        private object _previousManager;
        private object _previousViewer;

        [SetUp]
        public void SetUp()
        {
            _previousGame = CardGameManager.Current;
            _previousManager = typeof(CardGameManager).GetField("_instance", PrivateStatic).GetValue(null);
            _previousViewer = typeof(CardViewer).GetField("_instance", PrivateStatic).GetValue(null);
            _game = new UnityCardGame(null, "search_result_drag_tests")
            {
                CardSize = new Float2(2, 3), CardProperties = new List<PropertyDef>()
            };
            typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current)).SetValue(null, _game);

            _eventsObject = new GameObject("Search result drag events", typeof(EventSystem));
            _root = new GameObject("Search result drag tests", typeof(Canvas));
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var managerObject = Child("Inactive manager");
            managerObject.SetActive(false);
            var manager = managerObject.AddComponent<CardGameManager>();
            manager.CardCanvases.Add(canvas);
            typeof(CardGameManager).GetField("_instance", PrivateStatic).SetValue(null, manager);

            var viewerObject = Child("Inactive viewer");
            viewerObject.SetActive(false);
            var viewer = viewerObject.AddComponent<CardViewer>();
            SetField(viewer, "preview", Child("Preview", viewerObject.transform).AddComponent<CanvasGroup>());
            // Tooltips left by earlier tests ask the viewer whether it is zoomed
            var zoomPanel = Child("Zoom panel", viewerObject.transform);
            zoomPanel.SetActive(false);
            SetField(viewer, "zoomPanel", zoomPanel.transform);
            typeof(CardViewer).GetField("_instance", PrivateStatic).SetValue(null, viewer);

            _results = (RectTransform)Child("Search results").transform;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_eventsObject);
            typeof(CardGameManager).GetProperty(nameof(CardGameManager.Current)).SetValue(null, _previousGame);
            typeof(CardGameManager).GetField("_instance", PrivateStatic).SetValue(null, _previousManager);
            typeof(CardViewer).GetField("_instance", PrivateStatic).SetValue(null, _previousViewer);
        }

        [UnityTest]
        public IEnumerator DraggingSearchResultIntoDeckKeepsSourceCard()
        {
            var source = CreateCardModel(_results);
            source.DoesCloneOnDrag = true;
            var zone = Child("Deck zone");
            zone.AddComponent<NetworkObject>().AutoObjectParentSync = false;
            var cardZone = zone.AddComponent<CardZone>();
            cardZone.Type = CardZoneType.Vertical;
            yield return null;

            var eventData = new PointerEventData(EventSystem.current)
            {
                pointerId = 0,
                position = RectTransformUtility.WorldToScreenPoint(null, source.transform.position)
            };
            source.OnPointerDown(eventData);
            source.OnBeginDrag(eventData);
            var clone = CardModel.GetPointerDrag(eventData);
            Assert.IsNotNull(clone);
            Assert.AreNotSame(source, clone);
            Assert.IsEmpty(source.PointerPositions);
            Assert.IsFalse((bool)typeof(CgsNetPlayable).GetProperty("DidDrag", PrivateInstance).GetValue(source));

            cardZone.OnPointerEnter(eventData);
            Assert.AreSame(cardZone, clone.PlaceHolderCardZone);
            clone.OnEndDrag(eventData);

            var elapsed = 0f;
            while (elapsed < PruneWaitSeconds || (clone != null && clone.transform.parent != zone.transform))
            {
                Assert.Less(elapsed, PruneWaitSeconds * 5);
                elapsed += Time.deltaTime;
                yield return null;
            }

            Assert.IsTrue(source != null);
            Assert.AreSame(_results, source.transform.parent);
            Assert.IsFalse(source.ToDelete);
            Assert.IsTrue(clone != null);
            Assert.AreSame(zone.transform, clone.transform.parent);
        }

        [UnityTest]
        public IEnumerator PlaceHolderCanShowLocalizedArtWithoutOtherArt()
        {
            var cardModel = CreateCardModel(_results);
            var zone = Child("Area zone");
            zone.AddComponent<NetworkObject>().AutoObjectParentSync = false;
            var cardZone = zone.AddComponent<CardZone>();
            cardZone.Type = CardZoneType.Area;
            yield return null;
            Assert.IsNull(cardModel.Value.ImageSprite);

            cardModel.PlaceHolderCardZone = cardZone;
            var image = cardModel.PlaceHolder.GetComponentInChildren<GameContentImage>();
            CollectionAssert.AreEqual(new[] { "cardImages", "search_result" }, ImagePath(image));
            Assert.AreEqual(_game.CardBackImageSprite, image.GetComponent<Image>().sprite);

            cardModel.IsFacedown = true;
            yield return null;
            CollectionAssert.AreEqual(new[] { "cardBackImageUrl" }, ImagePath(image),
                "A facedown card must not show its localized face");
        }

        private static string[] ImagePath(GameContentImage image) =>
            (string[])typeof(GameContentImage).GetField("_path", PrivateInstance).GetValue(image);

        [UnityTest]
        public IEnumerator PlaceHolderShowsSemiTransparentCardArtWhereTheCardWillLand()
        {
            var texture = new Texture2D(2, 3);
            var sprite = Sprite.Create(texture, new Rect(0, 0, 2, 3), Vector2.zero);
            var cardModel = CreateCardModel(_results);
            cardModel.Value.ImageSprite = sprite;
            var zone = Child("Area zone");
            zone.transform.localScale = 2 * Vector3.one;
            zone.AddComponent<NetworkObject>().AutoObjectParentSync = false;
            var cardZone = zone.AddComponent<CardZone>();
            cardZone.Type = CardZoneType.Area;
            _game.PlayMatGridCellSize = new Float2(1, 1);
            yield return null;

            cardModel.transform.rotation = Quaternion.Euler(0, 0, 90);
            cardModel.PlaceHolderCardZone = cardZone;
            cardModel.PlaceHolder.localPosition = new Vector2(1.4f, -0.6f) * CardGameManager.PixelsPerInch;
            yield return null;

            var art = cardModel.PlaceHolder.GetComponentInChildren<Image>();
            Assert.AreSame(sprite, art.sprite);
            Assert.AreEqual(CardPlaceHolder.Opacity, art.color.a);
            Assert.IsFalse(art.raycastTarget, "The placeholder must not block drops");
            var artPosition = (Vector2)zone.transform.InverseTransformPoint(art.transform.position);
            Assert.Less(Vector2.Distance(new Vector2(1, -1) * CardGameManager.PixelsPerInch, artPosition), 0.1f,
                "The art shows where the card will snap to the grid");
            Assert.Less(Quaternion.Angle(cardModel.transform.rotation, art.transform.rotation), 0.1f);
            Assert.Less(Vector3.Distance(zone.transform.lossyScale, art.transform.lossyScale), 0.01f);

            // The placeholder alone keeps the art of a card loaded, even when the card back changes
            var backField = typeof(UnityCardGame).GetField("_cardBackImageSprite", PrivateInstance);
            var back = Sprite.Create(texture, new Rect(0, 0, 2, 3), Vector2.zero);
            cardModel.Value.UnregisterDisplay(cardModel, false);
            backField.SetValue(_game, back);
            yield return null;
            Assert.IsTrue(sprite != null && art.sprite == sprite, "The card's art stays loaded");
            backField.SetValue(_game, null);
            Object.Destroy(back);
            cardModel.Value.RegisterDisplay(cardModel);

            cardModel.IsFacedown = true;
            yield return null;
            Assert.AreNotSame(sprite, art.sprite, "A facedown card must not reveal its face");

            cardZone.DefaultFace = FacePreference.Up;
            yield return null;
            Assert.AreNotSame(sprite, art.sprite, "A facedown card must stay secret until it is dropped");

            cardZone.DefaultFace = FacePreference.Any;
            var backFaceCard = new UnityCard(_game, "back_face", "Back face", Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false, true, "search_result");
            _game.Add(backFaceCard, false);
            var backFaceSprite = Sprite.Create(new Texture2D(2, 3), new Rect(0, 0, 2, 3), Vector2.zero);
            backFaceCard.ImageSprite = backFaceSprite;
            cardModel.Value = backFaceCard;
            yield return null;
            Assert.AreNotSame(backFaceSprite, art.sprite, "A facedown double-faced card must stay secret too");
            cardModel.Value = _game.Cards["search_result"];

            cardZone.DoesStraightenCards = true;
            yield return null;
            Assert.Less(Quaternion.Angle(Quaternion.identity, art.transform.rotation), 0.1f,
                "Hands and stack viewers turn cards upright");

            cardModel.IsFacedown = false;
            cardZone.DefaultFace = FacePreference.Down;
            yield return null;
            Assert.AreNotSame(sprite, art.sprite, "A zone that turns cards facedown must not reveal their faces");

            var placeHolder = cardModel.PlaceHolder;
            cardModel.PlaceHolderCardZone = null;
            Assert.IsFalse(placeHolder.gameObject.activeSelf);
            yield return null;
            Assert.IsTrue(placeHolder == null);
        }

        [Test]
        public void LandingPositionMatchesTheLayout([Values] bool isVertical, [Values] bool doesExpand,
            [Values(400, 800)] int zoneSize,
            [Values(TextAnchor.UpperLeft, TextAnchor.UpperCenter, TextAnchor.MiddleCenter, TextAnchor.LowerRight)]
            TextAnchor alignment, [Values(-160, -30, 20, 170)] int offset)
        {
            var zone = Child("Row");
            var rectTransform = (RectTransform)zone.transform;
            rectTransform.sizeDelta = new Vector2(zoneSize, zoneSize);
            rectTransform.localScale = 1.5f * Vector3.one;
            zone.AddComponent<NetworkObject>().AutoObjectParentSync = false;
            HorizontalOrVerticalLayoutGroup layout = isVertical
                ? zone.AddComponent<VerticalLayoutGroup>()
                : zone.AddComponent<HorizontalLayoutGroup>();
            layout.childControlWidth = layout.childControlHeight = false;
            layout.childForceExpandWidth = layout.childForceExpandHeight = doesExpand;
            layout.childAlignment = alignment;
            layout.spacing = -40;
            layout.padding = new RectOffset(5, 10, 15, 20);
            var cardZone = zone.AddComponent<CardZone>();
            cardZone.Type = isVertical ? CardZoneType.Vertical : CardZoneType.Horizontal;
            var size = new Vector2(100, 150);
            for (var i = 0; i < 3; i++)
                ((RectTransform)Child($"Card {i}", zone.transform).transform).sizeDelta = size;
            Child("Label", zone.transform).AddComponent<LayoutElement>().ignoreLayout = true;
            LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
            var target = rectTransform.TransformPoint(new Vector2(offset, offset));

            var landing = cardZone.CalculateLandingPosition(size, target);
            Assert.AreEqual(4, zone.transform.childCount);

            var card = (RectTransform)Child("Dropped card", zone.transform).transform;
            card.sizeDelta = size;
            cardZone.UpdateLayout(card, target);
            LayoutRebuilder.ForceRebuildLayoutImmediate(rectTransform);
            Assert.Less(Vector2.Distance(landing, card.position), 0.1f);
        }

        [UnityTest]
        public IEnumerator MovingWithoutRecoverablePlaceHolderDeletesCard()
        {
            var cardModel = CreateCardModel(_results);
            yield return null;

            typeof(CardModel).GetProperty("IsMovingToPlaceHolder", PrivateInstance).SetValue(cardModel, true);
            LogAssert.Expect(LogType.Warning, $"FinishMovingToPlaceHolder Lost PlaceHolder for {cardModel.name}!");
            yield return null;
            yield return null;

            Assert.IsTrue(cardModel == null);
        }

        private CardModel CreateCardModel(Transform parent)
        {
            var modelObject = Child("Card", parent);
            modelObject.SetActive(false);
            modelObject.AddComponent<Image>();
            modelObject.AddComponent<Outline>();
            modelObject.AddComponent<CanvasGroup>();
            modelObject.AddComponent<BoxCollider2D>();
            modelObject.AddComponent<NetworkObject>().AutoObjectParentSync = false;
            var cardModel = modelObject.AddComponent<CardModel>();
            var label = Child("Card name", modelObject.transform).AddComponent<Text>();
            SetField(cardModel, "nameLabel", label.gameObject);
            SetField(cardModel, "nameText", label);
            modelObject.SetActive(true);
            cardModel.Value = Card("search_result", "Search result");
            return cardModel;
        }

        private GameObject Child(string name, Transform parent = null)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(parent != null ? parent : _root.transform, false);
            return child;
        }

        private UnityCard Card(string id, string name)
        {
            var card = new UnityCard(_game, id, name, Set.DefaultCode,
                new Dictionary<string, PropertyDefValuePair>(), false);
            _game.Add(card, false);
            return card;
        }

        private static void SetField(object target, string name, object value)
        {
            target.GetType().GetField(name, PrivateInstance).SetValue(target, value);
        }
    }
}
