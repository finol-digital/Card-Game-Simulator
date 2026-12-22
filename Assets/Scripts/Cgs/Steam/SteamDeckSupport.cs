/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
using System;
using Cgs.Localization;
using Cgs.Performance;
using Cgs.UI;
using Steamworks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Cgs.Steam
{
    [NoAutoStaticsCleanup]
    public sealed class SteamDeckSupport : MonoBehaviour, IFloatingTextKeyboard
    {
        private const string SteamUnavailableMessage = "Steam Deck features unavailable: ";
        public event Action Dismissed;
        private bool _initialized;
        private Callback<FloatingGamepadTextInputDismissed_t> _dismissed;
        private static bool _isDeckDisplaySet;
        private bool _started;
        private bool _inputInitialized;
        private bool _probe;
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        private const string LayoutDeclined = "SteamDeckLayoutDeclinedV1";
        private const string LayoutPrompt =
            "No CGS controls are mapped. Open Steam controller settings to select the “CGS Steam Deck” layout?";
        private bool _checkLayout;
        private DeckGamepad _gamepad;
        private SteamDeckActions _actions;
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
#if !UNITY_EDITOR
            // Optional: other distributions never load the Steam API
            if (!SteamLaunch.IsDetected())
                return;
            // Choose the Deck's display before the first frame, so the menu is not resized once it is showing
            if (SteamLaunch.IsSteamDeck(Environment.GetEnvironmentVariable))
            {
                ResolutionManager.UseSteamDeckDisplay();
                ActiveInputDevice.EnableSteamDeck();
                _isDeckDisplaySet = true;
            }

            var host = new GameObject(nameof(SteamDeckSupport));
            DontDestroyOnLoad(host);
            host.AddComponent<SteamDeckSupport>();
#endif
        }

        private void Update()
        {
            if (_started)
            {
                if (_initialized)
                    SteamAPI.RunCallbacks();
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
                if (_gamepad != null)
                    UpdateDeckGamepad();
#endif
                return;
            }

            // Steam is not needed to show or use the first screen, so it starts afterwards
            if (!SteamLaunch.IsReadyToStart(StartupTimeline.Session, SceneManager.GetActiveScene().buildIndex))
                return;
            _started = true;
            StartSteam();
        }

        private void StartSteam()
        {
            try
            {
                // Non-Steam builds must remain usable without a running Steam client.
                _initialized = SteamAPI.Init();
                if (!_initialized)
                {
                    Debug.LogWarning(SteamUnavailableMessage + "SteamAPI.Init failed");
                    return;
                }

                Debug.Log($"Steam initialized at {StartupTimeline.ElapsedMs:0} ms");
                if (SteamUtils.IsRunningOnSteamHardware() != ESteamHardwareType.k_ESteamHardwareTypeSteamDeck)
                    return;
                if (!_isDeckDisplaySet)
                    ResolutionManager.UseSteamDeckDisplay();
                ActiveInputDevice.EnableSteamDeck();
                _dismissed = Callback<FloatingGamepadTextInputDismissed_t>.Create(_ => Dismissed?.Invoke());
                gameObject.AddComponent<FloatingTextKeyboard>().Configure(this);

                Invoke(nameof(LogInputDevices), 2f);
                var arguments = Environment.GetCommandLineArgs();
                _probe = Array.IndexOf(arguments, "-cgsSteamInputProbe") >= 0;
                if (_probe)
                {
                    _inputInitialized = SteamInput.Init(false);
                    Debug.Log($"[DeckInput] Steam Input probe initialized={_inputInitialized}");
                }
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
                else if (Array.IndexOf(arguments, "-cgsDisableSteamInputFallback") < 0)
                {
                    if (Array.IndexOf(arguments, "-cgsResetSteamDeckLayoutPrompt") >= 0)
                        PlayerPrefs.DeleteKey(LayoutDeclined);
                    _gamepad = new DeckGamepad();
                }
#endif
            }
            catch (Exception exception) when (exception is DllNotFoundException
                                              || exception is EntryPointNotFoundException
                                              || exception is BadImageFormatException)
            {
                Debug.LogWarning(SteamUnavailableMessage + exception.Message);
            }
        }

#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        private void UpdateDeckGamepad()
        {
            if (_gamepad.HasOtherGamepad || !Application.isFocused)
            {
                _gamepad.Disconnect();
                return;
            }

            try
            {
                if (_actions == null)
                {
                    _inputInitialized = SteamInput.Init(false);
                    if (!_inputInitialized)
                    {
                        Debug.Log("[DeckInput] Steam Input fallback initialization failed");
                        _gamepad = null;
                        return;
                    }
                    _actions = new SteamDeckActions();
                    _checkLayout = PlayerPrefs.GetInt(LayoutDeclined) == 0;
                }

                var state = _actions.Read();
                if (state.HasValue)
                    _gamepad.Apply(state.Value);
                else
                    _gamepad.Disconnect();

                if (_checkLayout && _actions.ShouldOfferLayout())
                {
                    _checkLayout = false;
                    CardGameManager.Instance.Messenger.Ask(new UiMessage("steam.deck.layout", LayoutPrompt),
                        () => PlayerPrefs.SetInt(LayoutDeclined, 1), _actions.OpenLayoutPicker);
                }
            }
            catch (Exception exception) when (exception is DllNotFoundException
                                              || exception is EntryPointNotFoundException
                                              || exception is BadImageFormatException)
            {
                _gamepad.Disconnect();
                _gamepad = null;
                Debug.LogWarning(SteamUnavailableMessage + exception.Message);
            }
        }
#endif

        private void LogInputDevices()
        {
            DeckInputDiagnostics.LogSnapshot("After Steam startup");
            if (!_probe || !_inputInitialized)
                return;

            // SteamAPI.RunCallbacks has updated the controller list since Init(false).
            var handles = new InputHandle_t[Constants.STEAM_INPUT_MAX_COUNT];
            var count = SteamInput.GetConnectedControllers(handles);
            Debug.Log($"[DeckInput] Steam Input controllers={count}");
            for (var i = 0; i < count; i++)
                Debug.Log($"[DeckInput] Steam controller {i} type={SteamInput.GetInputTypeForHandle(handles[i])}");
        }

        public bool Show(bool multiline, RectInt fieldBounds)
        {
            return _initialized && SteamUtils.ShowFloatingGamepadTextInput(multiline
                    ? EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeMultipleLines
                    : EFloatingGamepadTextInputMode.k_EFloatingGamepadTextInputModeModeSingleLine,
                fieldBounds.x, fieldBounds.y, fieldBounds.width, fieldBounds.height);
        }

        public void Hide()
        {
            if (_initialized)
                SteamUtils.DismissFloatingGamepadTextInput();
        }

        private void OnDestroy()
        {
            var keyboard = GetComponent<FloatingTextKeyboard>();
            if (keyboard != null)
                keyboard.Configure(null);
            _dismissed?.Dispose();
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
            _gamepad?.Disconnect();
#endif
            if (_inputInitialized)
                SteamInput.Shutdown();
            if (_initialized)
                SteamAPI.Shutdown();
            _initialized = false;
        }
    }
}
#endif
