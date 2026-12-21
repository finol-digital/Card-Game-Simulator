/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;
#endif
using UnityEngine;
using UnityEngine.InputSystem;

namespace Cgs
{
    public enum ScreenOrientationPref
    {
        OsControl,
        AutoRotate,
        Portrait,
        Landscape
    }

    public class ScreenOrientationManager : MonoBehaviour
    {
        private const string PlayerPrefScreenOrientation = "ScreenOrientation";
        private const string PlayerPrefGamepadLockToLandscape = "GamepadLockToLandscape";

        public static ScreenOrientationPref PreferredScreenOrientation
        {
            get => (ScreenOrientationPref)PlayerPrefs.GetInt(PlayerPrefScreenOrientation);
            set
            {
                if (value == PreferredScreenOrientation)
                    return;
                PlayerPrefs.SetInt(PlayerPrefScreenOrientation, (int)value);
                ResetOrientation();
            }
        }

        public static bool DoesGamepadLockToLandscape
        {
            get => PlayerPrefs.GetInt(PlayerPrefGamepadLockToLandscape, 0) == 1;
            set
            {
                if (value == DoesGamepadLockToLandscape)
                    return;
                PlayerPrefs.SetInt(PlayerPrefGamepadLockToLandscape, value ? 1 : 0);
                ResetOrientation();
            }
        }

        private static bool DoesOsWantAutoRotation
        {
            get
            {
                // ReSharper disable once ConvertToConstant.Local
                var doesOsWantAutoRotation = true;
#if UNITY_ANDROID && !UNITY_EDITOR
                using (AndroidJavaClass actClass = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    AndroidJavaObject context = actClass.GetStatic<AndroidJavaObject>("currentActivity");
                    AndroidJavaClass systemGlobal = new AndroidJavaClass("android.provider.Settings$System");
                    int rotationOn =
 systemGlobal.CallStatic<int>("getInt", context.Call<AndroidJavaObject>("getContentResolver"), "accelerometer_rotation");
                    doesOsWantAutoRotation = rotationOn==1;
                }
#endif
                // ReSharper disable once ConditionIsAlwaysTrueOrFalse
                return doesOsWantAutoRotation;
            }
        }

        private static void ResetOrientation()
        {
            if (DoesGamepadLockToLandscape && IsGamepadConnected)
            {
                Screen.autorotateToPortrait = false;
                Screen.autorotateToPortraitUpsideDown = false;
                Screen.autorotateToLandscapeLeft = true;
                Screen.autorotateToLandscapeRight = false;
                Screen.orientation = ScreenOrientation.LandscapeLeft;
            }
            else
            {
                var isAutoRotationOn = PreferredScreenOrientation == ScreenOrientationPref.AutoRotate
                                       || (PreferredScreenOrientation == ScreenOrientationPref.OsControl &&
                                           DoesOsWantAutoRotation);
                Screen.autorotateToPortrait =
                    isAutoRotationOn || PreferredScreenOrientation == ScreenOrientationPref.Portrait;
                Screen.autorotateToPortraitUpsideDown =
                    isAutoRotationOn || PreferredScreenOrientation == ScreenOrientationPref.Portrait;
                Screen.autorotateToLandscapeLeft =
                    isAutoRotationOn || PreferredScreenOrientation == ScreenOrientationPref.Landscape;
                Screen.autorotateToLandscapeRight = isAutoRotationOn;
                switch (PreferredScreenOrientation)
                {
                    case ScreenOrientationPref.Landscape:
                        Screen.orientation = ScreenOrientation.LandscapeLeft;
                        break;
                    case ScreenOrientationPref.Portrait:
                        Screen.orientation = ScreenOrientation.Portrait;
                        break;
                    case ScreenOrientationPref.OsControl:
                    case ScreenOrientationPref.AutoRotate:
                    default:
                        Screen.orientation = ScreenOrientation.AutoRotation;
                        break;
                }
            }
        }

        private static bool IsGamepadConnected => Gamepad.all.Count > 0;

        private bool _wasGamepadConnected;

        // Unity invokes this callback on the component instance.
#pragma warning disable S2325
        protected void OnApplicationFocus(bool haveFocus)
#pragma warning restore S2325
        {
            if (haveFocus)
                ResetOrientation();
        }

        protected void Update()
        {
            if (DoesGamepadLockToLandscape && IsGamepadConnected != _wasGamepadConnected)
                ResetOrientation();
            _wasGamepadConnected = IsGamepadConnected;
        }
    }
}
