/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace Cgs
{
    [NoAutoStaticsCleanup]
    public static class ActiveInputDevice
    {
        public static event Action Changed;
        public static bool UseGamepad { get; private set; }
        public static bool IsSteamDeck { get; private set; }
        public static bool IsOnScreenKeyboardOpen { get; set; }
        public static string BindingGroup => UseGamepad ? "Gamepad" : "Keyboard&Mouse";

        // Steam delivers the on-screen keyboard's final key and its dismissal separately, in either order.
        private const float DismissedKeyGracePeriod = 0.5f;

        private static IDisposable _buttonListener;
        private static float _ignoreKeysUntil;

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            _buttonListener?.Dispose();
            _buttonListener = null;
            InputSystem.onActionChange -= OnActionChange;
            InputSystem.onDeviceChange -= OnDeviceChange;
            Changed = null;
            IsSteamDeck = false;
            IsOnScreenKeyboardOpen = false;
            _ignoreKeysUntil = 0f;
            UseGamepad = false;
        }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            SetGamepad(IsSteamDeck || Gamepad.current != null);
            _buttonListener = InputSystem.onAnyButtonPress.Call(OnButtonPress);
            InputSystem.onActionChange += OnActionChange;
            InputSystem.onDeviceChange += OnDeviceChange;
        }

        public static void EnableSteamDeck()
        {
            if (!IsSteamDeck)
                DeckInputDiagnostics.LogSnapshot("Deck detected");
            IsSteamDeck = true;
            SetGamepad(true);
        }

        /// <summary>Closes the on-screen keyboard, still treating its last keys as controller input.</summary>
        public static void DismissOnScreenKeyboard()
        {
            if (IsOnScreenKeyboardOpen)
                _ignoreKeysUntil = Time.realtimeSinceStartup + DismissedKeyGracePeriod;
            IsOnScreenKeyboardOpen = false;
        }

        private static void OnButtonPress(InputControl control)
        {
            // The official Deck layout sends reserved keys for R4/L4. Treat them as
            // controller input, including when restoring prompts after physical typing.
            if (control.device is Gamepad || IsSteamDeck && control.device is Keyboard keyboard
                && (control == keyboard.f9Key || control == keyboard.f10Key))
                SetGamepad(true);
            else if (control.device is Keyboard && !IsOnScreenKeyboardOpen
                     && Time.realtimeSinceStartup >= _ignoreKeysUntil)
                SetGamepad(false);
            // The Deck's trackpads and touchscreen click as a mouse, so on a Deck only typing selects desktop prompts.
            else if (control.device is Mouse && !IsOnScreenKeyboardOpen && !IsSteamDeck)
                SetGamepad(false);
        }

        private static void OnActionChange(object value, InputActionChange change)
        {
            // Mouse motion (including Deck trackpad/gyro) never changes the prompts.
            // A deliberate stick movement also restores controller prompts; ignore drift.
            if (change == InputActionChange.ActionPerformed && value is InputAction action
                && action.activeControl?.device is Gamepad && action.activeControl.EvaluateMagnitude() > 0.5f)
                SetGamepad(true);
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (IsSteamDeck && change is InputDeviceChange.Added or InputDeviceChange.Removed
                or InputDeviceChange.Reconnected or InputDeviceChange.Disconnected
                or InputDeviceChange.Enabled or InputDeviceChange.Disabled)
                DeckInputDiagnostics.LogDevice(device, change.ToString());

            if (device is not Gamepad)
                return;
            if (change == InputDeviceChange.Added || change == InputDeviceChange.Reconnected
                || change == InputDeviceChange.Enabled)
                SetGamepad(true);
            else if (change == InputDeviceChange.Removed || change == InputDeviceChange.Disconnected
                     || change == InputDeviceChange.Disabled)
                SetGamepad(IsSteamDeck || Gamepad.current != null && Gamepad.current.enabled);
        }

        private static void SetGamepad(bool value)
        {
            if (UseGamepad == value)
                return;
            UseGamepad = value;
            Changed?.Invoke();
        }

        public static string FormatBinding(string display)
        {
            if (!UseGamepad || !IsSteamDeck)
                return display;
            // Steam Input's standard gamepad layout uses these physical Deck labels.
            return display.Replace("Button South", "A").Replace("Button East", "B")
                .Replace("Button West", "X").Replace("Button North", "Y")
                .Replace("Left Shoulder", "L1").Replace("Right Shoulder", "R1")
                .Replace("Left Trigger", "L2").Replace("Right Trigger", "R2")
                .Replace("LB", "L1").Replace("RB", "R1").Replace("LT", "L2").Replace("RT", "R2")
                .Replace("Select", "View").Replace("Start", "Menu");
        }
    }
}
