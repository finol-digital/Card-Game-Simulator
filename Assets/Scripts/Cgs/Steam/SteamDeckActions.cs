/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
using System.IO;
using Steamworks;
using UnityEngine;
using UnityEngine.InputSystem.LowLevel;

namespace Cgs.Steam
{
    internal sealed class SteamDeckActions
    {
        private const string ActionSet = "Tabletop";
        private readonly InputHandle_t[] _controllers = new InputHandle_t[Constants.STEAM_INPUT_MAX_COUNT];
        private readonly (string Name, GamepadButton Button)[] _buttons =
        {
            (nameof(GamepadButton.South), GamepadButton.South),
            (nameof(GamepadButton.East), GamepadButton.East),
            (nameof(GamepadButton.West), GamepadButton.West),
            (nameof(GamepadButton.North), GamepadButton.North),
            (nameof(GamepadButton.DpadUp), GamepadButton.DpadUp),
            (nameof(GamepadButton.DpadDown), GamepadButton.DpadDown),
            (nameof(GamepadButton.DpadLeft), GamepadButton.DpadLeft),
            (nameof(GamepadButton.DpadRight), GamepadButton.DpadRight),
            (nameof(GamepadButton.LeftShoulder), GamepadButton.LeftShoulder),
            (nameof(GamepadButton.RightShoulder), GamepadButton.RightShoulder),
            (nameof(GamepadButton.LeftStick), GamepadButton.LeftStick),
            (nameof(GamepadButton.RightStick), GamepadButton.RightStick),
            (nameof(GamepadButton.Select), GamepadButton.Select),
            (nameof(GamepadButton.Start), GamepadButton.Start)
        };

        private readonly InputDigitalActionHandle_t[] _digital;
        private InputAnalogActionHandle_t _move;
        private InputAnalogActionHandle_t _look;
        private InputAnalogActionHandle_t _leftTrigger;
        private InputAnalogActionHandle_t _rightTrigger;
        private InputActionSetHandle_t _set;
        private float _nextLookup;
        private bool _manifestRegistered;
        private bool _waiting;
        private bool _receivedInput;
        private readonly EInputActionOrigin[] _origins = new EInputActionOrigin[Constants.STEAM_INPUT_MAX_ORIGINS];
        private readonly DeckLayoutMigration _migration;
        private InputHandle_t _controller;

        public SteamDeckActions()
        {
            _digital = new InputDigitalActionHandle_t[_buttons.Length];
            _migration = new DeckLayoutMigration(HasBindings);
        }

        private static bool TryRegisterManifest()
        {
            // The player data folder is beside the executable. Local Unity builds have only StreamingAssets.
            var root = Path.GetDirectoryName(Application.dataPath);
            var path = Path.Combine(root, "SteamInput", "actions.vdf");
            if (!File.Exists(path))
                path = Path.Combine(Application.streamingAssetsPath, "SteamInput", "actions.vdf");
            return File.Exists(path) && SteamInput.SetInputActionManifestFilePath(path);
        }

        // Steam can deliver the configuration asynchronously after initialization.
        private bool ResolveHandles()
        {
            if (!_manifestRegistered)
            {
                _manifestRegistered = TryRegisterManifest();
                if (!_manifestRegistered && !_waiting)
                    Debug.Log("[DeckInput] Local manifest unavailable, checking Steam's configured actions");
            }

            var set = SteamInput.GetActionSetHandle(ActionSet);
            if (set.m_InputActionSetHandle == 0)
                return false;
            for (var i = 0; i < _buttons.Length; i++)
            {
                _digital[i] = SteamInput.GetDigitalActionHandle(_buttons[i].Name);
                if (_digital[i].m_InputDigitalActionHandle == 0)
                    return false;
            }
            _move = SteamInput.GetAnalogActionHandle("Move");
            _look = SteamInput.GetAnalogActionHandle("Look");
            _leftTrigger = SteamInput.GetAnalogActionHandle("LeftTrigger");
            _rightTrigger = SteamInput.GetAnalogActionHandle("RightTrigger");
            if (_move.m_InputAnalogActionHandle == 0 || _look.m_InputAnalogActionHandle == 0
                || _leftTrigger.m_InputAnalogActionHandle == 0 || _rightTrigger.m_InputAnalogActionHandle == 0)
                return false;
            _set = set;
            return true;
        }

        public GamepadState? Read()
        {
            if (_set.m_InputActionSetHandle == 0)
            {
                if (Time.unscaledTime < _nextLookup)
                    return null;
                _nextLookup = Time.unscaledTime + 2f;
                if (!ResolveHandles())
                {
                    if (!_waiting)
                        Debug.Log("[DeckInput] Waiting for Tabletop Steam Input actions");
                    _waiting = true;
                    return null;
                }
                Debug.Log("[DeckInput] Tabletop Steam Input actions loaded");
            }

            _controller = default;
            var count = SteamInput.GetConnectedControllers(_controllers);
            for (var i = 0; i < count; i++)
            {
                var controller = _controllers[i];
                if (SteamInput.GetInputTypeForHandle(controller) != ESteamInputType.k_ESteamInputType_SteamDeckController)
                    continue;

                _controller = controller;
                SteamInput.ActivateActionSet(controller, _set);
                var state = ReadState(controller);
                if (!_receivedInput && state.HasValue && HasInput(state.Value))
                {
                    Debug.Log("[DeckInput] Received Steam Deck action input");
                    _receivedInput = true;
                }
                return state;
            }
            return null;
        }

        public bool ShouldOfferLayout() =>
            !_receivedInput && _migration.ShouldOffer(_controller.m_InputHandle, Time.unscaledTime);

        private bool? HasBindings()
        {
            if (!SteamInput.GetDeviceBindingRevision(_controller, out _, out _)
                && SteamInput.GetGamepadIndexForController(_controller) < 0)
                return null;

            foreach (var action in _digital)
            {
                if (SteamInput.GetDigitalActionOrigins(_controller, _set, action, _origins) > 0)
                    return true;
            }
            return HasOrigin(_move) || HasOrigin(_look) || HasOrigin(_leftTrigger) || HasOrigin(_rightTrigger);
        }

        private bool HasOrigin(InputAnalogActionHandle_t action) =>
            SteamInput.GetAnalogActionOrigins(_controller, _set, action, _origins) > 0;

        public void OpenLayoutPicker()
        {
            if (_controller.m_InputHandle != 0 && SteamInput.ShowBindingPanel(_controller))
                return;
            Debug.Log("[DeckInput] Steam binding panel unavailable. Select CGS Steam Deck in Controller Settings.");
        }

        // Ignore small stick drift when reporting the first input. Forward the full values to Unity.
        private static bool HasInput(GamepadState state) =>
            state.buttons != 0 || state.leftStick.sqrMagnitude > 0.25f || state.rightStick.sqrMagnitude > 0.25f
            || state.leftTrigger > 0.5f || state.rightTrigger > 0.5f;

        private GamepadState? ReadState(InputHandle_t controller)
        {
            var state = new GamepadState();
            var active = false;
            for (var i = 0; i < _digital.Length; i++)
            {
                var data = SteamInput.GetDigitalActionData(controller, _digital[i]);
                if (data.bActive == 0)
                    continue;
                active = true;
                if (data.bState != 0)
                    state = state.WithButton(_buttons[i].Button);
            }

            var move = SteamInput.GetAnalogActionData(controller, _move);
            var look = SteamInput.GetAnalogActionData(controller, _look);
            var left = SteamInput.GetAnalogActionData(controller, _leftTrigger);
            var right = SteamInput.GetAnalogActionData(controller, _rightTrigger);
            if (!active && move.bActive == 0 && look.bActive == 0 && left.bActive == 0 && right.bActive == 0)
                return null;

            state.leftStick = move.bActive != 0 ? new Vector2(move.x, move.y) : default;
            state.rightStick = look.bActive != 0 ? new Vector2(look.x, look.y) : default;
            state.leftTrigger = left.bActive != 0 ? Mathf.Clamp01(left.x) : 0f;
            state.rightTrigger = right.bActive != 0 ? Mathf.Clamp01(right.x) : 0f;
            return state;
        }
    }
}
#endif
