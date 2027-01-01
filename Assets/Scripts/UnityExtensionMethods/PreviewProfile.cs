/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace UnityExtensionMethods
{
    // A preview never seeds its preferences from the user's account. The caller owns
    // the disposable directory and keeps it alive until the last scene unloads.
    [NoAutoStaticsCleanup]
    public static class PreviewProfile
    {
        private static readonly Dictionary<string, object> Values = new();
        private static string _root;

        public static string DataPath => _root ?? Application.persistentDataPath;
        public static bool Active => _root != null;

        public static void Begin(string directory)
        {
            if (Active || !Path.IsPathFullyQualified(directory) || Directory.Exists(directory))
                throw new InvalidOperationException("Preview requires a fresh private directory.");
            Directory.CreateDirectory(directory);
            _root = directory;
            Values.Clear();
            Values["LanguageCode"] = "en";
            Values["HasSeenWelcome"] = 1;
        }

        public static void End()
        {
            _root = null;
            Values.Clear();
        }

        private static T Read<T>(string key, T fallback) =>
            Values.TryGetValue(key, out var value) && value is T typed ? typed : fallback;

        public static string GetString(string key, string fallback = "") =>
            Active ? Read(key, fallback) : PlayerPrefs.GetString(key, fallback);

        public static int GetInt(string key, int fallback = 0) =>
            Active ? Read(key, fallback) : PlayerPrefs.GetInt(key, fallback);

        public static float GetFloat(string key, float fallback = 0) =>
            Active ? Read(key, fallback) : PlayerPrefs.GetFloat(key, fallback);

        public static bool HasKey(string key) => Active ? Values.ContainsKey(key) : PlayerPrefs.HasKey(key);

        public static void SetInt(string key, int value)
        {
            if (Active)
                Values[key] = value;
            else
                PlayerPrefs.SetInt(key, value);
        }

        public static void SetFloat(string key, float value)
        {
            if (Active)
                Values[key] = value;
            else
                PlayerPrefs.SetFloat(key, value);
        }

        public static void SetString(string key, string value)
        {
            if (Active)
                Values[key] = value;
            else
                PlayerPrefs.SetString(key, value);
        }

        public static void DeleteKey(string key)
        {
            if (Active)
                Values.Remove(key);
            else
                PlayerPrefs.DeleteKey(key);
        }

        public static void Save()
        {
            if (!Active)
                PlayerPrefs.Save();
        }
    }
}
#endif
