/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;
#endif
using Cgs.CardGameView.Multiplayer;
using Cgs.UI.ScrollRects;
using System;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Cgs.Play
{
    [NoAutoStaticsCleanup]
    public static class PlaySettings
    {
        private const string PlayerPrefsAutoStackCards = "AutoStackCards";
        private const string PlayerPrefsDieFaceCount = "DieFaceCount";
        private const string PlayerPrefsDoubleClickToRollDice = "DoubleClickToRollDice";
        private const string PlayerPrefsShakeToRollDice = "ShakeToRollDice";
        private const string PlayerPrefsDoubleClickToViewStacks = "DoubleClickToViewStacks";
        private const string PlayerPrefsStackViewerOverlap = "StackViewerOverlap";
        private const string PlayerPrefsShowActionsMenu = "ShowActionsMenu";
        private const string PlayerPrefsDefaultZoom = "DefaultZoom";
        private const string PlayerPrefsPieceSize = "DiceAndCounterDisplaySize";
        private const string PlayerPrefsAlwaysLoadStartDecksPrefix = "AlwaysLoadStartDecks:";
        private const string PlayerPrefsLoadLastSessionPrefix = "LoadLastSession:";

        public static event Action PieceSizeChanged;

        public static PieceDisplaySize PieceSize
        {
            get => PieceDisplayPolicy.Normalize(PlayerPrefs.GetInt(PlayerPrefsPieceSize));
            set
            {
                var choice = PieceDisplayPolicy.Normalize((int)value);
                var previous = PieceSize;
                PlayerPrefs.SetInt(PlayerPrefsPieceSize, (int)choice);
                if (previous != choice)
                    PieceSizeChanged?.Invoke();
            }
        }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPieceSizeListeners()
        {
            PieceSizeChanged = null;
        }

        public static bool AutoStackCards
        {
            get => PlayerPrefs.GetInt(PlayerPrefsAutoStackCards, 1) == 1;
            set => PlayerPrefs.SetInt(PlayerPrefsAutoStackCards, value ? 1 : 0);
        }

        public static int DieFaceCount
        {
            get => PlayerPrefs.GetInt(PlayerPrefsDieFaceCount, Die.DefaultMax);
            set => PlayerPrefs.SetInt(PlayerPrefsDieFaceCount, value);
        }

        public static bool DoubleClickToRollDice
        {
            get => PlayerPrefs.GetInt(PlayerPrefsDoubleClickToRollDice, 1) == 1;
            set => PlayerPrefs.SetInt(PlayerPrefsDoubleClickToRollDice, value ? 1 : 0);
        }

        public static bool ShakeToRollDice
        {
            get => PlayerPrefs.GetInt(PlayerPrefsShakeToRollDice, 1) == 1;
            set => PlayerPrefs.SetInt(PlayerPrefsShakeToRollDice, value ? 1 : 0);
        }

        public static bool DoubleClickToViewStacks
        {
            get => PlayerPrefs.GetInt(PlayerPrefsDoubleClickToViewStacks, 1) == 1;
            set => PlayerPrefs.SetInt(PlayerPrefsDoubleClickToViewStacks, value ? 1 : 0);
        }

        public static int StackViewerOverlap
        {
            get => PlayerPrefs.GetInt(PlayerPrefsStackViewerOverlap, 1);
            set => PlayerPrefs.SetInt(PlayerPrefsStackViewerOverlap, value);
        }

        public static bool ShowActionsMenu
        {
            get => PlayerPrefs.GetInt(PlayerPrefsShowActionsMenu, 1) == 1;
            set => PlayerPrefs.SetInt(PlayerPrefsShowActionsMenu, value ? 1 : 0);
        }

        public static float DefaultZoom
        {
            get => PlayerPrefs.GetFloat(PlayerPrefsDefaultZoom, RotateZoomableScrollRect.DefaultZoom);
            set => PlayerPrefs.SetFloat(PlayerPrefsDefaultZoom, value);
        }

        /// <summary>Whether the player has chosen a zoom; until then, tables open fully in view.</summary>
        public static bool HasSavedZoom => PlayerPrefs.HasKey(PlayerPrefsDefaultZoom);

        public static void ClearSavedZoom() => PlayerPrefs.DeleteKey(PlayerPrefsDefaultZoom);

        /// <summary>Whether starting the game with <paramref name="gameId"/> loads its start decks without asking.</summary>
        public static bool GetAlwaysLoadStartDecks(string gameId) =>
            GetGameChoice(PlayerPrefsAlwaysLoadStartDecksPrefix, gameId);

        public static void SetAlwaysLoadStartDecks(string gameId, bool alwaysLoad) =>
            SetGameChoice(PlayerPrefsAlwaysLoadStartDecksPrefix, gameId, alwaysLoad);

        /// <summary>Whether starting the game with <paramref name="gameId"/> alone loads its last session.</summary>
        public static LastSessionLoading GetLoadLastSession(string gameId)
        {
            if (string.IsNullOrEmpty(gameId))
                return LastSessionLoading.Ask;
            var choice = (LastSessionLoading)PlayerPrefs.GetInt(PlayerPrefsLoadLastSessionPrefix + gameId,
                (int)LastSessionLoading.Ask);
            return choice is LastSessionLoading.Always or LastSessionLoading.Never ? choice : LastSessionLoading.Ask;
        }

        public static void SetLoadLastSession(string gameId, LastSessionLoading choice)
        {
            if (!string.IsNullOrEmpty(gameId))
                PlayerPrefs.SetInt(PlayerPrefsLoadLastSessionPrefix + gameId, (int)choice);
        }

        private static bool GetGameChoice(string prefix, string gameId) =>
            !string.IsNullOrEmpty(gameId) && PlayerPrefs.GetInt(prefix + gameId) == 1;

        private static void SetGameChoice(string prefix, string gameId, bool isChosen)
        {
            if (string.IsNullOrEmpty(gameId))
                return;
            if (isChosen)
                PlayerPrefs.SetInt(prefix + gameId, 1);
            else
                PlayerPrefs.DeleteKey(prefix + gameId);
        }
    }
}
