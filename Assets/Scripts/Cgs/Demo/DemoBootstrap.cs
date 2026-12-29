/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if CGS_DEMO && UNITY_STANDALONE_OSX && !UNITY_EDITOR
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;
#endif
using System;
using Cgs.CardGameView.Multiplayer;
#if !CGS_SINGLEGAME && !UNITY_EDITOR
using System.IO;
using System.Linq;
using Cgs.Play;
using JetBrains.Annotations;
using UnityEngine;
#endif

[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]
// The version that Unity gives assemblies by default
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]

namespace Cgs.Demo
{
    public static class DemoBootstrap
    {
        public static IDisposable UseShuffleSeed(uint seed)
        {
            var previous = ThreadSafeRandom.ShuffleIndex;
            var sequence = new Unity.Mathematics.Random(seed);
            ThreadSafeRandom.ShuffleIndex = sequence.NextInt;
            return new ShuffleScope(() => ThreadSafeRandom.ShuffleIndex = previous);
        }

        private sealed class ShuffleScope : IDisposable
        {
            private Action _restore;

            public ShuffleScope(Action restore) => _restore = restore;

            public void Dispose()
            {
                _restore?.Invoke();
                _restore = null;
            }
        }

#if !CGS_SINGLEGAME && !UNITY_EDITOR
        private static bool Requested => Environment.GetCommandLineArgs().Contains("--cgs-demo");

        private static bool ValidProfile(string profile) =>
            !string.IsNullOrEmpty(profile) && Path.IsPathFullyQualified(profile) && Directory.Exists(profile);

#if UNITY_STANDALONE_OSX
        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void PrepareProfile()
        {
            var profile = Environment.GetEnvironmentVariable("CGS_DEMO_PROFILE");
            if (!Requested || !ValidProfile(profile))
                return;
            try
            {
                PlayerPrefs.Begin(Path.Combine(profile, "preview"));
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
#endif

        private static bool Isolated()
        {
#if UNITY_STANDALONE_OSX
            return PlayerPrefs.Active;
#else
            var profile = Environment.GetEnvironmentVariable("CGS_DEMO_PROFILE");
            return Application.platform == RuntimePlatform.LinuxPlayer && ValidProfile(profile) &&
                   Application.persistentDataPath.StartsWith(Path.Combine(profile, ".config") + "/",
                       StringComparison.Ordinal);
#endif
        }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (!Requested)
                return;
            var role = Environment.GetEnvironmentVariable("CGS_DEMO_ROLE");
            if (!Isolated() || role is not ("host" or "guest" or "solo"))
            {
                Debug.LogError("CGS_DEMO_FAILED: Expected an isolated recording profile.");
                Application.Quit(1);
                return;
            }

            PlayerPrefs.SetInt("HasSeenWelcome", 1);
            PlayerPrefs.SetString(Scoreboard.PlayerNamePlayerPrefs, role == "guest" ? "Player 2" : "Player 1");
            var shuffle = UseShuffleSeed(42);
            Application.quitting += shuffle.Dispose;
            Application.runInBackground = true;
            var runner = new GameObject(nameof(DemoTrial));
            UnityEngine.Object.DontDestroyOnLoad(runner);
            runner.AddComponent<DemoTrial>().Begin(role);
        }
#endif
    }
}
