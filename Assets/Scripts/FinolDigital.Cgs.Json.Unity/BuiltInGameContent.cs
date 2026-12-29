/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace FinolDigital.Cgs.Json.Unity
{
    // Shipped author catalogs, not machine translation or source-text substitution.
    [NoAutoStaticsCleanup]
    public static class BuiltInGameContent
    {
        private static readonly Dictionary<string, JObject> Packages = new();
        private static readonly Dictionary<string, string> Names = new()
        {
            ["Standard Playing Cards"] = "Standard", ["Mahjong"] = "Mahjong", ["Dominoes"] = "Dominoes"
        };

        private static JToken Section(UnityCardGame game, string name) =>
            (TryGetPackage(game, out var package) ? package : new JObject())[name];

        private static bool TryGetPackage(UnityCardGame game, out JObject package)
        {
            package = null;
            if (game == null || string.IsNullOrEmpty(game.Name) || game.AutoUpdateUrl?.IsAbsoluteUri != true || !Names.TryGetValue(game.Name, out var key))
                return false;
            if (!Packages.TryGetValue(key, out var catalog))
            {
                var asset = Resources.Load<TextAsset>("DefaultGameContent/" + key);
                if (asset == null)
                    return false;
                try
                {
                    catalog = JObject.Parse(asset.text);
                }
                catch (Exception error)
                {
                    Debug.LogWarning("Built-in game catalog unavailable: " + error.Message);
                    return false;
                }
                Packages[key] = catalog;
            }
            if (game.AutoUpdateUrl?.AbsoluteUri != catalog.Value<string>("url"))
                return false;
            package = catalog;
            return true;
        }

        internal static void ApplyCatalog(UnityCardGame game, JObject authoredDefinition)
        {
            // Explicit metadata (including null) always wins. Only the three shipped
            // author identities receive fallback when an older manifest lacks metadata.
            if (authoredDefinition.Properties().Any(property =>
                string.Equals(property.Name, "localization", StringComparison.OrdinalIgnoreCase)))
                return;
            if (Section(game, "localization") is { } localization)
                game.Localization = LocalizationJson.ReadManifest(localization.ToString()).Value;
        }

        public static bool IsManagedDeck(UnityCardGame game, string path) =>
            !string.IsNullOrEmpty(path) && Path.GetDirectoryName(Path.GetFullPath(path)) ==
            Path.GetFullPath(Path.Combine(game.GameDirectoryPath, "localization", "default-decks"));

        public static string DeckPath(UnityCardGame game, string name, string source = null)
        {
            if (game.Localization?.IsUsable != true || Section(game, "decks")?[name] is not JObject deck ||
                (source != null && source != deck.Value<string>("source")))
                return null;
            if (!game.DeckUrls.Concat(game.GameStartDecks).Any(value => value.Name == name &&
                value.Url?.IsAbsoluteUri == true && value.Url.AbsoluteUri == deck.Value<string>("source")))
                return null;
            var canonical = Path.Combine(game.DecksDirectoryPath, name + ".txt");
            // A valid installation sidecar can prove a bundled/downloaded file. Name
            // or content matches alone can never reclassify a legacy/user deck.
            if (AuthoredDeckFiles.AuthoredName(game, canonical) == name)
                return canonical;
            var managed = Path.Combine(game.GameDirectoryPath, "localization", "default-decks", name + ".txt");
            return AuthoredDeckFiles.AuthoredName(game, managed) == name ? managed : null;
        }

        public static IEnumerable<string> DeckPaths(UnityCardGame game)
        {
            if (game.Localization?.IsUsable != true || Section(game, "decks") is not JObject decks)
                yield break;
            foreach (var deck in decks.Properties())
            {
                var path = DeckPath(game, deck.Name);
                if (path != null)
                    yield return path;
            }
        }

        internal static bool IsPackagedDeck(UnityCardGame game, string path) =>
            Path.GetDirectoryName(Path.GetFullPath(path)) == Path.GetFullPath(game.DecksDirectoryPath) &&
            Path.GetExtension(path) == ".txt" && Section(game, "decks")?[Path.GetFileNameWithoutExtension(path)] is JObject;

        // Present the proven original once; do not change the legacy file or grant it provenance.
        public static IEnumerable<string> DeckChoices(UnityCardGame game, IEnumerable<string> savedPaths)
        {
            var originals = DeckPaths(game).ToArray();
            foreach (var path in savedPaths.Where(path =>
                         !originals.Contains(path) && !DuplicatesOriginal(game, path, originals)))
                yield return path;
            foreach (var path in originals)
                yield return path;
        }

        private static bool DuplicatesOriginal(UnityCardGame game, string path, IEnumerable<string> originals)
        {
            try
            {
                if (!IsPackagedDeck(game, path) || AuthoredDeckFiles.IsUserFile(game, path) ||
                    LocalizationFiles.ExistingPhysicalPath(path, game.GameDirectoryPath) == null)
                    return false;
                var original = originals.FirstOrDefault(value => IsManagedDeck(game, value) &&
                    Path.GetFileName(value) == Path.GetFileName(path));
                if (original == null)
                    return false;
                var packagedText = Section(game, "decks")?[Path.GetFileNameWithoutExtension(path)]?.Value<string>("text");
                if (packagedText == null)
                    return false;
                var packagedBytes = Encoding.UTF8.GetBytes(packagedText);
                return new FileInfo(path).Length == packagedBytes.Length &&
                    File.ReadAllBytes(path).SequenceEqual(packagedBytes) &&
                    File.ReadAllBytes(original).SequenceEqual(packagedBytes);
            }
            catch (Exception error)
            {
                Debug.LogWarning("Default deck comparison unavailable: " + error.Message);
                return false;
            }
        }

        internal static void EnsureDecks(UnityCardGame game)
        {
            if (game.Localization?.IsUsable != true || Section(game, "decks") is not JObject decks)
                return;
            foreach (var deck in decks.Properties())
            {
                var source = deck.Value.Value<string>("source");
                if (!game.DeckUrls.Concat(game.GameStartDecks).Any(value => value.Name == deck.Name && value.Url?.IsAbsoluteUri == true && value.Url.AbsoluteUri == source) ||
                    DeckPath(game, deck.Name, source) != null)
                    continue;
                var path = Path.Combine(game.GameDirectoryPath, "localization", "default-decks", deck.Name + ".txt");
                AuthoredDeckFiles.InstallBundled(game, deck.Name, source,
                    Encoding.UTF8.GetBytes(deck.Value.Value<string>("text")), path);
            }
        }
    }
}
