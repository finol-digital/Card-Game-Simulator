/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UI;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Cgs.UI.ScrollRects
{
    public class RotateZoomableScrollRect : ScrollRect, IPointerEnterHandler, IPointerExitHandler
    {
        public const float RotationSpeed = 50;
        private const float MinRotation = -180; // Also in rotation slider
        private const float MaxRotation = 180; // Also in rotation slider
        public const float MinZoom = 0.25f; // Also in zoom slider; see MinimumZoom
        public const float DefaultZoom = 0.5f;
        public const float MaxZoom = 1.5f; // Also in zoom slider
        private const float SmallestFitZoom = 0.02f;
        private const float MouseRotationSensitivity = 360;
        private const float ZoomLerpSpeed = 7.5f;
        private const float ZoomThreshold = 0.001f;
        private const float ScrollWheelSensitivity = 20; // Can be overridden by scrollSensitivity

        private static bool IsCtrl => Keyboard.current != null
                                      && (Keyboard.current.leftCtrlKey.isPressed
                                          || Keyboard.current.rightCtrlKey.isPressed);

        private static bool IsShift => Keyboard.current != null
                                       && (Keyboard.current.leftShiftKey.isPressed
                                           || Keyboard.current.rightShiftKey.isPressed);

        public float CurrentRotation
        {
            get => _currentEulerAngles.z;
            set
            {
                var desiredRotation = value;
                if (desiredRotation < MinRotation)
                    desiredRotation += (MaxRotation - MinRotation);
                else if (desiredRotation > MaxRotation)
                    desiredRotation -= (MaxRotation - MinRotation);
                _currentEulerAngles = Vector3.forward * Mathf.Clamp(desiredRotation, MinRotation, MaxRotation);
                _currentRotation.eulerAngles = _currentEulerAngles;
                content.rotation = _currentRotation;
                // The table takes up a different width and height in each direction
                if (IsFitted)
                    Fit();
            }
        }

        private Vector3 _currentEulerAngles = Vector3.zero;
        private Quaternion _currentRotation = Quaternion.identity;

        public bool RotationEnabled { get; set; }

        public float CurrentZoom
        {
            get => _currentZoom;
            set
            {
                if (!ZoomEnabled)
                    return;
                var zoom = Mathf.Clamp(value, MinimumZoom, MaxZoom);
                // This is also set while the zoom is only enabled, which is not a choice to remember
                if (Mathf.Approximately(zoom, _currentZoom))
                    return;
                _currentZoom = zoom;
                IsFitted = false;
                PlaySettings.DefaultZoom = _currentZoom;
            }
        }

        private float _currentZoom = DefaultZoom;

        /// <summary>The unscaled size of the content that <see cref="Fit"/> brings fully into view.</summary>
        public Vector2 FitSize { get; set; }

        /// <summary>How much of the viewport's bottom is covered by other controls, which fitting leaves out.</summary>
        public float FitBottomInset { get; set; }

        /// <summary>Whether the content is still fitted to the viewport, because the player has not zoomed since.</summary>
        public bool IsFitted { get; private set; }

        /// <summary>The smallest zoom, which is low enough to see all of even a very large table.</summary>
        public float MinimumZoom => FitSize.x > 0 && FitSize.y > 0 ? Mathf.Min(MinZoom, FitZoom) : MinZoom;

        private float FitZoom
        {
            get
            {
                var size = GetRotatedSize(FitSize);
                var available = viewport.rect.size - new Vector2(0, FitBottomInset);
                return Mathf.Clamp(Mathf.Min(available.x / size.x, available.y / size.y), SmallestFitZoom, MaxZoom);
            }
        }

        private Vector2 _fittedViewportSize;

        /// <summary>Zooms and centers so that all of the content is in view, without saving that as the player's zoom.</summary>
        public void Fit()
        {
            if (FitSize.x <= 0 || FitSize.y <= 0)
                return;

            _currentZoom = FitZoom;
            IsFitted = true;
            _fittedViewportSize = viewport.rect.size;
            content.localScale = Vector3.one * _currentZoom;
            StopMovement();
            normalizedPosition = Vector2.one * 0.5f;
            // Center in the uncovered part of the viewport, as far as the content can scroll
            var hiddenHeight = GetRotatedSize(content.rect.size).y * _currentZoom - _fittedViewportSize.y;
            content.localPosition += Vector3.up * (Mathf.Clamp(hiddenHeight, 0, FitBottomInset) / 2);
        }

        private Vector2 GetRotatedSize(Vector2 size)
        {
            var radians = CurrentRotation * Mathf.Deg2Rad;
            var cos = Mathf.Abs(Mathf.Cos(radians));
            var sin = Mathf.Abs(Mathf.Sin(radians));
            return new Vector2(size.x * cos + size.y * sin, size.x * sin + size.y * cos);
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();
            // Such as when a phone is turned or the window is resized
            if (IsFitted && viewport.rect.size != _fittedViewportSize)
                Fit();
        }

        public bool ZoomEnabled
        {
            get => Touch.activeTouches.Count > 1 || IsCtrl || scrollSensitivity == 0;
            set => scrollSensitivity = value ? 0 : _scrollSensitivity;
        }

        private float _scrollSensitivity;

        private Dictionary<int, Vector2> PointerPositions { get; } = new();
        private bool _isPinching;
        private bool _blockPan;
        private float _startPinchDist;
        private float _startPinchZoom;
        private bool _isOver;

        protected override void Awake()
        {
            scrollSensitivity = ScrollWheelSensitivity;
            _scrollSensitivity = scrollSensitivity > 0 ? scrollSensitivity : ScrollWheelSensitivity;
            _currentZoom = PlaySettings.DefaultZoom;
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            EnhancedTouchSupport.Enable();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            EnhancedTouchSupport.Disable();
        }

        protected override void SetContentAnchoredPosition(Vector2 position)
        {
            if (_isPinching || _blockPan)
                return;
            base.SetContentAnchoredPosition(position);
        }

        public override void OnDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && !IsShift && Touch.activeTouches.Count <= 1)
                return;

            PointerPositions[eventData.pointerId] = eventData.position;
            switch (eventData.button)
            {
                case PointerEventData.InputButton.Right:
                    if (ZoomEnabled)
                        CurrentRotation += eventData.delta.x / Screen.width * MouseRotationSensitivity;
                    else
                        OnDragPan(eventData);
                    break;

                case PointerEventData.InputButton.Middle:
                    OnDragPan(eventData);
                    break;

                case PointerEventData.InputButton.Left:
                default:
                    if (PointerPositions.Count >= 2)
                        OnDragTouch(eventData);
                    else
                        base.OnDrag(eventData);
                    break;
            }
        }

        private void OnDragPan(PointerEventData mouseEventData)
        {
            content.localPosition += new Vector3(mouseEventData.delta.x, mouseEventData.delta.y);
            normalizedPosition = new Vector2(Mathf.Clamp(normalizedPosition.x, 0.0f, 1.0f),
                Mathf.Clamp(normalizedPosition.y, 0.0f, 1.0f));
        }

        private void OnDragTouch(PointerEventData touchEventData)
        {
            if (PointerPositions.Count < 2)
            {
                base.OnDrag(touchEventData);
                return;
            }

            OnDragPan(touchEventData);

            if (!RotationEnabled)
                return;

            Vector2 referencePoint = content.position;
            foreach (var position in
                     PointerPositions.Where(position => position.Key != touchEventData.pointerId))
                referencePoint = position.Value;
            var previousDirection = (touchEventData.position - touchEventData.delta) - referencePoint;
            var currentDirection = touchEventData.position - referencePoint;
            CurrentRotation += Vector2.SignedAngle(previousDirection, currentDirection);
        }

        public override void OnEndDrag(PointerEventData eventData)
        {
            base.OnEndDrag(eventData);
            PointerPositions.Remove(eventData.pointerId);
        }

        protected void Update()
        {
            if (PointerPositions.Count > 0 && Touch.activeTouches.Count == 0
                && (Mouse.current == null || !(Mouse.current.leftButton.isPressed
                                               || Mouse.current.rightButton.isPressed
                                               || Mouse.current.middleButton.isPressed))
                && !(Pen.current?.tip?.isPressed ?? false))
                PointerPositions.Clear();

            // Touch zoom
            var touches = new List<Vector2>(Touch.activeTouches.Select(touch => touch.screenPosition));
            for (var i = touches.Count - 1; i >= 0; i--)
                if (IsTouchingCard(touches[i]))
                    touches.RemoveAt(i);
            if (touches.Count == 2)
            {
                if (!_isPinching)
                {
                    _isPinching = true;
                    _blockPan = true;
                    _startPinchDist = Distance(touches[0], touches[1]) * content.localScale.x;
                    _startPinchZoom = CurrentZoom;
                }

                var currentPinchDist = Distance(touches[0], touches[1]) * content.localScale.x;
                CurrentZoom = (currentPinchDist / _startPinchDist) * _startPinchZoom;
            }
            else
            {
                _isPinching = false;
                if (touches.Count == 0)
                {
                    _blockPan = false;
                    // Mouse ScrollWheel zoom
                    if (Mouse.current != null)
                    {
                        _blockPan = IsCtrl || !(_isOver || (EventSystem.current?.IsPointerOverGameObject() ?? false));
                        var delta = Mouse.current.scroll.ReadValue().y * Time.deltaTime;
                        var zoomFactor = Mathf.Clamp(1 + delta, MinZoom, MaxZoom);
                        CurrentZoom *= zoomFactor;
                    }
                }
            }

            // Scale to zoom
            if (Mathf.Abs(content.localScale.x - CurrentZoom) > ZoomThreshold)
                content.localScale = Vector3.Lerp(content.localScale, Vector3.one * CurrentZoom,
                    ZoomLerpSpeed * Time.deltaTime);
        }

        private bool IsTouchingCard(Vector2 position)
        {
            var cardModels = content.GetComponentsInChildren<CardModel>();
            return cardModels.Any(cardModel => cardModel.PointerPositions.ContainsValue(position));
        }

        private float Distance(Vector2 pos1, Vector2 pos2)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(content, pos1, null, out pos1);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(content, pos2, null, out pos2);
            return Vector2.Distance(pos1, pos2);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isOver = true;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isOver = false;
        }
    }
}
