/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace Cgs.Editor
{
    /// <summary>
    /// Text shown in play mode fills the project's dynamic TextMesh Pro font assets, and TextMesh Pro saves the grown
    /// atlas into the asset file. TextMesh Pro empties these font assets again when the Editor quits, so this does
    /// the same when play mode ends, and playing or running PlayMode tests leaves the project's files unchanged.
    /// </summary>
    [InitializeOnLoad]
    internal static class DynamicFontAssetReset
    {
        private const string ClearDynamicDataOnBuildProperty = "m_ClearDynamicDataOnBuild";
        private const string ClearMethodName = "ClearCharacterAndGlyphTablesInternal";

        private const string MissingClearMethodWarning =
            "DynamicFontAssetReset: TextMesh Pro no longer has " + ClearMethodName +
            ", so dynamic font assets keep the glyphs added in play mode.";

        static DynamicFontAssetReset()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode)
                ClearDynamicFontAssets();
        }

        private static void ClearDynamicFontAssets()
        {
            // The same clear that TextMesh Pro does when the Editor quits, which keeps the font features
            var clear = typeof(TMP_FontAsset).GetMethod(ClearMethodName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (clear == null)
            {
                Debug.LogWarning(MissingClearMethodWarning);
                return;
            }

            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(TMP_FontAsset), new[] { "Assets" }))
            {
                var fontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (fontAsset == null || !IsClearedDynamicFontAsset(fontAsset) || fontAsset.atlasTexture == null ||
                    fontAsset.atlasTexture.width <= 1)
                    continue;

                clear.Invoke(fontAsset, null);
                EditorUtility.SetDirty(fontAsset);
                AssetDatabase.SaveAssetIfDirty(fontAsset);
            }
        }

        // Dynamic font assets set to clear their dynamic data on build are kept empty in the project
        private static bool IsClearedDynamicFontAsset(TMP_FontAsset fontAsset)
        {
            if (fontAsset.atlasPopulationMode is not (AtlasPopulationMode.Dynamic or AtlasPopulationMode.DynamicOS))
                return false;

            using var serializedFontAsset = new SerializedObject(fontAsset);
            var clearDynamicDataOnBuild = serializedFontAsset.FindProperty(ClearDynamicDataOnBuildProperty);
            return clearDynamicDataOnBuild != null && clearDynamicDataOnBuild.boolValue;
        }
    }
}
