/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.Linq;
using Cgs.Localization;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Menu
{
    public class Dialog : Modal
    {
        [SerializeField] GameObject copyButton;
        [SerializeField] GameObject shareButton;
        [SerializeField] Text messageText;
        [SerializeField] Button noButton;
        [SerializeField] Button yesButton;
        // Optional third answer that also remembers yes; shown only for messages that offer it
        [SerializeField] GameObject alwaysButton;
        private bool _ignoreClose;
        private string _shareText;
        private int _messageVersion;
        private bool _canCopy;
        private LocalizedMessageBinding _localizedMessage;
        private UiMessage _displayedMessage;
        private UiMessage _feedbackMessage;
        private LocalizedMessageBinding _localizedFeedback;
        private string _feedback;
        private Action _onClosed;

        protected struct Message : IEquatable<Message>
        {
            public string Text;
            public UiMessage Localized;
            public UnityAction NoAction;
            public UnityAction YesAction;
            public UnityAction AlwaysAction;
            public Action Closed { get; set; }
            public bool Unskippable;
            public bool CanCopy { get; set; }

            public bool Equals(Message other)
            {
                return string.Equals(Text, other.Text, StringComparison.Ordinal) && CanCopy == other.CanCopy
                    && ReferenceEquals(Localized, other.Localized);
            }

            public override bool Equals(object obj)
            {
                return obj is Message other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(Text, CanCopy, Localized);
            }
        }

        protected Queue<Message> MessageQueue { get; } = new();

        private bool _isNewMessage;

        private InputAction _submitAction;
        private InputAction _noAction;
        private InputAction _alwaysAction;
        private InputAction _copyShareAction;
        private InputAction _cancelAction;

        protected override void Start()
        {
            base.Start();

            UpdateCopyShareButtons();

            _submitAction = InputSystem.actions.FindAction(Tags.PlayerSubmit);
            _noAction = InputSystem.actions.FindAction(Tags.SubMenuNo);
            _alwaysAction = InputSystem.actions.FindAction(Tags.SubMenuAlways);
            _copyShareAction = InputSystem.actions.FindAction(Tags.SubMenuCopyShare);
            _cancelAction = InputSystem.actions.FindAction(Tags.PlayerCancel);
        }

        // Popup needs to update last to consume the input over what it covers
        // Preserve the dialog's own input loop in place of Modal's focus bookkeeping.
        protected override void LateUpdate()
        {
            if (_isNewMessage)
            {
                _isNewMessage = false;
                return;
            }

            if (MoveAction != null && MoveAction.WasPressedThisFrame()
                                   && EventSystem.current.currentSelectedGameObject == null
                                   && yesButton.gameObject.activeInHierarchy)
            {
                EventSystem.current.SetSelectedGameObject(yesButton.gameObject);
            }

            if (_submitAction != null && _submitAction.WasPressedThisFrame())
            {
                if (yesButton.gameObject.activeInHierarchy)
                    yesButton.onClick?.Invoke();
                else
                    OkClose();
            }
            else if (_noAction != null && _noAction.WasPressedThisFrame() && noButton.gameObject.activeInHierarchy)
                noButton.onClick?.Invoke();
            else if (_alwaysAction != null && _alwaysAction.WasPressedThisFrame() && IsAlwaysButtonVisible)
                AlwaysButton.onClick?.Invoke();
            else if (_copyShareAction != null && _copyShareAction.WasPressedThisFrame())
                CopyShare();
            else if (_cancelAction != null && _cancelAction.WasPressedThisFrame())
                OkClose();
        }

        /// <summary>True while a message is displayed.</summary>
        public bool IsShowing => gameObject.activeSelf;

        /// <summary>Localization key of the displayed message, if it has one.</summary>
        public string CurrentMessageKey => IsShowing ? _displayedMessage?.Key : null;

        /// <summary>Presses the displayed message's yes/OK button, as a player would.</summary>
        public void ChooseYes()
        {
            if (IsShowing && yesButton.gameObject.activeInHierarchy)
                yesButton.onClick?.Invoke();
        }

        /// <summary>Presses the displayed message's always button, as a player would, if it offers one.</summary>
        public void ChooseAlways()
        {
            if (IsShowing && IsAlwaysButtonVisible)
                AlwaysButton.onClick?.Invoke();
        }

        private bool IsAlwaysButtonVisible => alwaysButton != null && alwaysButton.activeInHierarchy;
        private Button AlwaysButton => alwaysButton.GetComponentInChildren<Button>(true);

        /// <summary>Presses the displayed message's no button, or closes a message that has none.</summary>
        public void ChooseNo()
        {
            if (!IsShowing)
                return;
            if (noButton.gameObject.activeInHierarchy)
                noButton.onClick?.Invoke();
            else
                OkClose();
        }

        public void Show(string text, bool unskippable = false)
        {
            Prompt(text, null, unskippable);
        }

        public void Show(UiMessage text, bool unskippable = false) => Prompt(text, null, unskippable);

        public void ShowStatus(UiMessage text)
        {
            if (this)
                ShowMessage(new Message { Text = text.English, Localized = text });
        }

        public void ShowStatus(string text)
        {
            // Native sharing may finish after this dialog has been destroyed.
            if (this)
                ShowMessage(new Message { Text = text });
        }

        public void ShowSharingStatus(string feedback)
        {
            if (!this)
                return;
            var message = SharingMessages.FromFeedback(feedback);
            if (message == null)
                ShowStatus(feedback);
            else
                ShowStatus(message);
        }

        public void Prompt(string text, UnityAction yesAction, bool unskippable = false)
        {
            Ask(text, null, yesAction, unskippable);
        }

        public void Prompt(UiMessage text, UnityAction yesAction, bool unskippable = false)
            => Ask(text, null, yesAction, unskippable);

        public void Ask(string text, UnityAction noAction, UnityAction yesAction, bool unskippable = false)
        {
            var message = new Message()
                { Text = text, NoAction = noAction, YesAction = yesAction, Unskippable = unskippable, CanCopy = true };
            ShowMessage(message);
        }

        public void Ask(UiMessage text, UnityAction noAction, UnityAction yesAction, bool unskippable = false,
            Action closed = null)
            => ShowMessage(new Message { Text = text.English, Localized = text, NoAction = noAction,
                YesAction = yesAction, Unskippable = unskippable, CanCopy = true, Closed = closed });

        /// <summary>
        /// Asks a yes/no question that also offers to always answer yes, as <paramref name="alwaysAction"/> remembers.
        /// </summary>
        public void Ask(UiMessage text, UnityAction noAction, UnityAction yesAction, UnityAction alwaysAction,
            Action closed = null)
            => ShowMessage(new Message { Text = text.English, Localized = text, NoAction = noAction,
                YesAction = yesAction, AlwaysAction = alwaysAction, CanCopy = true, Closed = closed });

        private void ShowMessage(Message message)
        {
            if (gameObject.activeSelf)
            {
                if (!MessageQueue.Contains(message))
                    MessageQueue.Enqueue(message);
                return;
            }

            gameObject.SetActive(true);
            if (EventSystem.current != null && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(gameObject);
            transform.SetAsLastSibling();
            foreach (var canvasScaler in GetComponentsInChildren<CanvasScaler>())
                canvasScaler.referenceResolution = ResolutionManager.Resolution;

            DisplayMessage(message);
        }

        private void DisplayMessage(Message message)
        {
            _onClosed = message.Closed;
            _messageVersion++;
            _localizedFeedback?.Dispose();
            _localizedFeedback = null;
            _feedbackMessage = null;
            _feedback = null;
            _canCopy = message.CanCopy;
            UpdateCopyShareButtons();
            _shareText = message.Text ?? string.Empty;
            LocalizedUiText.SetLiteral(messageText, _shareText);
            _displayedMessage = message.Localized;
            BindMessage();
            noButton.gameObject.SetActive(message.YesAction != null);

            yesButton.onClick.RemoveAllListeners();
            if (message.YesAction != null)
                yesButton.onClick.AddListener(message.YesAction);
            yesButton.onClick.AddListener(OkClose);

            noButton.onClick.RemoveAllListeners();
            if (message.NoAction != null)
                noButton.onClick.AddListener(message.NoAction);
            noButton.onClick.AddListener(OkClose);

            if (alwaysButton != null)
            {
                alwaysButton.SetActive(message.YesAction != null && message.AlwaysAction != null);
                var always = AlwaysButton;
                always.onClick.RemoveAllListeners();
                if (message.AlwaysAction != null)
                    always.onClick.AddListener(message.AlwaysAction);
                always.onClick.AddListener(OkClose);
            }

            _ignoreClose = message.Unskippable;

            _isNewMessage = true;
        }

        /// <summary>Closes the message with this key, or forgets it if it waits for others to be closed.</summary>
        public void Dismiss(string key)
        {
            var waiting = MessageQueue.Where(message => message.Localized?.Key != key).ToList();
            MessageQueue.Clear();
            foreach (var message in waiting)
                MessageQueue.Enqueue(message);
            if (CurrentMessageKey == key)
                OkClose();
        }

        protected void OnEnable()
        {
            BindMessage();
            BindFeedback();
        }

        private void BindMessage()
        {
            _localizedMessage?.Dispose();
            _localizedMessage = _displayedMessage == null ? null : new LocalizedMessageBinding(_displayedMessage, value =>
            {
                _shareText = value;
                RenderMessage();
            });
        }

        private void RenderMessage()
            => messageText.text = string.IsNullOrEmpty(_feedback) ? _shareText : _feedback + "\n\n" + _shareText;

        private void BindFeedback()
        {
            _localizedFeedback?.Dispose();
            _localizedFeedback = _feedbackMessage == null ? null : new LocalizedMessageBinding(_feedbackMessage, value =>
            {
                _feedback = value;
                RenderMessage();
            });
        }

        [UsedImplicitly]
        public void CopyShare()
        {
            if (!_canCopy)
                return;

            var messageVersion = _messageVersion;
            TextSharing.CopyOrShare(_shareText, feedback =>
            {
                if (this && gameObject.activeInHierarchy && messageVersion == _messageVersion)
                {
                    _feedback = feedback;
                    _feedbackMessage = SharingMessages.FromFeedback(feedback);
                    BindFeedback();
                    RenderMessage();
                }
            });
        }

        private void UpdateCopyShareButtons()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            copyButton.SetActive(false);
            shareButton.SetActive(_canCopy);
#else
            copyButton.SetActive(_canCopy);
            shareButton.SetActive(false);
#endif
        }

        protected void OnDisable()
        {
            _localizedMessage?.Dispose();
            _localizedMessage = null;
            _localizedFeedback?.Dispose();
            _localizedFeedback = null;
        }

        [UsedImplicitly]
        public void IgnoreableClose()
        {
            if (_ignoreClose)
            {
                Debug.Log("IgnoreableClose");
                return;
            }

            OkClose();
        }

        [UsedImplicitly]
        public void OkClose()
        {
            // Release resources owned by a prompt even when Escape or the backdrop dismisses it.
            var onClosed = _onClosed;
            _onClosed = null;
            onClosed?.Invoke();

            if (EventSystem.current != null && !EventSystem.current.alreadySelecting &&
                EventSystem.current.currentSelectedGameObject == gameObject)
                EventSystem.current.SetSelectedGameObject(null);

            if (MessageQueue.Count > 0)
                DisplayMessage(MessageQueue.Dequeue());
            else
                gameObject.SetActive(false);
        }
    }
}
