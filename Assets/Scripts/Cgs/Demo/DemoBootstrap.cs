/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.IO;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play;
using UnityEngine;

[assembly: UnityEngine.Scripting.AlwaysLinkAssembly]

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

#if !CGS_SINGLEGAME
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (!Environment.GetCommandLineArgs().Contains("--cgs-demo"))
                return;

            var profile = Environment.GetEnvironmentVariable("CGS_DEMO_PROFILE");
            var role = Environment.GetEnvironmentVariable("CGS_DEMO_ROLE");
            if (Application.platform != RuntimePlatform.LinuxPlayer || string.IsNullOrEmpty(profile) ||
                !Path.IsPathFullyQualified(profile) || role is not ("host" or "guest" or "solo") ||
                !Application.persistentDataPath.StartsWith(Path.Combine(profile, ".config") + "/",
                    StringComparison.Ordinal))
            {
                Debug.LogError("CGS_DEMO_FAILED: Expected an isolated Linux recording profile.");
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
