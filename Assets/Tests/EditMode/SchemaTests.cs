/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityExtensionMethods;

namespace Tests.EditMode
{
    public class SchemaTests
    {
        [Test]
        public void ValidatedGames()
        {
            var streamingAssetsPath = Path.Combine(Application.dataPath, "StreamingAssets");
            foreach (var directory in Directory.EnumerateDirectories(streamingAssetsPath))
            {
                var fileName = Path.GetFileName(directory);
                var separator = fileName.IndexOf('@');
                var hasGameDefinition = File.Exists(Path.Combine(directory, "cgs.json"));
                // StreamingAssets also contains non-game data such as Steam Input layouts.
                if (separator < 0 && !hasGameDefinition)
                    continue;

                Assert.IsTrue(hasGameDefinition, $"Missing cgs.json in {fileName}");
                Assert.Greater(separator, 0, $"Expected a bundled game ID in {fileName}");
                var name = fileName[..separator];
                if ("Standard Playing Cards".Equals(name))
                    name = "Standard";

                var streamingDirectoryInfo = new DirectoryInfo(directory);
                var docsDirectoryInfo = new DirectoryInfo(
                    Application.dataPath.Remove(Application.dataPath.Length - 6, 6)
                    + $"docs/games/{name}");

                var streamingFiles =
                    streamingDirectoryInfo.GetFiles("*.*", SearchOption.AllDirectories)
                        .Where(file =>
                            !file.Name.EndsWith(UnityFileMethods.MetaExtension) &&
                            !file.Name.Contains("Standard Playing Cards.json"));
                IEnumerable<FileInfo> docsFiles = docsDirectoryInfo.GetFiles("*.*", SearchOption.AllDirectories);

                // A custom file comparer defined below
                var fileCompare = new FileCompare();
                var missingFiles =
                    (from file in streamingFiles select file).Except(docsFiles, fileCompare);
                Assert.IsEmpty(missingFiles);
            }
        }

        private class FileCompare : IEqualityComparer<FileInfo>
        {
            public bool Equals(FileInfo f1, FileInfo f2)
            {
                return f1 != null && f2 != null && f1.Name == f2.Name && f1.Length == f2.Length;
            }

            public int GetHashCode(FileInfo fi)
            {
                var s = $"{fi.Name}{fi.Length}";
                return s.GetHashCode();
            }
        }
    }
}
