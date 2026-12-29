/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
using System;
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
using Cgs.Localization;
#endif
using Cgs.Performance;
using Cgs.UI;
using JetBrains.Annotations;
using Steamworks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// The version that Unity gives assemblies by default
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]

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
        private float _retrySteamAt;
        private bool _probeInitialized;
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
        private const string LayoutDeclined = "SteamDeckLayoutDeclinedV1";
        private const string LayoutPrompt =
            "No CGS controls are mapped. Open Steam controller settings to select the “CGS Steam Deck” layout?";
        private bool _checkLayout;
        private DeckGamepad _gamepad;
        private SteamDeckActions _actions;
        private DeckInputSession _session;
#endif

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            if (Application.isEditor)
                return;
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
            if (Time.unscaledTime < _retrySteamAt)
                return;
            if (_retrySteamAt == 0f && !SteamLaunch.IsReadyToStart(StartupTimeline.Session,
                    SceneManager.GetActiveScene().buildIndex))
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
                    if (_retrySteamAt == 0f)
                        Debug.LogWarning(SteamUnavailableMessage + "SteamAPI.Init failed. Retrying in 5 seconds.");
                    _retrySteamAt = Time.unscaledTime + 5f;
                    _started = false;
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
                if (Array.IndexOf(arguments, "-cgsSteamInputProbe") >= 0)
                {
                    _probeInitialized = SteamInput.Init(false);
                    Debug.Log($"[DeckInput] Steam Input probe initialized={_probeInitialized}");
                }
#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_WIN
                else if (Array.IndexOf(arguments, "-cgsDisableSteamInputFallback") < 0)
                {
                    if (Array.IndexOf(arguments, "-cgsResetSteamDeckLayoutPrompt") >= 0)
                    {
                        PlayerPrefs.DeleteKey(LayoutDeclined);
                        PlayerPrefs.Save();
                    }
                    _gamepad = new DeckGamepad();
                    _session = new DeckInputSession(() => SteamInput.Init(false), PollDeckActions);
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
            if (_gamepad.HasOtherGamepad || !Application.isFocused || !_session.TryPoll(Time.unscaledTime))
                _gamepad.Disconnect();
        }

        private static void OpenLayoutPicker(InputHandle_t controller)
        {
            if (SteamInput.ShowBindingPanel(controller))
                return;

            const string instructions = "Could not open Steam settings. Open Controller Settings in Steam and select the “CGS Steam Deck” layout.";
            Debug.Log("[DeckInput] " + instructions);
            CardGameManager.Instance.Messenger.Show(new UiMessage("steam.deck.settings", instructions));
        }

        private void PollDeckActions()
        {
            if (_actions == null)
            {
                _actions = new SteamDeckActions();
                _checkLayout = PlayerPrefs.GetInt(LayoutDeclined) == 0;
            }

            var state = _actions.Read();
            if (state.HasValue)
                _gamepad.Apply(state.Value);
            else
                _gamepad.Disconnect();

            if (_checkLayout && _actions.ShouldOfferLayout(out var controller))
                OfferLayout(controller);
        }

        private void OfferLayout(InputHandle_t controller)
        {
            _checkLayout = false;
            CardGameManager.Instance.Messenger.Ask(new UiMessage("steam.deck.layout", LayoutPrompt),
                () =>
                {
                    PlayerPrefs.SetInt(LayoutDeclined, 1);
                    PlayerPrefs.Save();
                }, () => OpenLayoutPicker(controller));
        }
#endif

        private void LogInputDevices()
        {
            DeckInputDiagnostics.LogSnapshot("After Steam startup");
            if (!_probeInitialized)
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
            if (_session is { Initialized: true })
                SteamInput.Shutdown();
#endif
            if (_probeInitialized)
                SteamInput.Shutdown();
            if (_initialized)
                SteamAPI.Shutdown();
            _initialized = false;
        }
    }
}
#endif
