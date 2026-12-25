/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.CardGameView.Multiplayer
{
    /// <summary>
    /// Slides the cards in a row or column to their places instead of moving them there at once. Layouts run in the
    /// order of the components, so this has to come after the layout group, which decides the places.
    /// </summary>
    public sealed class CardRowSlide : MonoBehaviour, ILayoutGroup
    {
        private const float Duration = 0.15f;
        private const float MinDistance = 0.5f;

        private sealed class Slot
        {
            // All positions are from the pivot of the row, which stays where it is as the row grows and shrinks.
            // Layouts handle each axis on its own, and a new card starts at its place on both.
            public readonly bool[] IsPlaced = new bool[2];
            public Vector3 Place = Vector3.zero;
            public Vector3 Start = Vector3.zero;
            public Vector3 Shown = Vector3.zero;
            public Vector2 Progress = Vector2.one;
        }

        private readonly Dictionary<Transform, Slot> _slots = new();
        private bool _isSliding;

        /// <summary>Finds where the layout puts the child, even if the child is still sliding there.</summary>
        public bool TryGetPlace(Transform child, out Vector3 worldPosition)
        {
            worldPosition = _slots.TryGetValue(child, out var slot)
                ? transform.TransformPoint(slot.Place)
                : Vector3.zero;
            return slot != null;
        }

        public void SetLayoutHorizontal()
        {
            foreach (var child in _slots.Keys.Where(child => child == null || child.parent != transform).ToList())
                _slots.Remove(child);
            Arrange(0);
        }

        public void SetLayoutVertical()
        {
            Arrange(1);
        }

        private void Arrange(int axis)
        {
            for (var i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i);
                if (!child.gameObject.activeSelf ||
                    child.TryGetComponent<LayoutElement>(out var layoutElement) && layoutElement.ignoreLayout)
                {
                    _slots.Remove(child);
                    continue;
                }

                if (!_slots.TryGetValue(child, out var slot))
                    _slots[child] = slot = new Slot();
                var position = child.localPosition;
                if (slot.IsPlaced[axis] && !IsHeld(child))
                {
                    if (Mathf.Abs(position[axis] - slot.Place[axis]) > MinDistance)
                    {
                        slot.Start[axis] = slot.Shown[axis];
                        slot.Progress[axis] = 0;
                    }
                }
                else
                    slot.Progress[axis] = 1;

                slot.IsPlaced[axis] = true;
                slot.Place[axis] = position[axis];
                if (slot.Progress[axis] >= 1)
                {
                    slot.Shown[axis] = position[axis];
                    continue;
                }

                _isSliding = true;
                position[axis] = slot.Shown[axis];
                child.localPosition = position;
            }
        }

        // The player moves a held card, not the row
        private static bool IsHeld(Transform child) =>
            child.TryGetComponent<CgsNetPlayable>(out var playable) && playable.PointerPositions.Count > 0;

        private void LateUpdate()
        {
            if (!_isSliding)
                return;

            _isSliding = false;
            foreach (var (child, slot) in _slots)
            {
                if (child == null || child.parent != transform || slot.Progress is { x: >= 1, y: >= 1 })
                    continue;

                var position = child.localPosition;
                for (var axis = 0; axis < 2; axis++)
                {
                    if (slot.Progress[axis] >= 1)
                        continue;
                    slot.Progress[axis] = Mathf.Min(1, slot.Progress[axis] + Time.deltaTime / Duration);
                    var remaining = 1 - slot.Progress[axis];
                    slot.Shown[axis] = Mathf.Lerp(slot.Start[axis], slot.Place[axis], 1 - remaining * remaining);
                    position[axis] = slot.Shown[axis];
                    _isSliding |= slot.Progress[axis] < 1;
                }

                child.localPosition = position;
            }
        }

        // Cards are laid out again from scratch once this row shows again
        private void OnDisable()
        {
            _slots.Clear();
            _isSliding = false;
        }
    }
}
