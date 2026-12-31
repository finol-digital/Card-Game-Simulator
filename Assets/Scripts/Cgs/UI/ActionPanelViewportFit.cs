/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using UnityEngine;

namespace Cgs.UI
{
    [RequireComponent(typeof(RectTransform))]
    public sealed class ActionPanelViewportFit : MonoBehaviour
    {
        [SerializeField, Min(0)] float topInset = 160;
        [SerializeField, Min(0)] float bottomInset = 20;
        [SerializeField] bool fitBelowAnchor;
        [SerializeField, Min(0)] float anchorGap = 20;

        private const float SelectionGap = 20;
        private const float OverlapTolerance = 0.01f;

        private RectTransform _rectTransform;
        private RectTransform _viewport;
        private Canvas _canvas;
        private RectTransform _avoidanceTarget;
        private Canvas _targetCanvas;
        private readonly Vector3[] _targetCorners = new Vector3[4];
        private Vector2 _preferredPosition;
        private Rect _previousViewport;
        private Rect? _previousTargetBounds;
        private float _previousTopEdge;
        private bool _layoutDirty = true;

        private void Awake()
        {
            _rectTransform = (RectTransform)transform;
            _viewport = transform.parent as RectTransform;
            _canvas = GetComponentInParent<Canvas>();
            _preferredPosition = _rectTransform.anchoredPosition;
        }

        public void SetAvoidanceTarget(RectTransform target)
        {
            if (_avoidanceTarget == target)
                return;

            _avoidanceTarget = target;
            _targetCanvas = target != null ? target.GetComponentInParent<Canvas>(true) : null;
            _layoutDirty = true;
        }

        private void OnEnable()
        {
            _layoutDirty = true;
        }

        private void OnRectTransformDimensionsChange()
        {
            _layoutDirty = true;
        }

        private void LateUpdate()
        {
            if (_viewport == null || _rectTransform.rect.height <= 0 || _rectTransform.rect.width <= 0)
                return;

            var viewport = _viewport.rect;
            var targetBounds = GetTargetBounds();
            var anchorY = viewport.yMin + viewport.height * Mathf.Lerp(
                _rectTransform.anchorMin.y, _rectTransform.anchorMax.y, _rectTransform.pivot.y);
            // Card action panels share their vertical anchor with the viewer's lower edge.
            var topEdge = fitBelowAnchor
                ? Mathf.Min(viewport.yMax - topInset, anchorY - anchorGap)
                : viewport.yMax - topInset;
            // Fixed-anchor children need not change dimensions when their canvas resizes.
            if (!_layoutDirty && viewport == _previousViewport && targetBounds == _previousTargetBounds
                && Mathf.Approximately(topEdge, _previousTopEdge))
                return;

            _layoutDirty = false;
            _previousViewport = viewport;
            _previousTargetBounds = targetBounds;
            _previousTopEdge = topEdge;
            var availableHeight = Mathf.Max(0, topEdge - viewport.yMin - bottomInset);
            var scale = Mathf.Min(1, availableHeight / _rectTransform.rect.height);
            scale = Mathf.Min(scale, Mathf.Max(0, viewport.width) / _rectTransform.rect.width);

            // Scale the complete panel so the gaps and below-button tooltips stay together.
            var width = _rectTransform.rect.width * scale;
            var height = _rectTransform.rect.height * scale;
            var anchorX = viewport.xMin + viewport.width * Mathf.Lerp(
                _rectTransform.anchorMin.x, _rectTransform.anchorMax.x, _rectTransform.pivot.x);
            var minimumX = viewport.xMin + width * _rectTransform.pivot.x;
            var maximumX = viewport.xMax - width * (1 - _rectTransform.pivot.x);
            var minimumY = viewport.yMin + bottomInset + height * _rectTransform.pivot.y;
            var maximumY = topEdge - height * (1 - _rectTransform.pivot.y);
            var positionX = Mathf.Clamp(anchorX + _preferredPosition.x, minimumX, maximumX);
            var positionY = fitBelowAnchor
                ? maximumY
                : Mathf.Clamp(anchorY + _preferredPosition.y, minimumY, maximumY);
            var panelBounds = new Rect(positionX - width * _rectTransform.pivot.x,
                positionY - height * _rectTransform.pivot.y, width, height);
            var position = new Vector2(positionX, positionY);
            if (targetBounds.HasValue && panelBounds.Overlaps(targetBounds.Value))
            {
                var availableViewport = new Rect(viewport.xMin, viewport.yMin + bottomInset,
                    viewport.width, availableHeight);
                position = PositionAroundSelection(availableViewport, targetBounds.Value, panelBounds);
            }

            // The scale depends only on the viewport, so the actions keep one size for every selection.
            _rectTransform.localScale = new Vector3(scale, scale, 1);
            _rectTransform.anchoredPosition = position - new Vector2(anchorX, anchorY);
        }

        private Vector2 PositionAroundSelection(Rect viewport, Rect target, Rect panelBounds)
        {
            var size = panelBounds.size;
            var pivot = _rectTransform.pivot;
            var preferred = panelBounds.min + Vector2.Scale(size, pivot);
            var minimum = viewport.min + Vector2.Scale(size, pivot);
            var maximum = viewport.max - Vector2.Scale(size, Vector2.one - pivot);
            var best = preferred;
            var bestOverlap = OverlapArea(panelBounds, target);
            var bestIsVertical = true;
            var bestDistance = float.PositiveInfinity;
            // Rank spots by least overlap, then beside before above/below, then nearest the usual place.
            // When no spot reduces the overlap (a selection filling the view), keep the usual place.
            for (var i = 0; i < 4; i++)
            {
                var candidate = preferred;
                if (i == 0)
                    candidate.x = target.xMin - SelectionGap - size.x * (1 - pivot.x);
                else if (i == 1)
                    candidate.x = target.xMax + SelectionGap + size.x * pivot.x;
                else if (i == 2)
                    candidate.y = target.yMin - SelectionGap - size.y * (1 - pivot.y);
                else
                    candidate.y = target.yMax + SelectionGap + size.y * pivot.y;
                candidate.x = Mathf.Clamp(candidate.x, minimum.x, Mathf.Max(minimum.x, maximum.x));
                candidate.y = Mathf.Clamp(candidate.y, minimum.y, Mathf.Max(minimum.y, maximum.y));
                var overlap = OverlapArea(new Rect(candidate - Vector2.Scale(size, pivot), size), target);
                var isVertical = i >= 2;
                var distance = Vector2.Distance(candidate, preferred);
                var better = overlap < bestOverlap - OverlapTolerance
                             || (overlap <= bestOverlap + OverlapTolerance && bestDistance < float.PositiveInfinity
                                 && (bestIsVertical && !isVertical
                                     || bestIsVertical == isVertical && distance < bestDistance));
                if (!better)
                    continue;

                best = candidate;
                bestOverlap = overlap;
                bestIsVertical = isVertical;
                bestDistance = distance;
            }

            return best;
        }

        private static float OverlapArea(Rect a, Rect b)
        {
            var width = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            var height = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return width > 0 && height > 0 ? width * height : 0;
        }

        private Rect? GetTargetBounds()
        {
            if (_avoidanceTarget == null || !_avoidanceTarget.gameObject.activeInHierarchy)
                return null;

            var sourceCamera = GetCanvasCamera(_targetCanvas);
            var destinationCamera = GetCanvasCamera(_canvas);
            GetUnflippedWorldCorners(_avoidanceTarget, _targetCorners);
            var minimum = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var maximum = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in _targetCorners)
            {
                var screenPoint = RectTransformUtility.WorldToScreenPoint(sourceCamera, corner);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        _viewport, screenPoint, destinationCamera, out var localPoint))
                    return null;

                minimum = Vector2.Min(minimum, localPoint);
                maximum = Vector2.Max(maximum, localPoint);
            }

            return Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
        }

        // A flip squeezes only the width of a card, which is otherwise scaled evenly. Using the height's scale for both
        // keeps the panel still while the card flips.
        private static void GetUnflippedWorldCorners(RectTransform target, Vector3[] corners)
        {
            target.GetLocalCorners(corners);
            var scale = target.localScale;
            scale.x = scale.y;
            var toWorld = Matrix4x4.TRS(target.localPosition, target.localRotation, scale);
            if (target.parent != null)
                toWorld = target.parent.localToWorldMatrix * toWorld;
            for (var i = 0; i < corners.Length; i++)
                corners[i] = toWorld.MultiplyPoint3x4(corners[i]);
        }

        private static Camera GetCanvasCamera(Canvas canvas)
        {
            if (canvas == null || canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
                return null;

            return canvas.rootCanvas.worldCamera;
        }
    }
}
