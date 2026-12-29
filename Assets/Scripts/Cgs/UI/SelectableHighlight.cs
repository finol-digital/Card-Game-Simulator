/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Cgs.UI
{
    [RequireComponent(typeof(Image))]
    [NoAutoStaticsCleanup]
    public class SelectableHighlight : MonoBehaviour, ISelectHandler, IDeselectHandler
    {
        public static int IsSelectedPropertyId => _isSelectedPropertyId ??= Shader.PropertyToID("_IsSelected");
        private static int? _isSelectedPropertyId;

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _isSelectedPropertyId = null;
        }

        private Image _image;
        private Outline _outline;

        private Material _material;

        protected void Awake()
        {
            _image = GetComponent<Image>();
            _outline = GetComponent<Outline>();
            if (_image == null)
                return;

            // Use an instance from the start, since selection can come before Start, and changing the shared
            // material would change the material asset itself
            var shader = Shader.Find("Shader Graphs/SelectableShader");
            _material = shader != null ? new Material(shader) : new Material(_image.material);
            _material.hideFlags = HideFlags.DontSave;
            _image.material = _material;
        }

        protected void OnDestroy()
        {
            if (_material != null)
                Destroy(_material);
        }

        public void OnSelect(BaseEventData eventData)
        {
            if (_image == null)
                return;

            _image.material.SetFloat(IsSelectedPropertyId, 1);
            _image.SetMaterialDirty();
            if (_outline != null)
                _outline.enabled = true;
        }

        public void OnDeselect(BaseEventData eventData)
        {
            if (_image == null)
                return;

            _image.material.SetFloat(IsSelectedPropertyId, 0);
            _image.SetMaterialDirty();
            if (_outline != null)
                _outline.enabled = false;
        }
    }
}
