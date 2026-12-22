/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;

namespace Cgs
{
    // A null result means Steam has not finished loading the layout yet.
    public sealed class DeckLayoutMigration
    {
        private readonly Func<bool?> _hasBindings;
        private ulong _controller;
        private float _nextCheck;
        private bool _unbound;
        private bool _finished;

        public DeckLayoutMigration(Func<bool?> hasBindings) => _hasBindings = hasBindings;

        public bool ShouldOffer(ulong controller, float now)
        {
            if (_finished)
                return false;
            if (_controller != controller)
            {
                _controller = controller;
                _unbound = false;
                _nextCheck = now + 5f;
            }
            if (controller == 0 || now < _nextCheck)
                return false;

            // Require two separate unbound samples to avoid prompting during a configuration change.
            _nextCheck = now + 2f;
            var bound = _hasBindings();
            var offer = bound == false && _unbound;
            _unbound = bound == false;
            _finished = bound == true || offer;
            return offer;
        }
    }
}
