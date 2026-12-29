/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;
#endif
using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Cgs.Localization
{
    [NoAutoStaticsCleanup]
    public static class CgsLocalization
    {
        public const string TableName = "CgsUi";
        private const string InitializationError = "CGS localization initialization failed; retaining English UI.";
        private static LocalizationSettings _settings;
        private static AsyncOperationHandle<LocalizationSettings> _initialization;
        private static bool _initializationCompleted;
        private static int _generation;
        private static Locale _requestedLocale;
        private static LocaleChangeQueue _queue;

        public static bool IsReady { get; private set; }

        /// <summary>Initialization has finished, successfully (<see cref="IsReady"/>) or not.</summary>
        public static bool IsInitializationComplete => _initializationCompleted;
        public static string CurrentLocale => IsReady ? _settings.GetSelectedLocale()?.Identifier.Code : null;

        /// <summary>
        /// The language startup selects, known before initialization finishes; null if the settings have no CGS
        /// startup selector.
        /// </summary>
        public static string StartupLanguage => LocalizationSettings.Instance.GetStartupLocaleSelectors()
            .OfType<CgsLocaleSelector>().FirstOrDefault()?.StartupCode();
        public static event Action Changed;
        public static IReadOnlyList<SupportedLanguage> Languages => Selector?.Languages ?? Array.Empty<SupportedLanguage>();
        private static CgsLocaleSelector Selector => _settings == null ? null :
            _settings.GetStartupLocaleSelectors().OfType<CgsLocaleSelector>().FirstOrDefault();

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            if (_settings != null)
                _settings.OnSelectedLocaleChanged -= OnLocaleChanged;
            _settings = null;
            _initialization = default;
            _initializationCompleted = false;
            IsReady = false;
            Changed = null;
            _generation++;
            _requestedLocale = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Initialize()
        {
            try
            {
                if (Application.isPlaying && _queue == null)
                {
                    var queueObject = new GameObject("CGS Localization");
                    UnityEngine.Object.DontDestroyOnLoad(queueObject);
                    _queue = queueObject.AddComponent<LocaleChangeQueue>();
                }

                var settings = LocalizationSettings.Instance;
                var operation = settings.GetInitializationOperation();
                if (_settings == settings && IsReady && _initialization.Equals(operation))
                    return;
                if (_settings != settings || !_initialization.Equals(operation))
                {
                    if (_settings != null)
                        _settings.OnSelectedLocaleChanged -= OnLocaleChanged;
                    _settings = settings;
                    _initialization = operation;
                    _initializationCompleted = false;
                    var wasReady = IsReady;
                    IsReady = false;
                    var generation = ++_generation;
                    operation.Completed += result => CompleteInitialization(result, settings, generation);
                    if (wasReady && !operation.IsDone)
                        Changed?.Invoke();
                }

                // Completed callbacks can be deferred, and Editor startup can replace
                // a pending operation. Reconcile the current handle instead of latching
                // permanently onto the first initialization attempt.
                if (operation.IsDone)
                    CompleteInitialization(operation, settings, _generation);
            }
            catch (Exception error)
            {
                Debug.LogError(InitializationError + " " + error.Message);
            }
        }

        private static void CompleteInitialization(AsyncOperationHandle<LocalizationSettings> result,
            LocalizationSettings settings, int generation)
        {
            if (generation != _generation || settings == null || settings != _settings
                || _initializationCompleted || !_initialization.Equals(result)
                || !settings.GetInitializationOperation().Equals(result))
                return;
            _initializationCompleted = true;
            IsReady = result.Status == AsyncOperationStatus.Succeeded && Selector != null;
            if (IsReady)
                settings.OnSelectedLocaleChanged += OnLocaleChanged;
            else
                Debug.LogError($"{InitializationError} Status: {result.Status}; " +
                    $"startup selector available: {Selector != null}; {result.OperationException}");
            Changed?.Invoke();
        }

        private static void OnLocaleChanged(Locale locale) => Changed?.Invoke();

        // Native dialogs accept a one-time string rather than a live binding. Only
        // read an already loaded table; never block the browser/player to open one.
        public static string Text(UiMessage message)
        {
            message = message.Resolve();
            if (!IsReady)
                return message.English;
            var operation = LocalizationSettings.StringDatabase.GetTableAsync(TableName);
            if (!operation.IsDone || operation.Status != AsyncOperationStatus.Succeeded)
                return message.English;
            var entry = operation.Result.GetEntry(message.Key);
            return entry == null || string.IsNullOrWhiteSpace(entry.Value)
                ? message.English : entry.GetLocalizedString(message.Arguments);
        }

        public static bool SelectLanguage(string code)
        {
            Initialize();
            // Keep the latest valid choice queued while a previous locale preloads.
            if ((!IsReady && _initializationCompleted) || Selector?.ExactCode(code) == null)
                return false;
            var locale = LocalizationSettings.AvailableLocales.Locales.FirstOrDefault(item =>
                string.Equals(item.Identifier.Code, code, StringComparison.OrdinalIgnoreCase));
            if (locale == null)
                return false;
            _requestedLocale = locale;
            PlayerPrefs.SetString(CgsLocaleSelector.PreferenceKey, locale.Identifier.Code);
            PlayerPrefs.Save();
            return true;
        }

        internal static void ApplyPendingLanguage()
        {
            if (_requestedLocale == null || !IsReady
                || !LocalizationSettings.InitializationOperation.IsDone)
                return;
            var locale = _requestedLocale;
            _requestedLocale = null;
            LocalizationSettings.SelectedLocale = locale;
            Initialize();
        }
    }
}
