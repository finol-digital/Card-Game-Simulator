/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.CardGameView.Multiplayer;
using Cgs.Demo;
using Cgs.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;

namespace Tests.EditMode
{
    public class DemoBuildTests
    {
        [Test]
        public void ShuffleSeedRepeatsAndRestoresThePreviousSequence()
        {
            int[] Shuffle()
            {
                var cards = new[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                cards.Shuffle();
                return cards;
            }

            int[] first;
            int[] second;
            using (DemoBootstrap.UseShuffleSeed(42))
            {
                first = Shuffle();
                second = Shuffle();
            }

            using (DemoBootstrap.UseShuffleSeed(42))
            {
                CollectionAssert.AreEqual(first, Shuffle());
                using (DemoBootstrap.UseShuffleSeed(17))
                    Shuffle();
                CollectionAssert.AreEqual(second, Shuffle());
            }
        }

        [TestCase(BuildTarget.StandaloneLinux64)]
        [TestCase(BuildTarget.StandaloneOSX)]
        [TestCase(BuildTarget.StandaloneWindows64)]
        public void OnlyExplicitDesktopDemoBuildsGetTheDefine(BuildTarget target)
        {
            Assert.IsEmpty(BuildCgs.PlayerDefines(target, false));
            CollectionAssert.AreEqual(new[] { "CGS_DEMO" }, BuildCgs.PlayerDefines(target, true));
        }

        [Test]
        public void RejectsWebDemo()
        {
            Assert.Throws<BuildFailedException>(() => BuildCgs.PlayerDefines(BuildTarget.WebGL, true));
        }

        [Test]
        public void RejectsPersistentDemoDefine()
        {
            BuildCgs.CheckReleaseDefines(new[] { "CGS_SINGLEGAME" });
            Assert.Throws<BuildFailedException>(() =>
                BuildCgs.CheckReleaseDefines(new[] { "OTHER", "CGS_DEMO" }));
        }
    }
}
