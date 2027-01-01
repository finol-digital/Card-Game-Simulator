/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System.Collections.Generic;
using System.Linq;
using Cgs.CardGameView.Viewer;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Multiplayer;
using Cgs.UI;
using JetBrains.Annotations;
using PrimeTween;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Multiplayer
{
    public enum DragPhase
    {
        Begin,
        Drag,
        End
    }

    public enum HighlightMode
    {
        Off,
        Selected,
        Authorized,
        Unauthorized,
        Warn
    }

    [NoAutoStaticsCleanup]
    public class CgsNetPlayable : NetworkBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
        IPointerUpHandler, ISelectHandler, IDeselectHandler, IBeginDragHandler, IDragHandler, IEndDragHandler,
        IMaterialModifier
    {
        public virtual string DeletePrompt => "Delete?";
        protected virtual UiMessage LocalizedDeletePrompt => new UiMessage("play.delete", DeletePrompt);

        private static readonly Vector2 OutlineHighlightDistance = new(15, 15);
        private static readonly Color SelectedHighlightColor = new(0.02f, 0.5f, 0.4f);

        private const string SelectableShaderName = "Shader Graphs/SelectableShader";

        private const float RotationAnimationDuration = 0.25f;
        private const float RotationAnimationMinDegrees = 1f;

        private const float SettleAnimationDuration = 0.15f;
        // Other players' drags arrive in steps, so each step lasts about until the next
        private const float RemoteMoveAnimationDuration = 0.1f;
        private const float MoveAnimationMinDistance = 1f;
        private const float OwnMoveEchoSeconds = 1f;

        private const float StalePointerPruneSeconds = 0.5f;

        public CardZone ParentCardZone => transform.parent != null ? transform.parent.GetComponent<CardZone>() : null;

        protected bool LacksOwnership => IsSpawned && !IsOwner;

        /// <summary>
        /// Whether the local client can request ownership of this playable.
        /// Server-owned objects can always be claimed.
        /// Derived types may authorize additional ownership requests.
        /// </summary>
        protected bool CanRequestOwnership
        {
            get
            {
                if (!IsSpawned || IsOwner)
                    return false;
                // Server-owned objects (disowned after timeout) can be claimed by anyone
                if (MyNetworkObject.OwnerClientId == NetworkManager.ServerClientId)
                    return true;

                return CanClientRequestOwnedObject;
            }
        }

        protected virtual bool CanClientRequestOwnedObject => true;

        public NetworkObject MyNetworkObject => _networkObject ??= GetComponent<NetworkObject>();

        private NetworkObject _networkObject;

        // Set while the host spawns an object that was created before hosting started
        private bool _isSpawningWithLocalState;

        // When hosting starts, Netcode spawns every network object already in the scene, including the cards shown
        // only to this player in a hand or a stack viewer. Those are never shared, so they keep their local state and
        // are despawned again as soon as hosting has started.
        private static readonly List<CgsNetPlayable> LocalViews = new();

        private bool IsOnTable => PlayController.Instance != null &&
                                  transform.IsChildOf(PlayController.Instance.PlayAreaCardZone.transform);

        /// <summary>Despawns the hand and viewer cards that Netcode spawned as hosting started.</summary>
        internal static void DespawnLocalViews()
        {
            foreach (var playable in LocalViews.Where(playable => playable != null && playable.IsSpawned))
                playable.MyNetworkObject.Despawn(false);
            LocalViews.Clear();
        }

        /// <summary>
        /// Spawns this playable, which was created before hosting started, keeping its local state, so that players
        /// who join see it as it is. Only the host calls this.
        /// </summary>
        public void SpawnWithLocalState()
        {
            _isSpawningWithLocalState = true;
            try
            {
                MyNetworkObject.Spawn();
            }
            finally
            {
                _isSpawningWithLocalState = false;
            }
        }

        protected virtual bool IsProcessingSecondaryDragAction => PointerDragOffsets.Count > 1 ||
                                                                  CurrentPointerEventData is
                                                                  {
                                                                      button: PointerEventData.InputButton.Middle
                                                                      or PointerEventData.InputButton.Right
                                                                  };

        public GameObject Container
        {
            get => IsSpawned ? _containerNetworkVariable.Value : _container;
            set
            {
                _container = value;
                if (IsSpawned && (_container.GetComponent<NetworkObject>()?.IsSpawned ?? false))
                    _containerNetworkVariable.Value = _container;
            }
        }

        private GameObject _container;
        private NetworkVariable<NetworkObjectReference> _containerNetworkVariable;

        public Vector2 Position
        {
            get => IsSpawned ? _positionNetworkVariable.Value : _position;
            set => MoveTo(value, SettleAnimationDuration);
        }

        private void MoveTo(Vector2 position, float duration)
        {
            _position = position;
            ApplyPosition(position, duration);
            if (!IsSpawned)
                return;
            if (IsServer)
                _positionNetworkVariable.Value = _position;
            else
                RequestUpdatePosition(_position);
        }

        private Vector2 _position = Vector2.zero;
        private NetworkVariable<Vector2> _positionNetworkVariable;

        private Tween _positionAnimation;
        private Vector2 _positionAnimationTarget;
        private Vector2 _requestedPosition;
        private float _requestedPositionTime = float.MinValue;
        private bool _hasIgnoredPosition;

        /// <summary>Where this is on its parent, or where it is about to be if it is still moving there.</summary>
        internal Vector2 SettledLocalPosition =>
            _positionAnimation.isAlive ? _positionAnimationTarget : transform.localPosition;

        public Quaternion Rotation
        {
            get => IsSpawned ? _rotationNetworkVariable.Value : _rotation;
            set
            {
                _rotation = value;
                ApplyRotation(value);
                if (!IsSpawned)
                    return;
                if (IsServer)
                    _rotationNetworkVariable.Value = value;
                else
                    RequestUpdateRotation(value);
            }
        }

        // The visual transform may lag behind this logical rotation while ApplyRotation animates it
        private Quaternion _rotation = Quaternion.identity;
        private NetworkVariable<Quaternion> _rotationNetworkVariable;

        private Tween _rotationAnimation;
        private Quaternion _rotationAnimationTarget;

        public Vector2 Size
        {
            get => IsSpawned ? _sizeNetworkVariable.Value : _size;
            set
            {
                _size = value;
                ((RectTransform)transform).sizeDelta = _size;
                var boxCollider2D = GetComponent<BoxCollider2D>();
                if (boxCollider2D != null)
                    boxCollider2D.size = _size;
                if (!IsSpawned)
                    return;
                if (IsServer)
                    _sizeNetworkVariable.Value = _size;
                else
                    RequestUpdateSize(_size);
            }
        }

        private Vector2 _size = Vector2.zero;
        private NetworkVariable<Vector2> _sizeNetworkVariable;

        // Vertical and Horizontal CardZones order their cards by sibling index,
        // which is not synced by Netcode, so it must be synced manually
        public int SiblingIndex
        {
            get => IsSpawned ? _siblingIndexNetworkVariable.Value : transform.GetSiblingIndex();
            set
            {
                if (value >= 0)
                    transform.SetSiblingIndex(value);
                if (IsSpawned && IsServer)
                    _siblingIndexNetworkVariable.Value = value;
            }
        }

        private NetworkVariable<int> _siblingIndexNetworkVariable;

        // Playables being dragged, keyed by pointerId so that drag handoffs
        // (eg CardStack to CardModel.CreateDrag) replace the previous holder
        private static readonly Dictionary<int, CgsNetPlayable> DraggedPlayables = new();

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            DraggedPlayables.Clear();
        }

        public static bool IsAnyDragging => DraggedPlayables.Values.Any(playable => playable != null);

        public static bool IsPointerDragging(int pointerId)
        {
            return DraggedPlayables.TryGetValue(pointerId, out var playable) && playable != null;
        }

        public PointerEventData CurrentPointerEventData { get; protected set; }
        public Dictionary<int, Vector2> PointerPositions { get; } = new();
        protected Dictionary<int, Vector2> PointerDragOffsets { get; } = new();
        protected DragPhase CurrentDragPhase { get; private set; }
        protected bool DidDrag { get; set; }
        protected bool DidSelectOnDown { get; set; }
        protected float HoldTime { get; private set; }

        private float _disownedTime;
        private float _stalePointerTime;
        private Vector2 _previousPosition;

        public bool ToDelete { get; private set; }

        /// <summary>
        /// The seat of a player who is not here, if this was theirs. Only the server knows, and anyone can still use this.
        /// </summary>
        internal int? KeptForSeat { get; set; }

        /// <summary>Whether this is from a saved table, and so starts as it was instead of being turned or rolled.</summary>
        internal bool IsRestored { get; set; }

        public virtual string ViewValue => "<Playable:Value>";

        protected CanvasGroup Visibility => _visibility ??= gameObject.GetOrAddComponent<CanvasGroup>();
        private CanvasGroup _visibility;

        public HighlightMode HighlightMode
        {
            get => _highlightMode;
            set
            {
                _highlightMode = value;
                switch (_highlightMode)
                {
                    case HighlightMode.Selected:
                        Highlight.effectColor = SelectedHighlightColor;
                        Highlight.effectDistance = OutlineHighlightDistance;
                        break;
                    case HighlightMode.Authorized:
                        Highlight.effectColor = Color.green;
                        Highlight.effectDistance = OutlineHighlightDistance;
                        break;
                    case HighlightMode.Unauthorized:
                        Highlight.effectColor = Color.yellow;
                        Highlight.effectDistance = OutlineHighlightDistance;
                        break;
                    case HighlightMode.Warn:
                        Highlight.effectColor = Color.red;
                        Highlight.effectDistance = OutlineHighlightDistance;
                        break;
                    default:
                    case HighlightMode.Off:
                        Highlight.effectColor = Color.black;
                        Highlight.effectDistance = Vector2.zero;
                        break;
                }
            }
        }

        private HighlightMode _highlightMode = HighlightMode.Off;

        private Outline Highlight => _highlight ??=
            (SelectableGraphic != null ? SelectableGraphic.gameObject : gameObject).GetOrAddComponent<Outline>();
        private Outline _highlight;

        protected virtual Graphic SelectableGraphic => _selectableGraphic ??= GetComponent<Graphic>();
        private Graphic _selectableGraphic;

        protected void Awake()
        {
            _containerNetworkVariable = new NetworkVariable<NetworkObjectReference>();
            _containerNetworkVariable.OnValueChanged += OnChangeContainer;

            _positionNetworkVariable = new NetworkVariable<Vector2>();
            _positionNetworkVariable.OnValueChanged += OnChangePosition;

            _rotationNetworkVariable = new NetworkVariable<Quaternion>();
            _rotationNetworkVariable.OnValueChanged += OnChangeRotation;

            _sizeNetworkVariable = new NetworkVariable<Vector2>();
            _sizeNetworkVariable.OnValueChanged += OnChangeSize;

            _siblingIndexNetworkVariable = new NetworkVariable<int>(-1);
            _siblingIndexNetworkVariable.OnValueChanged += OnChangeSiblingIndex;

            OnAwakePlayable();
        }

        protected virtual void OnAwakePlayable()
        {
            // Child classes may override
        }

        public override void OnNetworkSpawn()
        {
            CgsNetDiagnostics.Record("object-spawn", this);
            if (IsServer && CgsNetManager.IsSpawningSceneObjects && !IsOnTable)
            {
                LocalViews.Add(this);
                return;
            }

            if (transform.parent == null)
                ParentTo(Container == null ? PlayController.Instance.PlayAreaCardZone.transform : Container.transform);

            if (IsServer && _isSpawningWithLocalState)
            {
                SeedLocalState();
                OnNetworkSpawnPlayable();
                return;
            }

            if (IsServer && !Vector2.zero.Equals(transform.localPosition))
            {
                _position = transform.localPosition;
                _positionNetworkVariable.Value = _position;
            }

            if (!Vector2.zero.Equals(Position))
            {
                _position = Position;
                transform.localPosition = _position;
            }

            if (IsServer && !Quaternion.identity.Equals(transform.localRotation))
                _rotationNetworkVariable.Value = transform.localRotation;

            if (!Quaternion.identity.Equals(Rotation))
                transform.localRotation = Rotation;
            _rotation = transform.localRotation;

            if (IsServer && !Vector2.zero.Equals(((RectTransform)transform).sizeDelta))
            {
                _size = ((RectTransform)transform).sizeDelta;
                _sizeNetworkVariable.Value = _size;
            }

            if (!Vector2.zero.Equals(Size))
            {
                _size = Size;
                ((RectTransform)transform).sizeDelta = _size;
            }

            OnNetworkSpawnPlayable();
        }

        /// <summary>
        /// Whether the transform holds this playable's position and size, as it does for playables that layouts and
        /// drags move. Otherwise the <see cref="Position"/> and <see cref="Size"/> values do.
        /// </summary>
        protected virtual bool IsPoseInTransform => true;

        // The host keeps showing the playable exactly as it is, so the network state is seeded without the change
        // callbacks, which would otherwise move it
        private void SeedLocalState()
        {
            if (IsPoseInTransform)
            {
                _position = SettledLocalPosition;
                _size = ((RectTransform)transform).sizeDelta;
            }

            _positionNetworkVariable.OnValueChanged -= OnChangePosition;
            _positionNetworkVariable.Value = _position;
            _positionNetworkVariable.OnValueChanged += OnChangePosition;

            _rotationNetworkVariable.OnValueChanged -= OnChangeRotation;
            _rotationNetworkVariable.Value = _rotation;
            _rotationNetworkVariable.OnValueChanged += OnChangeRotation;

            _sizeNetworkVariable.OnValueChanged -= OnChangeSize;
            _sizeNetworkVariable.Value = _size;
            _sizeNetworkVariable.OnValueChanged += OnChangeSize;

            _containerNetworkVariable.OnValueChanged -= OnChangeContainer;
            if (_container != null && (_container.GetComponent<NetworkObject>()?.IsSpawned ?? false))
                _containerNetworkVariable.Value = _container;
            _containerNetworkVariable.OnValueChanged += OnChangeContainer;

            _siblingIndexNetworkVariable.OnValueChanged -= OnChangeSiblingIndex;
            if (ParentCardZone != null && ParentCardZone.Type is CardZoneType.Vertical or CardZoneType.Horizontal)
                _siblingIndexNetworkVariable.Value = transform.GetSiblingIndex();
            _siblingIndexNetworkVariable.OnValueChanged += OnChangeSiblingIndex;

            SeedNetworkStateFromLocal();
        }

        /// <summary>
        /// Copies this playable's local state into its network variables when the host spawns a playable that was
        /// created before hosting started. Runs on the host, before <see cref="OnNetworkSpawnPlayable"/>.
        /// </summary>
        protected virtual void SeedNetworkStateFromLocal()
        {
            // Child classes may override
        }

        [PublicAPI]
        public void OnChangeContainer(NetworkObjectReference oldValue, NetworkObjectReference newValue)
        {
            _container = newValue;
            ParentTo(Container == null ? PlayController.Instance.PlayAreaCardZone.transform : Container.transform);
        }

        private void ParentTo(Transform containerTransform)
        {
            var rectTransform = (RectTransform)transform;
            rectTransform.SetParent(containerTransform);
            rectTransform.localScale = Vector3.one;
            if (IsSpawned && _siblingIndexNetworkVariable.Value >= 0)
                rectTransform.SetSiblingIndex(_siblingIndexNetworkVariable.Value);
        }

        protected virtual void OnNetworkSpawnPlayable()
        {
            // Child classes may override
        }

        protected void Start()
        {
            OnStartPlayable();
        }

        protected virtual void OnStartPlayable()
        {
            // Child classes may override
        }

        protected virtual void Update()
        {
            if (PointerPositions.Count > 0 && !IsAnyPointerPressed)
            {
                _stalePointerTime += Time.deltaTime;
                if (_stalePointerTime > StalePointerPruneSeconds)
                    PruneStalePointers();
            }
            else
                _stalePointerTime = 0;

            if (PointerPositions.Count > 0 && !DidDrag && !(Mouse.current?.rightButton?.isPressed ?? false))
                HoldTime += Time.deltaTime;
            else
                HoldTime = 0;

            // What was ignored as a repeated position may have been someone else moving this
            if (_hasIgnoredPosition && IsSpawned && PointerPositions.Count == 0 &&
                Time.unscaledTime - _requestedPositionTime >= OwnMoveEchoSeconds)
                OnChangePosition(_position, _positionNetworkVariable.Value);

            OnUpdatePlayable();
        }

        private static int _anyPointerPressedCacheFrame = -1;
        private static bool _anyPointerPressedCache;

        private static bool IsAnyPointerPressed
        {
            get
            {
                if (_anyPointerPressedCacheFrame == Time.frameCount)
                    return _anyPointerPressedCache;

                _anyPointerPressedCacheFrame = Time.frameCount;

                if (Mouse.current != null && (Mouse.current.leftButton.isPressed ||
                                              Mouse.current.rightButton.isPressed ||
                                              Mouse.current.middleButton.isPressed))
                    return _anyPointerPressedCache = true;

                if (Pen.current != null && Pen.current.tip.isPressed)
                    return _anyPointerPressedCache = true;

                if (Touchscreen.current != null)
                    foreach (var touch in Touchscreen.current.touches)
                        if (touch.press.isPressed)
                            return _anyPointerPressedCache = true;

                return _anyPointerPressedCache = false;
            }
        }

        private void PruneStalePointers()
        {
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("pointer-pruned", this,
                    $"phase={CurrentDragPhase} pointers={PointerPositions.Count} pressed={IsAnyPointerPressed} " +
                    $"{CgsNetDiagnostics.PointerState} elapsed={_stalePointerTime}");
#if UNITY_EDITOR
            Debug.Log($"PruneStalePointers for {gameObject.name}");
#endif
            _stalePointerTime = 0;
            if (CurrentDragPhase is DragPhase.Begin or DragPhase.Drag)
            {
                var eventData = CurrentPointerEventData ?? new PointerEventData(EventSystem.current);
                OnEndDrag(eventData);
                Visibility.blocksRaycasts = true;
            }

            PointerPositions.Clear();
            PointerDragOffsets.Clear();
            DidDrag = false;
            foreach (var pointerId in DraggedPlayables.Where(pair => pair.Value == this)
                         .Select(pair => pair.Key).ToList())
                DraggedPlayables.Remove(pointerId);
        }

        protected virtual void OnUpdatePlayable()
        {
            // Child classes may override
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            OnPointerEnterPlayable(eventData);
        }

        protected virtual void OnPointerEnterPlayable(PointerEventData eventData)
        {
            if (Settings.PreviewOnMouseOver && CardViewer.Instance != null && !CardViewer.Instance.IsVisible
                && PlayableViewer.Instance != null && !PlayableViewer.Instance.IsVisible)
                PlayableViewer.Instance.Preview(this);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            OnPointerExitPlayable(eventData);
        }

        protected virtual void OnPointerExitPlayable(PointerEventData eventData)
        {
            if (PlayableViewer.Instance != null)
                PlayableViewer.Instance.HidePreview();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            TracePointer("pointer-down", eventData);
            CurrentPointerEventData = eventData;
            PointerPositions[eventData.pointerId] = eventData.position;
            FinishPositionAnimation();
            PointerDragOffsets[eventData.pointerId] = (Vector2)transform.position - eventData.position;

            OnPointerDownPlayable(eventData);
        }

        protected virtual void OnPointerDownPlayable(PointerEventData eventData)
        {
            // Child classes may override
        }

        protected virtual void OnPointerUpSelectPlayable(PointerEventData eventData)
        {
            if (CurrentDragPhase != DragPhase.Drag && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject, eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            TracePointer("pointer-up", eventData);
            OnPointerUpSelectPlayable(eventData);

            CurrentPointerEventData = eventData;

            if (DraggedPlayables.TryGetValue(eventData.pointerId, out var draggedPlayable) && draggedPlayable == this)
                return;

            RemovePointer(eventData);
            if (DidDrag && PointerDragOffsets.Count == 0)
                DidDrag = false;
        }

        public void OnSelect(BaseEventData eventData)
        {
            OnSelectPlayable(eventData);
        }

        protected virtual void OnSelectPlayable(BaseEventData eventData)
        {
            if (PlayableViewer.Instance != null)
                PlayableViewer.Instance.SelectedPlayable = this;
            UpdateSelectableHighlight(true);
        }

        public void OnDeselect(BaseEventData eventData)
        {
            OnDeselectPlayable(eventData);
        }

        protected virtual void OnDeselectPlayable(BaseEventData eventData)
        {
            if (PlayableViewer.Instance != null)
                PlayableViewer.Instance.IsVisible = false;
            UpdateSelectableHighlight(false);
        }

        protected void UpdateSelectableHighlight(bool isSelected)
        {
            if (TryGetComponent<LocalPiecePresentation>(out var presentation))
            {
                presentation.SetSelected(isSelected);
                return;
            }
            var graphic = SelectableGraphic;
            if (graphic == null)
                return;

            var material = GetModifiedMaterial(graphic.material);
            if (material == null)
                return;

            material.SetFloat(SelectableHighlight.IsSelectedPropertyId, isSelected ? 1 : 0);
            graphic.SetMaterialDirty();
        }

        public Material GetModifiedMaterial(Material baseMaterial)
        {
            if (baseMaterial == null)
            {
                var graphic = SelectableGraphic;
                if (graphic == null)
                    return null;

                var shader = Shader.Find(SelectableShaderName);
                if (shader == null)
                    return null;

                if (graphic.material == null)
                    graphic.material = new Material(shader);
                else if (graphic.material.shader != shader)
                    graphic.material = new Material(graphic.material) { shader = shader };
                graphic.material.SetFloat(SelectableHighlight.IsSelectedPropertyId,
                    EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject ? 1 : 0);
                return graphic.material;
            }

            var material = new Material(baseMaterial);
            material.SetFloat(SelectableHighlight.IsSelectedPropertyId,
                EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject ? 1 : 0);
            return material;
        }

        protected virtual bool PreBeginDrag(PointerEventData eventData)
        {
            return false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            TracePointer("drag-begin", eventData);
            if (PreBeginDrag(eventData))
            {
                TracePointer("drag-handled-by-subclass", eventData);
                return;
            }

            DraggedPlayables[eventData.pointerId] = this;

            CurrentPointerEventData = eventData;
            CurrentDragPhase = DragPhase.Begin;
            PointerPositions[eventData.pointerId] = eventData.position;

            OnBeginDragPlayable(eventData);
        }

        protected virtual void OnBeginDragPlayable(PointerEventData eventData)
        {
            if (LacksOwnership)
            {
                if (CanRequestOwnership)
                    RequestChangeOwnership();
            }
            else
                ActOnDrag();
        }

        public void OnDrag(PointerEventData eventData)
        {
            TracePointer("drag", eventData, true);
            CurrentPointerEventData = eventData;
            CurrentDragPhase = DragPhase.Drag;
            PointerPositions[eventData.pointerId] = eventData.position;

            OnDragPlayable(eventData);
        }

        protected virtual void OnDragPlayable(PointerEventData eventData)
        {
            if (LacksOwnership)
            {
                if (CanRequestOwnership)
                    RequestChangeOwnership();
            }
            else
                ActOnDrag();
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            TracePointer("drag-end", eventData);
            DraggedPlayables.Remove(eventData.pointerId);

            CurrentPointerEventData = eventData;
            CurrentDragPhase = DragPhase.End;

            OnEndDragPlayable(eventData);

            RemovePointer(eventData);

            PostDragPlayable(eventData);
        }

        protected virtual void OnEndDragPlayable(PointerEventData eventData)
        {
            if (!LacksOwnership)
                ActOnDrag();
            Visibility.blocksRaycasts = true;
        }

        protected virtual void PostDragPlayable(PointerEventData eventData)
        {
            if (ParentCardZone != null && ParentCardZone.Type == CardZoneType.Area)
                SnapToGrid();
        }

        protected void RemovePointer(PointerEventData eventData)
        {
            var removedOffset = Vector2.zero;
            if (PointerDragOffsets.TryGetValue(eventData.pointerId, out var pointerDragOffset))
                removedOffset = (Vector2)transform.position - eventData.position - pointerDragOffset;
            PointerPositions.Remove(eventData.pointerId);
            PointerDragOffsets.Remove(eventData.pointerId);
            foreach (var offsetKey in PointerDragOffsets.Keys.ToList())
                if (PointerDragOffsets.TryGetValue(offsetKey, out var otherOffset))
                    PointerDragOffsets[offsetKey] = otherOffset - removedOffset;
        }

        protected virtual void ActOnDrag()
        {
            Visibility.blocksRaycasts = false;
            UpdatePosition();
            if (IsProcessingSecondaryDragAction)
                Rotate();
        }

        protected virtual void UpdatePosition()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            if (IsProcessingSecondaryDragAction)
                return;
#else
            if (Mouse.current != null && (Mouse.current.rightButton.isPressed
                                          || Mouse.current.rightButton.wasReleasedThisFrame))
                return;
#endif

            if (PointerPositions.Count == 0)
                return;

            if (ParentCardZone == null)
                HighlightMode = HighlightMode.Warn;
            else if (CurrentDragPhase != DragPhase.End)
                HighlightMode = HighlightMode.Authorized;
            else
                HighlightMode = HighlightMode.Off;

            var targetPosition =
                UnityExtensionMethods.UnityExtensionMethods.CalculateMean(PointerPositions.Values.ToList());
            targetPosition +=
                UnityExtensionMethods.UnityExtensionMethods.CalculateMean(PointerDragOffsets.Values.ToList());

            var rectTransform = (RectTransform)transform;
            rectTransform.position = targetPosition;
            rectTransform.SetAsLastSibling();
            _position = rectTransform.localPosition;

            if (IsOwner)
                RequestUpdatePosition(_position);
        }

        public virtual void SnapToGrid()
        {
            Position = CalculateGridPosition();
        }

        protected Vector2 CalculateGridPosition()
        {
            return CalculateGridPosition(SettledLocalPosition);
        }

        internal static Vector2 CalculateGridPosition(Vector2 currentPosition)
        {
            if (CardGameManager.Current.PlayMatGridCellSize.X <= 0 ||
                CardGameManager.Current.PlayMatGridCellSize.Y <= 0)
                return currentPosition;

            var gridCellSize = new Vector2(CardGameManager.Current.PlayMatGridCellSize.X,
                CardGameManager.Current.PlayMatGridCellSize.Y) * CardGameManager.PixelsPerInch;
            var gridPositionX = Mathf.Round(currentPosition.x / gridCellSize.x) * gridCellSize.x;
            var gridPositionY = Mathf.Round(currentPosition.y / gridCellSize.y) * gridCellSize.y;
            return new Vector2(gridPositionX, gridPositionY);
        }

        public void Rotate()
        {
            Vector2 referencePoint = transform.position;
            foreach (var pointerPosition in PointerPositions.Where(pointerPosition =>
                         pointerPosition.Key != CurrentPointerEventData.pointerId))
                referencePoint = pointerPosition.Value;
            var previousDirection = (CurrentPointerEventData.position - CurrentPointerEventData.delta) - referencePoint;
            var currentDirection = CurrentPointerEventData.position - referencePoint;
            transform.Rotate(0, 0, Vector2.SignedAngle(previousDirection, currentDirection));
            _rotation = transform.localRotation;

            if (IsSpawned && IsOwner)
                RequestUpdateRotation(transform.localRotation);
        }

        protected void RequestChangeOwnership()
        {
            CgsNetDiagnostics.Record("ownership-request", this, sampled: true);
            ChangeOwnershipServerRpc();
        }

        private void TracePointer(string stage, PointerEventData eventData, bool sampled = false)
        {
            if (!CgsNetDiagnostics.IsRecording)
                return;
            var blocksRaycasts = TryGetComponent<CanvasGroup>(out var canvasGroup)
                ? canvasGroup.blocksRaycasts.ToString()
                : "missing";
            CgsNetDiagnostics.Record(stage, this,
                $"pointer={eventData.pointerId} phase={CurrentDragPhase} screen={eventData.position} " +
                $"pointers={PointerPositions.Count} pressed={IsAnyPointerPressed} " +
                $"canRequest={CanRequestOwnership} blocksRaycasts={blocksRaycasts} " +
                CgsNetDiagnostics.PointerState, sampled);
        }

        public override void OnGainedOwnership()
        {
            base.OnGainedOwnership();
            CgsNetDiagnostics.Record("ownership-gained", this);
        }

        public override void OnLostOwnership()
        {
            base.OnLostOwnership();
            CgsNetDiagnostics.Record("ownership-lost", this);
        }

        /// <summary>
        /// Checks if the given client is authorized to act on this playable.
        /// A client is authorized if it is the current owner.
        /// Derived types may authorize additional clients.
        /// </summary>
        protected bool IsClientAuthorized(ulong clientId)
        {
            var isOwner = MyNetworkObject.OwnerClientId == clientId;
            return isOwner || IsAdditionalClientAuthorized(clientId);
        }

        /// <summary>Whether the server lets this client move this somewhere else, which deletes it here.</summary>
        internal bool CanBeMovedBy(ulong clientId) => IsClientAuthorized(clientId);

        protected virtual bool IsAdditionalClientAuthorized(ulong clientId)
        {
            return false;
        }

        protected void TraceServerAction(string action, ulong sender, bool sampled = false)
        {
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record(action, this, $"sender={sender} authorized={IsClientAuthorized(sender)}",
                    sampled, sender.ToString());
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        // ReSharper disable once SuggestBaseTypeForParameter
        private void ChangeOwnershipServerRpc(RpcParams rpcParams = default)
        {
            var clientId = rpcParams.Receive.SenderClientId;
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("ownership-received", this, $"sender={clientId}", true, clientId.ToString());
            if (!NetworkManager.ConnectedClients.ContainsKey(clientId))
            {
                CgsNetDiagnostics.Record("ownership-denied-disconnected", this);
                Debug.LogWarning($"CgsNetPlayable: Ignoring request to transfer authority for {gameObject.name}");
                return;
            }

            if (!IsClientAuthorized(clientId) && MyNetworkObject.OwnerClientId != NetworkManager.ServerClientId)
            {
                CgsNetDiagnostics.Record("ownership-denied-permission", this);
                Debug.LogWarning(
                    $"CgsNetPlayable: Rejecting ownership request for {gameObject.name} from client {clientId} - already owned by {MyNetworkObject.OwnerClientId}");
                return;
            }

            MyNetworkObject.ChangeOwnership(clientId);
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("ownership-granted", this, $"sender={clientId}", true, clientId.ToString());
        }

        protected void RequestUpdatePosition(Vector2 position)
        {
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("position-send", this, $"position={position}", true);
            _requestedPosition = position;
            _requestedPositionTime = Time.unscaledTime;
            UpdatePositionServerRpc(position);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdatePositionServerRpc(Vector2 position, RpcParams rpcParams = default)
        {
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("position-received", this,
                    $"sender={rpcParams.Receive.SenderClientId} position={position}", true,
                    rpcParams.Receive.SenderClientId.ToString());
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CgsNetPlayable: Rejecting position update for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            MoveTo(position, RemoteMoveAnimationDuration);
            CgsNetDiagnostics.Record("position-applied", this, sampled: true);
        }

        [PublicAPI]
        public void OnChangePosition(Vector2 oldValue, Vector2 newValue)
        {
            if (CgsNetDiagnostics.IsRecording)
                CgsNetDiagnostics.Record("position-observed", this, $"position={newValue}", true);
            // The owner has already moved on from the positions that the server still repeats
            _hasIgnoredPosition = IsOwner && !IsServer &&
                                  Time.unscaledTime - _requestedPositionTime < OwnMoveEchoSeconds &&
                                  Vector2.Distance(newValue, _requestedPosition) > 0.01f;
            if (_hasIgnoredPosition)
                return;

            _position = newValue;
            ApplyPosition(_position, RemoteMoveAnimationDuration);
        }

        /// <summary>Whether this must be shown at its position at once, since something else has moved it there.</summary>
        protected virtual bool IsPositionInstant => false;

        private void ApplyPosition(Vector2 position, float duration)
        {
            // The same position can come from the local setter and then again from the network
            if (_positionAnimation.isAlive && position == _positionAnimationTarget)
                return;
            if (_positionAnimation.isAlive)
                _positionAnimation.Stop();

            // Instant while the local player holds this, so that it stays under the pointer. Rows place their cards.
            if (!didStart || !gameObject.activeInHierarchy || PointerPositions.Count > 0 || IsPositionInstant ||
                ParentCardZone != null && ParentCardZone.Type != CardZoneType.Area ||
                Vector2.Distance(transform.localPosition, position) < MoveAnimationMinDistance)
            {
                transform.localPosition = position;
                return;
            }

            _positionAnimationTarget = position;
            _positionAnimation = Tween.LocalPosition(transform, position, duration);
        }

        private void FinishPositionAnimation()
        {
            if (!_positionAnimation.isAlive)
                return;
            _positionAnimation.Stop();
            transform.localPosition = _positionAnimationTarget;
        }

        protected void OnTransformParentChanged()
        {
            // The target is only a place on the previous parent
            if (_positionAnimation.isAlive)
                _positionAnimation.Stop();
        }

        private void RequestUpdateRotation(Quaternion rotation)
        {
            UpdateRotationServerRpc(rotation);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdateRotationServerRpc(Quaternion rotation, RpcParams rpcParams = default)
        {
            TraceServerAction("rotation-received", rpcParams.Receive.SenderClientId, true);
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CgsNetPlayable: Rejecting rotation update for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            Rotation = rotation;
        }

        [PublicAPI]
        public void OnChangeRotation(Quaternion oldValue, Quaternion newValue)
        {
            _rotation = newValue;
            ApplyRotation(newValue);
        }

        protected virtual void ApplyRotation(Quaternion newRotation)
        {
            // Instant while the local player holds this playable, so drag rotation and its echoed network updates
            // stay under the player's fingers instead of fighting a tween toward lagging values
            if (!didStart || !gameObject.activeInHierarchy || PointerPositions.Count > 0 ||
                Quaternion.Angle(transform.localRotation, newRotation) < RotationAnimationMinDegrees)
            {
                if (_rotationAnimation.isAlive)
                    _rotationAnimation.Stop();
                transform.localRotation = newRotation;
                return;
            }

            if (_rotationAnimation.isAlive)
            {
                // The local setter already animates toward this target; the echoed network update is not a new turn
                if (newRotation == _rotationAnimationTarget)
                    return;
                _rotationAnimation.Stop();
            }

            _rotationAnimationTarget = newRotation;
            _rotationAnimation = Tween.LocalRotation(transform, newRotation, RotationAnimationDuration);
        }

        protected void FinishRotationAnimation()
        {
            if (!_rotationAnimation.isAlive)
                return;
            _rotationAnimation.Stop();
            transform.localRotation = Rotation;
        }

        public override void OnDestroy()
        {
            foreach (var pointerId in DraggedPlayables.Where(pair => pair.Value == this)
                         .Select(pair => pair.Key).ToList())
                DraggedPlayables.Remove(pointerId);

            FinishRotationAnimation();
            FinishPositionAnimation();
            base.OnDestroy();
        }

        private void RequestUpdateSize(Vector2 size)
        {
            UpdateSizeServerRpc(size);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdateSizeServerRpc(Vector2 size, RpcParams rpcParams = default)
        {
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CgsNetPlayable: Rejecting size update for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            Size = size;
        }

        [PublicAPI]
        public void OnChangeSiblingIndex(int oldValue, int newValue)
        {
            if (newValue >= 0)
                transform.SetSiblingIndex(newValue);
        }

        [PublicAPI]
        public void OnChangeSize(Vector2 oldValue, Vector2 newValue)
        {
            _size = newValue;
            ((RectTransform)transform).sizeDelta = _size;
            var boxCollider2D = GetComponent<BoxCollider2D>();
            if (boxCollider2D != null)
                boxCollider2D.size = _size;
        }

        [ClientRpc]
        public void HideHighlightClientRpc()
        {
            HighlightMode = HighlightMode.Off;
        }

        public virtual void PromptDelete()
        {
            CardGameManager.Instance.Messenger.Prompt(LocalizedDeletePrompt, RequestDelete);
        }

        public void RequestDelete()
        {
            Debug.Log($"RequestDelete {gameObject.name}");
            ToDelete = true;
            if (IsSpawned)
                DeleteServerRpc();
            else
                Destroy(gameObject);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        protected void DeleteServerRpc(bool isLifted = false, RpcParams rpcParams = default)
        {
            TraceServerAction("delete-received", rpcParams.Receive.SenderClientId);
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"CgsNetPlayable: Rejecting delete for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            Debug.Log($"DeleteServerRpc {gameObject.name}");
            if (isLifted)
                OnLifted(rpcParams.Receive.SenderClientId);
            MyNetworkObject.Despawn();
            Destroy(gameObject);
        }

        /// <summary>Called on the server before it deletes this because a player has taken it into their hand.</summary>
        protected virtual void OnLifted(ulong clientId)
        {
            // Child classes may override
        }
    }
}
