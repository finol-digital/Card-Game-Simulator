/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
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
    /// Only font assets that were empty when play mode started are cleared, so glyphs added in edit mode are kept.
    /// </summary>
    [InitializeOnLoad]
    internal static class DynamicFontAssetReset
    {
        private const string ClearDynamicDataOnBuildProperty = "m_ClearDynamicDataOnBuild";
        private const string ClearMethodName = "ClearCharacterAndGlyphTablesInternal";
        private const string EmptyFontAssetGuidsKey = "Cgs.Editor.DynamicFontAssetReset.EmptyFontAssetGuids";

        private const string MissingClearMethodWarning =
            "DynamicFontAssetReset: TextMesh Pro no longer has " + ClearMethodName +
            ", so dynamic font assets keep the glyphs added in play mode.";

        static DynamicFontAssetReset()
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    // Session state survives the domain reload that may come with entering play mode
                    SessionState.SetString(EmptyFontAssetGuidsKey, string.Join(";", FindClearedDynamicFontAssets()
                        .Where(pair => !HasGlyphs(pair.Value)).Select(pair => pair.Key)));
                    break;
                case PlayModeStateChange.EnteredEditMode:
                    var emptyGuids = SessionState.GetString(EmptyFontAssetGuidsKey, string.Empty).Split(';');
                    SessionState.EraseString(EmptyFontAssetGuidsKey);
                    ClearDynamicFontAssets(emptyGuids.Where(guid => !string.IsNullOrEmpty(guid)).ToHashSet());
                    break;
            }
        }

        private static void ClearDynamicFontAssets(ICollection<string> emptyGuids)
        {
            if (emptyGuids.Count == 0)
                return;

            // The same clear that TextMesh Pro does when the Editor quits, which keeps the font features
            // TextMesh Pro has no public equivalent, and a missing method is handled below.
            var clear = typeof(TMP_FontAsset).GetMethod(ClearMethodName,
                BindingFlags.Instance | BindingFlags.NonPublic); // NOSONAR
            if (clear == null)
            {
                Debug.LogWarning(MissingClearMethodWarning);
                return;
            }

            foreach (var (guid, fontAsset) in FindClearedDynamicFontAssets())
            {
                if (!emptyGuids.Contains(guid) || !HasGlyphs(fontAsset))
                    continue;

                clear.Invoke(fontAsset, null);
                EditorUtility.SetDirty(fontAsset);
                AssetDatabase.SaveAssetIfDirty(fontAsset);
            }
        }

        private static IEnumerable<KeyValuePair<string, TMP_FontAsset>> FindClearedDynamicFontAssets()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(TMP_FontAsset), new[] { "Assets" }))
            {
                var fontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (fontAsset != null && IsClearedDynamicFontAsset(fontAsset))
                    yield return new KeyValuePair<string, TMP_FontAsset>(guid, fontAsset);
            }
        }

        // An empty dynamic font asset keeps a 1x1 atlas until it rasterizes its first glyph
        private static bool HasGlyphs(TMP_FontAsset fontAsset) =>
            fontAsset.atlasTexture != null && fontAsset.atlasTexture.width > 1;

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
