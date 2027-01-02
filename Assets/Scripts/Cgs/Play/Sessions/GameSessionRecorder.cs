/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using Cgs.Localization;
using Cgs.Play.Multiplayer;
using JetBrains.Annotations;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// Keeps the table saved while this player plays alone or hosts. It compares the whole table every few seconds
    /// instead of being told of changes, so that nothing that changes the table can forget to have it saved.
    /// </summary>
    // After everything else has changed the table in this frame
    [DefaultExecutionOrder(32000)]
    [NoAutoStaticsCleanup]
    public sealed class GameSessionRecorder : MonoBehaviour
    {
        public const string SaveErrorMessage = "Recent changes to this table could not be saved: ";

        internal const float SecondsPerCheck = 2;

        /// <summary>Whether tables always start new and are not saved, as for benchmarks and demo recordings.</summary>
        public static bool IsDisabled { get; set; }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            IsDisabled = false;
        }

        /// <summary>Lets guests recognize this table, even before anything is saved.</summary>
        public string TableId { get; private set; } = string.Empty;

        public string SessionId { get; private set; }

        public bool IsRecording { get; private set; }

        private PlayController _table;
        private GameSessionWriter _writer;
        private string _gameId;
        private string _originalId;
        private bool _hasContent;
        private bool _wasHosted;
        private bool _isErrorShown;
        private float _nextCheckTime;
        // Or what was loaded, until the first capture
        private GameSession _lastCapture;

        private void Awake()
        {
            _table = GetComponent<PlayController>();
        }

        /// <summary>Starts a session of its own, which is saved once there is something to come back to.</summary>
        /// <param name="tableId">The table that this follows from, if any, so that its players are still recognized.</param>
        public void BeginNew(string tableId = null)
        {
            Begin(Guid.NewGuid().ToString("N"), string.IsNullOrEmpty(tableId) ? Guid.NewGuid().ToString("N") : tableId, 0);
        }

        /// <summary>Goes on without what the game no longer has, in a new session that leaves the original as it is.</summary>
        public void ContinueIncomplete(GameSession original)
        {
            BeginNew(original.TableId);
            _originalId = original.Id;
            _lastCapture = original;
        }

        /// <summary>Goes on with a session that was loaded.</summary>
        public void Continue(GameSession session)
        {
            Begin(session.Id, session.TableId, session.Sequence);
            _originalId = session.OriginalId;
            _hasContent = true;
            _lastCapture = session;
        }

        private void Begin(string sessionId, string tableId, long sequence)
        {
            Close();
            SessionId = sessionId;
            TableId = tableId ?? string.Empty;
            _originalId = null;
            if (IsDisabled)
                return;

            _gameId = CardGameManager.Current.Id;
            _writer = new GameSessionWriter(new GameSessionStore(CardGameManager.Current.SessionsDirectoryPath), sequence);
            _hasContent = false;
            _wasHosted = false;
            _isErrorShown = false;
            _lastCapture = null;
            _nextCheckTime = Time.unscaledTime + SecondsPerCheck;
            IsRecording = true;
        }

        private void LateUpdate()
        {
            if (!IsStillSameTable())
            {
                // What was on the table is already gone, so only finish what was captured before
                Stop();
                return;
            }

            if (Time.unscaledTime < _nextCheckTime || !GameSessionCapture.IsPossible(_table))
                return;
            _nextCheckTime = Time.unscaledTime + SecondsPerCheck;
            if (TryCapture(out var capture))
                _writer.Submit(capture);
            ReportError();
        }

        // Joining another table, the end of hosting, or another game replaces this table
        private bool IsStillSameTable()
        {
            if (!IsRecording)
                return false;
            var netManager = CgsNetManager.Instance;
            if (netManager == null || CardGameManager.Current.Id != _gameId)
                return false;
            if (netManager.IsListening && netManager.IsServer)
                _wasHosted = true;
            else if (_wasHosted || netManager.IsListening)
                return false;
            return true;
        }

        private bool TryCapture(out GameSession capture)
        {
            capture = GameSessionCapture.Capture(_table);
            if (!_hasContent && capture.IsEmpty)
                return false;
            _hasContent = true;
            capture.Id = SessionId;
            capture.TableId = TableId;
            capture.OriginalId = _originalId;
            _lastCapture = capture;
            return true;
        }

        private void ReportError()
        {
            var error = _writer?.Error;
            if (error == null || _isErrorShown || CardGameManager.Instance == null)
                return;
            _isErrorShown = true;
            // A plain log, because development builds show warnings and errors as another dialog
            Debug.Log(SaveErrorMessage + error);
            CardGameManager.Instance.Messenger.Show(UiMessage.With("play.session.save.error",
                SaveErrorMessage + error.Message, ("detail", error.Message)));
        }

        /// <summary>Saves the table before returning. If a card is being moved, the last complete table stays saved.</summary>
        public void Flush()
        {
            Flush(false);
        }

        private void Flush(bool isShuttingDown)
        {
            if (!IsStillSameTable())
                return;
            if (GameSessionCapture.IsPossible(_table, isShuttingDown) && TryCapture(out var capture))
                _writer.Flush(capture);
            else
                _writer.Flush();
        }

        /// <summary>Saves the table, and then no longer, before the table goes away.</summary>
        /// <param name="isShuttingDown">Whether the network is already stopping, but the table is still whole.</param>
        /// <returns>The table as it was last saved or loaded, if it was.</returns>
        public GameSession Close(bool isShuttingDown = false)
        {
            if (!IsRecording)
                return null;
            Flush(isShuttingDown);
            Stop();
            return _lastCapture;
        }

        private void Stop()
        {
            if (!IsRecording)
                return;
            IsRecording = false;
            _writer.Flush();
            ReportError();
            _writer = null;
        }

        private void OnApplicationPause(bool isPaused)
        {
            // The system can end the app in the background without telling it
            if (isPaused)
                Flush();
        }

#if UNITY_ANDROID || UNITY_IOS || UNITY_WEBGL || UNITY_EDITOR
        internal void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
                Flush();
        }
#endif

        private void OnApplicationQuit()
        {
            Close();
        }
    }
}
