/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Cgs.Play
{
    public sealed class MoveDestinationClick : MonoBehaviour, IPointerClickHandler
    {
        private MoveMenu _menu;
        private Toggle _toggle;

        public void Initialize(MoveMenu menu, Toggle toggle)
        {
            _menu = menu;
            _toggle = toggle;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && eventData.clickCount == 2 &&
                _toggle.isOn && _toggle.IsInteractable())
                _menu.ConfirmDestination();
        }
    }
}
