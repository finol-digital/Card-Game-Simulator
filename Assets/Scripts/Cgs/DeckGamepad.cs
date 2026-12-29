/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Cgs
{
    // Own only the device we create. A Unity-recognized gamepad always takes precedence.
    public sealed class DeckGamepad
    {
        private Gamepad _device;
        private GamepadState _last;

        public bool HasOtherGamepad
        {
            get
            {
                foreach (var pad in Gamepad.all)
                {
                    if (pad != _device && pad.enabled)
                        return true;
                }
                return false;
            }
        }

        public void Apply(GamepadState state)
        {
            if (HasOtherGamepad)
            {
                Disconnect();
                return;
            }

            if (_device == null || !_device.added)
            {
                _device = InputSystem.AddDevice<Gamepad>("SteamDeck");
                Debug.Log("[DeckInput] Steam Input virtual gamepad connected");
            }
            else if (_last.buttons == state.buttons && _last.leftStick.Equals(state.leftStick)
                     && _last.rightStick.Equals(state.rightStick) && _last.leftTrigger.Equals(state.leftTrigger)
                     && _last.rightTrigger.Equals(state.rightTrigger))
                return;

            InputSystem.QueueStateEvent(_device, state);
            _last = state;
        }

        public void Disconnect()
        {
            if (_device != null && _device.added)
                InputSystem.RemoveDevice(_device);
            _device = null;
        }
    }
}
