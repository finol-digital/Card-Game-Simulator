/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using Cgs.Localization;
using Cgs.Menu;
using Cgs.UI;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Play.Sessions
{
    /// <summary>Lists the saved sessions of the selected game, so that the player can choose one to host.</summary>
    [RequireComponent(typeof(Modal))]
    public class SessionLoadMenu : SelectionPanel
    {
        [SerializeField] Button hostButton;

        private Modal Menu => _menu ??= gameObject.GetOrAddComponent<Modal>();

        private Modal _menu;

        private readonly Dictionary<string, GameSession> _sessions = new();

        private string _selectedId = string.Empty;
        private Action<GameSession> _onChosen;

        private InputAction _moveAction;
        private InputAction _pageAction;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.SubMenuHost).performed += InputHost;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputHost;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        protected void Start()
        {
            _moveAction = InputSystem.actions.FindAction(Tags.PlayerMove);
            _pageAction = InputSystem.actions.FindAction(Tags.PlayerPage);
        }

        // Poll for Vector2 inputs
        protected void Update()
        {
            if (Menu.IsBlocked)
                return;

            var pageVertical = _pageAction?.ReadValue<Vector2>().y ?? 0;
            if (Mathf.Abs(pageVertical) > 0)
                ScrollRect.verticalNormalizedPosition =
                    Mathf.Clamp01(ScrollRect.verticalNormalizedPosition + pageVertical * Time.deltaTime);

            if (!(_moveAction?.WasPressedThisFrame() ?? false))
                return;
            switch (_moveAction.ReadValue<Vector2>().y)
            {
                case > 0:
                    SelectPrevious();
                    break;
                case < 0:
                    SelectNext();
                    break;
            }
        }

        /// <param name="sessions">The sessions to list, in this order.</param>
        /// <param name="onChosen">Called after this menu closes with a choice.</param>
        public void Show(IReadOnlyList<GameSession> sessions, Action<GameSession> onChosen)
        {
            Menu.Show();
            _onChosen = onChosen;
            _sessions.Clear();
            foreach (var session in sessions)
                _sessions[session.Id] = session;
            // The last session is the one that players usually want
            _selectedId = sessions.FirstOrDefault()?.Id ?? string.Empty;
            Rebuild(_sessions, SelectSession, _selectedId, bindLabel: (label, _, session) =>
                LocalizedUiText.SetLiteral(label,
                    SessionMessages.SavedAt(session) + "\n" + SessionMessages.PlayerNames(session)));
            hostButton.interactable = _selectedId.Length > 0;
        }

        [UsedImplicitly]
        public void SelectSession(Toggle toggle, string sessionId)
        {
            if (toggle.isOn)
            {
                _selectedId = sessionId;
                hostButton.interactable = true;
            }
            // As in the other lists, choosing the selected one again confirms it
            else if (!toggle.group.AnyTogglesOn() && sessionId == _selectedId)
                Host();
        }

        private void InputHost(InputAction.CallbackContext callbackContext)
        {
            if (!Menu.IsBlocked && hostButton.interactable)
                Host();
        }

        [UsedImplicitly]
        public void Host()
        {
            if (!_sessions.TryGetValue(_selectedId, out var session))
                return;
            Hide();
            _onChosen?.Invoke(session);
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (!Menu.IsBlocked)
                Hide();
        }

        [UsedImplicitly]
        public void Hide()
        {
            Menu.Hide();
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.SubMenuHost).performed -= InputHost;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputHost;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
