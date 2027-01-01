/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
using PlayerPrefs = UnityExtensionMethods.PreviewProfile;
#endif
using Cgs.Localization;
using System;
using System.Linq;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Play.Multiplayer;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Play
{
    public class Scoreboard : MonoBehaviour
    {
        public const string Offline = "Offline";
        public const string RoomIdIpCopiedMessage = "The Room Id/IP has been copied to the clipboard.";
        public const string RoomIdIpErrorMessage = "Error failed to copy the Room Id/IP to the clipboard!: ";

        public const string DefaultPlayerName = "Unnamed Player";
        public const string PlayerNamePlayerPrefs = "PlayerName";

        /// <summary>The name that this player is shown with, or the default if they have not chosen one.</summary>
        public static string SavedPlayerName
        {
            get
            {
                var playerName = PlayerPrefs.GetString(PlayerNamePlayerPrefs, DefaultPlayerName);
                return string.IsNullOrWhiteSpace(playerName) ? DefaultPlayerName : playerName;
            }
            set => PlayerPrefs.SetString(PlayerNamePlayerPrefs, value);
        }

        [SerializeField] Transform scoreboardPanel;

        [SerializeField] Text roomNameText;
        [SerializeField] Text roomIdIpText;

        [SerializeField] InputField nameInputField;

        [SerializeField] InputField pointsInputField;

        [SerializeField] RectTransform scoreContent;

        [SerializeField] ScoreTemplate scoreTemplate;

        public InputField NameInputField => nameInputField;

        public InputField PointsInputField => pointsInputField;

        private bool? _labelsOnline;
        private string _roomName;
        private string _roomId;

        private static bool IsOnline => CgsNetManager.Instance != null && CgsNetManager.Instance.IsOnline;

        private bool IsPointsOutOfSync => IsOnline && CgsNetManager.Instance.LocalPlayer != null &&
                                          CgsNetManager.Instance.LocalPlayer.Points != Points;

        internal bool IsBlocked => CardViewer.IsShown || CardViewer.WasShown ||
                                  CardViewer.IsZoomed || nameInputField.isFocused ||
                                  PlayableViewer.IsShown || PlayableViewer.WasShown ||
                                  CardGameManager.Instance.ModalCanvas != null;

        /// <summary>The points shown for the local player.</summary>
        public int LocalPoints => int.TryParse(pointsInputField.text, out var points)
            ? points
            : CardGameManager.Current.GameStartPointsCount;

        private int Points
        {
            get => int.Parse(pointsInputField.text);
            set
            {
                pointsInputField.text = value.ToString();
                if (IsPointsOutOfSync)
                    CgsNetManager.Instance.LocalPlayer.RequestPointsUpdate(Points);
            }
        }

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.PlayGameSub).performed += InputSub;
            InputSystem.actions.FindAction(Tags.PlayGameAdd).performed += InputAdd;
        }

        protected void Start()
        {
            nameInputField.text = SavedPlayerName;
        }

        protected void Update()
        {
            if (scoreboardPanel.gameObject.activeInHierarchy)
                Refresh();
        }

        [UsedImplicitly]
        public void ChangePoints(string points)
        {
            if (int.TryParse(points, out var pointsInt) && pointsInt != Points)
                Points = pointsInt;
        }

        private void InputSub(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            Decrement();
        }

        [UsedImplicitly]
        public void Decrement()
        {
            Points--;
        }

        private void InputAdd(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            Increment();
        }

        [UsedImplicitly]
        public void Increment()
        {
            Points++;
        }

        [UsedImplicitly]
        public void ToggleNameInput()
        {
            nameInputField.interactable = !nameInputField.interactable;
        }

        [UsedImplicitly]
        public void ChangeName(string newName)
        {
            SavedPlayerName = newName;
            if (IsOnline && CgsNetManager.Instance.LocalPlayer != null &&
                CgsNetManager.Instance.LocalPlayer.Name != newName)
                CgsNetManager.Instance.LocalPlayer.RequestNameUpdate(newName);
        }

        [UsedImplicitly]
        public void Share()
        {
            try
            {
                var shareText = IsOnline ? CgsNetManager.Instance.RoomIdIp : Offline;
                if (IsOnline)
                    CgsNetManager.Instance.RecordRoomShare(shareText);
                TextSharing.CopyOrShare(shareText, CardGameManager.Instance.Messenger.ShowSharingStatus, RoomIdIpCopiedMessage);
            }
            catch (Exception e)
            {
                Debug.LogError(RoomIdIpErrorMessage + e.Message);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.room.copy", RoomIdIpErrorMessage + e.Message, ("detail", e.Message)));
            }
        }

        private void RefreshRoomLabels(bool online, string roomName, string roomId)
        {
            if (_labelsOnline == online && _roomName == roomName && _roomId == roomId)
                return;
            _labelsOnline = online;
            _roomName = roomName;
            _roomId = roomId;
            if (online)
            {
                LocalizedUiText.SetLiteral(roomNameText, roomName);
                LocalizedUiText.SetLiteral(roomIdIpText, roomId);
            }
            else
            {
                LocalizedUiText.Set(roomNameText, new UiMessage("common.offline", Offline));
                LocalizedUiText.Set(roomIdIpText, new UiMessage("common.offline", Offline));
            }
        }

        private void Refresh()
        {
            var online = IsOnline;
            RefreshRoomLabels(online, online ? CardGameManager.Current.Name : null,
                online ? CgsNetManager.Instance.RoomIdIp : null);
            if (online)
                GameContent.GameContentText.Set(roomNameText, CardGameManager.Current, display => display.GameName);

            var scores = GameObject.FindGameObjectsWithTag("Player")
                .Select(player => player.GetComponent<CgsNetPlayer>()).Select(cgsNetPlayer =>
                    new Tuple<string, int, string>(cgsNetPlayer.Name, cgsNetPlayer.Points, cgsNetPlayer.GetHandCount()))
                .ToList();
            scoreContent.DestroyAllChildren();
            scoreContent.sizeDelta = new Vector2(scoreContent.sizeDelta.x,
                ((RectTransform)scoreTemplate.transform).rect.height * scores.Count);
            foreach (var (playerName, points, handCount) in scores)
            {
                var entry = Instantiate(scoreTemplate.gameObject, scoreContent).GetComponent<ScoreTemplate>();
                entry.gameObject.SetActive(true);
                LocalizedUiText.SetLiteral(entry.NameText, playerName);
                LocalizedUiText.SetNumber(entry.PointsText, points);
                LocalizedUiText.SetLiteral(entry.HandCountText, string.IsNullOrEmpty(handCount)
                    ? PlayController.Instance.Drawer
                        .GetCardZoneTransform(CgsNetManager.Instance.LocalPlayer.CurrentHand)
                        .GetComponentsInChildren<CardModel>().Length.ToString()
                    : handCount);
            }
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.PlayGameSub).performed -= InputSub;
            InputSystem.actions.FindAction(Tags.PlayGameAdd).performed -= InputAdd;
        }
    }
}
