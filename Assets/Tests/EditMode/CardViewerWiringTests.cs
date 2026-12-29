/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Linq;
using Cgs.CardGameView.Viewer;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Tests.EditMode
{
    public class CardViewerWiringTests
    {
        [TestCase("Assets/Scenes/CardsExplorer.unity")]
        [TestCase("Assets/Scenes/DeckEditor.unity")]
        public void DockedBarIsWiredToTheViewerInItsScene(string scenePath)
        {
            var scene = EditorSceneManager.OpenPreviewScene(scenePath);
            try
            {
                var roots = scene.GetRootGameObjects();
                var viewer = roots.SelectMany(root => root.GetComponentsInChildren<CardViewer>(true)).Single();
                var bar = roots.SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .Single(child => child.name == "Docked");

                AssertArrow(bar, viewer, "Previous Card Button", nameof(CardViewer.SelectPreviousCard));
                AssertArrow(bar, viewer, "Next Card Button", nameof(CardViewer.SelectNextCard));

                var serializedViewer = new SerializedObject(viewer);
                var list = (Text)serializedViewer.FindProperty("propertyListText").objectReferenceValue;
                Assert.That(list, Is.Not.Null);
                Assert.That(list.transform.IsChildOf(bar), Is.True);
                Assert.That(list.GetComponentInParent<ScrollRect>(true), Is.Not.Null);
                foreach (var field in new[] { "nameTexts", "uniqueIdTexts", "cardImages" })
                    Assert.That(Elements(serializedViewer.FindProperty(field)), Has.All.Not.Null, field);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        private static void AssertArrow(Transform bar, CardViewer viewer, string buttonName, string methodName)
        {
            var onClick = bar.GetComponentsInChildren<Button>(true).Single(button => button.name == buttonName).onClick;
            Assert.That(onClick.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(onClick.GetPersistentTarget(0), Is.SameAs(viewer));
            Assert.That(onClick.GetPersistentMethodName(0), Is.EqualTo(methodName));
        }

        private static Object[] Elements(SerializedProperty list) =>
            Enumerable.Range(0, list.arraySize)
                .Select(index => list.GetArrayElementAtIndex(index).objectReferenceValue).ToArray();
    }
}
