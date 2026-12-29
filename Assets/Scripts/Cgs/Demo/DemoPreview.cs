/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR && !CGS_SINGLEGAME
using System;
using System.IO;
using System.Linq;
using JetBrains.Annotations;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityExtensionMethods;

namespace Cgs.Demo
{
    [InitializeOnLoad]
    public static class DemoPreview
    {
        private const string Key = "Cgs.Demo.Preview";
        private const string PreviousScene = Key + ".Scene";
        private const string Root = Key + ".Root";

        static DemoPreview() => EditorApplication.playModeStateChanged += OnPlayMode;

        [MenuItem("CGS/Demo/Preview game selection")]
        private static void Games() => Start("games");

        [MenuItem("CGS/Demo/Preview table")]
        private static void Table() => Start("table");

        [MenuItem("CGS/Demo/Preview deck editor")]
        private static void Decks() => Start("decks");

        [MenuItem("CGS/Demo/Preview explorer")]
        private static void Explore() => Start("explore");

        [MenuItem("CGS/Demo/Preview creation controls")]
        private static void Create() => Start("create");

        public static string ReadShot(string id)
        {
            var path = Path.Combine(Application.dataPath, "../tools/demo-video/storyboard.json");
            JObject board;
            try
            {
                board = JObject.Parse(File.ReadAllText(path));
            }
            catch (Exception error)
            {
                throw new InvalidOperationException("Cannot read the demo storyboard at " + path, error);
            }
            var shot = board["captures"].Single(item => (string)item["id"] == id);
            var steps = shot["steps"].Select(step => new
            {
                action = (string)step[0], target = (string)step[1], frames = (int)step[2], expect = (string)step[3]
            });
            return Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                id, game = (string)shot["game"] ?? "", browse = (bool?)shot["browse"] ?? false, steps
            });
        }

        public static void Start(string id)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Stop Play mode and finish compilation before previewing.");
            var json = ReadShot(id);
            var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/MainMenu.unity");
            if (scene == null)
                throw new FileNotFoundException("Demo requires the Main Menu scene.");
            SessionState.SetString(PreviousScene, AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            SessionState.SetString(Key, json);
            EditorSceneManager.playModeStartScene = scene;
            EditorApplication.EnterPlaymode();
        }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Prepare()
        {
            if (string.IsNullOrEmpty(SessionState.GetString(Key, "")))
                return;
            var root = Path.Combine(Path.GetTempPath(), "cgs-preview-" + Guid.NewGuid().ToString("N"));
            PreviewProfile.Begin(root);
            SessionState.SetString(Root, root);
        }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Play()
        {
            var json = SessionState.GetString(Key, "");
            if (string.IsNullOrEmpty(json))
                return;
            if (!PreviewProfile.Active)
                throw new InvalidOperationException("Missing isolated preview profile.");
            var runner = new GameObject(nameof(DemoTrial));
            UnityEngine.Object.DontDestroyOnLoad(runner);
            runner.AddComponent<DemoTrial>().Preview(json, () => EditorApplication.ExitPlaymode());
        }

        private static void OnPlayMode(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode || string.IsNullOrEmpty(SessionState.GetString(Key, "")))
                return;
            var previous = SessionState.GetString(PreviousScene, "");
            EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous)
                ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
            PreviewProfile.End();
            var root = SessionState.GetString(Root, "");
            SessionState.EraseString(Key);
            SessionState.EraseString(Root);
            SessionState.EraseString(PreviousScene);
            if (root.StartsWith(Path.Combine(Path.GetTempPath(), "cgs-preview-"), StringComparison.Ordinal) &&
                Directory.Exists(root))
            {
                try
                {
                    Directory.Delete(root, true);
                }
                catch (Exception error)
                {
                    Debug.LogError($"Cannot remove preview data at {root}: {error.Message}");
                }
            }
        }
    }
}
#endif
