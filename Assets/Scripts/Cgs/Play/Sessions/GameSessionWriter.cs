/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
#if !UNITY_WEBGL || UNITY_EDITOR
using System.Threading.Tasks;
#endif

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// Saves captures of one session in order. Captures are saved in the background where there are threads, and a
    /// capture that is still waiting is replaced by a newer one. Captures must not be changed once they are given to this.
    /// </summary>
    public sealed class GameSessionWriter
    {
        private readonly GameSessionStore _store;

        // Guards what is waiting to be saved
        private readonly object _queueLock = new();

        // Held while saving, so that there is only one save at a time
        private readonly object _saveLock = new();

        private GameSession _waiting;
        private bool _isDraining;
        private long _lastSequence;

        private long _savedSequence;
        private string _savedContent;
        private bool _isPruned;

        private Exception _error;

        /// <param name="store">Where to save.</param>
        /// <param name="lastSequence">The sequence of the save that is being continued, if any.</param>
        public GameSessionWriter(GameSessionStore store, long lastSequence = 0)
        {
            _store = store;
            _lastSequence = lastSequence;
            _savedSequence = lastSequence;
        }

        /// <summary>Why the last save failed, or null if it succeeded.</summary>
        public Exception Error
        {
            get
            {
                lock (_queueLock)
                    return _error;
            }
            private set
            {
                lock (_queueLock)
                    _error = value;
            }
        }

        /// <summary>Saves the capture soon, if it differs from what is saved.</summary>
        public void Submit(GameSession capture)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            Flush(capture);
#else
            lock (_queueLock)
            {
                capture.Sequence = ++_lastSequence;
                _waiting = capture;
                if (_isDraining)
                    return;
                _isDraining = true;
            }

            Task.Run(Drain);
#endif
        }

        /// <summary>Saves the capture before returning, if it differs from what is saved.</summary>
        public void Flush(GameSession capture)
        {
            lock (_queueLock)
            {
                capture.Sequence = ++_lastSequence;
                _waiting = null;
            }

            Save(capture);
        }

        /// <summary>Saves what is waiting, if anything, before returning.</summary>
        public void Flush()
        {
            GameSession waiting;
            lock (_queueLock)
            {
                waiting = _waiting;
                _waiting = null;
            }

            if (waiting != null)
                Save(waiting);
            else
                // Wait for a save that is already in progress
                lock (_saveLock)
                    _ = _savedSequence;
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        private void Drain()
        {
            while (true)
            {
                // Taken and saved as one, so that whoever finds nothing waiting can wait for this lock instead
                lock (_saveLock)
                {
                    GameSession capture;
                    lock (_queueLock)
                    {
                        capture = _waiting;
                        _waiting = null;
                        if (capture == null)
                        {
                            _isDraining = false;
                            return;
                        }
                    }

                    Save(capture);
                }
            }
        }
#endif

        private void Save(GameSession capture)
        {
            lock (_saveLock)
            {
                // A newer capture was saved while this one waited for its turn
                if (capture.Sequence <= _savedSequence)
                    return;

                try
                {
                    var content = ContentOf(capture);
                    if (content != _savedContent)
                    {
                        capture.SavedAt = DateTime.UtcNow;
                        _store.Write(capture);
                        _savedContent = content;
                    }

                    _savedSequence = capture.Sequence;
                    Error = null;
                    if (_isPruned)
                        return;
                    _isPruned = true;
                    _store.Prune();
                }
                catch (Exception e)
                {
                    // The save before this one is still there, and the next capture tries again
                    Error = e;
                }
            }
        }

        // What changes with every save does not count as a change to the table
        private static string ContentOf(GameSession capture)
        {
            var sequence = capture.Sequence;
            capture.Sequence = 0;
            capture.SavedAt = default;
            var content = capture.ToJson();
            capture.Sequence = sequence;
            return content;
        }
    }
}
