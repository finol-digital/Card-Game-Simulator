/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using UnityEngine;

namespace Cgs
{
    // Steam Input can become available after the Steam API has started.
    public sealed class DeckInputSession
    {
        private const float RetrySeconds = 5f;
        private readonly Func<bool> _initialize;
        private readonly Action _poll;
        private float _retryAt;

        public bool Initialized { get; private set; }

        public DeckInputSession(Func<bool> initialize, Action poll)
        {
            _initialize = initialize;
            _poll = poll;
        }

        public bool TryPoll(float now)
        {
            if (now < _retryAt)
                return false;

            try
            {
                if (!Initialized)
                {
                    Initialized = _initialize();
                    if (!Initialized)
                        return RetryLater(now, "initialization failed");
                }

                _poll();
                _retryAt = 0f;
                return true;
            }
            catch (Exception exception) when (exception is DllNotFoundException
                                              || exception is EntryPointNotFoundException
                                              || exception is BadImageFormatException)
            {
                return RetryLater(now, exception.Message);
            }
        }

        private bool RetryLater(float now, string reason)
        {
            // Log once per outage, including when a library is permanently unavailable.
            if (_retryAt <= 0f)
                Debug.Log($"[DeckInput] Steam Input {reason}. Retrying in {RetrySeconds} seconds.");
            _retryAt = now + RetrySeconds;
            return false;
        }
    }
}
