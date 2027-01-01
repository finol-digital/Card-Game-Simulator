/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// Where a held card was in a hand, stack, zone or the layers of the table, as it was just before the card was
    /// lifted. So putting held cards back in the reverse order that they were lifted restores them all.
    /// </summary>
    internal sealed class HeldPlace
    {
        public int Index { get; private set; }

        private readonly object _list;

        /// <param name="list">What identifies the hand, stack, zone or table.</param>
        /// <param name="index">The place in it.</param>
        public HeldPlace(object list, int index)
        {
            _list = list;
            Index = index;
        }

        private bool IsInSameListAs(HeldPlace other) => other != null && Equals(_list, other._list);

        /// <summary>Updates the places of the cards that are still held when another one lands.</summary>
        /// <param name="held">The places of the cards that are still held, in the order that they were lifted.</param>
        /// <param name="liftedBefore">How many of them were lifted before the one that landed.</param>
        /// <param name="origin">Where the card that landed was lifted from.</param>
        /// <param name="destination">Where it is now, if that is somewhere that cards can be put back to.</param>
        public static void Land(IReadOnlyList<HeldPlace> held, int liftedBefore, HeldPlace origin,
            HeldPlace destination)
        {
            var placesAfter = CloseGap(held, liftedBefore, origin);
            if (destination == null)
                return;
            // Follows the landed card back through what was lifted
            var index = destination.Index;
            for (var i = held.Count - 1; i >= 0; i--)
            {
                var place = held[i];
                if (!destination.IsInSameListAs(place))
                    continue;
                if (index < place.Index || index == place.Index && placesAfter.Contains(place))
                    place.Index++;
                else
                    index++;
            }
        }

        // The cards that were lifted before the one that landed were counted with it still in place
        // Returns the places that came after it
        private static HashSet<HeldPlace> CloseGap(IReadOnlyList<HeldPlace> held, int liftedBefore, HeldPlace origin)
        {
            var placesAfter = new HashSet<HeldPlace>();
            if (origin == null)
                return placesAfter;

            var index = origin.Index;
            for (var i = liftedBefore - 1; i >= 0; i--)
            {
                var place = held[i];
                if (!origin.IsInSameListAs(place))
                    continue;
                if (index < place.Index)
                {
                    place.Index--;
                    placesAfter.Add(place);
                }
                else
                    index++;
            }

            index = origin.Index;
            for (var i = liftedBefore; i < held.Count; i++)
            {
                var place = held[i];
                if (!origin.IsInSameListAs(place))
                    continue;
                if (place.Index < index)
                    index--;
                else
                    placesAfter.Add(place);
            }

            return placesAfter;
        }
    }
}
