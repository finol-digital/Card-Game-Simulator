/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.UI
{
    /// <summary>
    /// Makes the labels of several rows as wide as the widest one in the current language, so that the controls beside
    /// them line up without a large gap.
    /// </summary>
    public class LabelColumn : MonoBehaviour
    {
        [SerializeField] Text[] labels;

        [Tooltip("Longer labels shrink their text to fit")]
        [SerializeField] float maxWidth = 340;

        protected void OnEnable()
        {
            foreach (var label in labels)
                label.RegisterDirtyLayoutCallback(Fit);
            Fit();
        }

        private void Fit()
        {
            var width = Mathf.Min(maxWidth, Mathf.Ceil(labels.Max(label => label.preferredWidth)));
            foreach (var label in labels)
            {
                var layoutElement = label.GetComponent<LayoutElement>();
                layoutElement.minWidth = width;
                layoutElement.preferredWidth = width;
            }
        }

        protected void OnDisable()
        {
            foreach (var label in labels)
                label.UnregisterDirtyLayoutCallback(Fit);
        }
    }
}
