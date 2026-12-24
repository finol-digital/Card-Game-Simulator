/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using Cgs.Play.Multiplayer;
using JetBrains.Annotations;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.CardGameView.Multiplayer
{
    public class Counter : CgsNetPlayable, ICounterDropHandler
    {
        public override string DeletePrompt => "Delete counter?";
        protected override UiMessage LocalizedDeletePrompt => new UiMessage("play.delete.counter", DeletePrompt);

        protected override bool CanClientRequestOwnedObject => true;

        protected override bool IsAdditionalClientAuthorized(ulong clientId) => true;

        public const int DefaultValue = 1;

        [SerializeField] Image counterImage;
        [SerializeField] Transform logoTransform;
        [SerializeField] Text valueText;

        protected override Graphic SelectableGraphic => counterImage != null ? counterImage : base.SelectableGraphic;

        public override string ViewValue => $"Counter: {Value}";

        public int Value
        {
            get => IsSpawned ? _valueNetworkVariable.Value : _value;
            set
            {
                var oldValue = _value;
                _value = value;
                if (IsSpawned)
                {
                    CgsNetDiagnostics.Record("counter-value-send", this);
                    UpdateValueServerRpc(_value);
                }
                else
                    OnChangeValue(oldValue, _value);
            }
        }

        private int _value = DefaultValue;
        private NetworkVariable<int> _valueNetworkVariable;

        public Color CounterColor
        {
            get => _counterColor;
            set
            {
                var oldValue = new Vector3(_counterColor.r, _counterColor.g, _counterColor.b);
                _counterColor = value;
                var newValue = new Vector3(_counterColor.r, _counterColor.g, _counterColor.b);
                if (IsSpawned)
                    UpdateColorServerRpc(newValue);
                else
                    OnChangeColor(oldValue, newValue);
            }
        }

        private Color _counterColor = Color.white;
        private NetworkVariable<Vector3> _colorNetworkVariable;

        protected override void OnAwakePlayable()
        {
            _valueNetworkVariable = new NetworkVariable<int>();
            _valueNetworkVariable.OnValueChanged += OnChangeValue;
            _colorNetworkVariable = new NetworkVariable<Vector3>();
            _colorNetworkVariable.OnValueChanged += OnChangeColor;
        }

        protected override void SeedNetworkStateFromLocal()
        {
            // The counter already shows this state, so seed it without the change callbacks
            _valueNetworkVariable.OnValueChanged -= OnChangeValue;
            _valueNetworkVariable.Value = _value;
            _valueNetworkVariable.OnValueChanged += OnChangeValue;

            _colorNetworkVariable.OnValueChanged -= OnChangeColor;
            _colorNetworkVariable.Value = new Vector3(_counterColor.r, _counterColor.g, _counterColor.b);
            _colorNetworkVariable.OnValueChanged += OnChangeColor;
        }

        protected override void OnNetworkSpawnPlayable()
        {
            // Initial synchronization does not invoke OnValueChanged for players joining an existing game
            OnChangeValue(_value, _valueNetworkVariable.Value);
            if (!Vector3.zero.Equals(_colorNetworkVariable.Value))
                counterImage.color = new Color(_colorNetworkVariable.Value.x, _colorNetworkVariable.Value.y,
                    _colorNetworkVariable.Value.z);
        }

        protected override void OnStartPlayable()
        {
            gameObject.GetOrAddComponent<CounterDropArea>().DropHandler = this;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdateValueServerRpc(int value, RpcParams rpcParams = default)
        {
            TraceServerAction("counter-value-received", rpcParams.Receive.SenderClientId);
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"Counter: Rejecting value update for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            _valueNetworkVariable.Value = value;
        }

        [PublicAPI]
        public void OnChangeValue(int oldValue, int newValue)
        {
            _value = newValue;
            if (newValue == 0)
            {
                logoTransform.gameObject.SetActive(true);
                valueText.gameObject.SetActive(false);
            }
            else
            {
                logoTransform.gameObject.SetActive(false);
                valueText.gameObject.SetActive(true);
                LocalizedUiText.SetNumber(valueText, newValue);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UpdateColorServerRpc(Vector3 value, RpcParams rpcParams = default)
        {
            if (!IsClientAuthorized(rpcParams.Receive.SenderClientId))
            {
                Debug.LogWarning(
                    $"Counter: Rejecting color update for {gameObject.name} from non-owner client {rpcParams.Receive.SenderClientId}");
                return;
            }

            _colorNetworkVariable.Value = value;
        }

        [PublicAPI]
        public void OnChangeColor(Vector3 oldValue, Vector3 newValue)
        {
            _counterColor = new Color(newValue.x, newValue.y, newValue.z);
            counterImage.color = _counterColor;
        }

        public static Counter GetPointerDrag(PointerEventData eventData)
        {
            return eventData.pointerDrag == null ? null : eventData.pointerDrag.GetComponent<Counter>();
        }

        public void OnDrop(Counter counter)
        {
            // Counters at 0 show the logo instead of a number, so they stay separate
            if (Value == 0 || counter.Value == 0)
                return;

            counter.Value += Value;
            RequestDelete();
        }
    }
}
