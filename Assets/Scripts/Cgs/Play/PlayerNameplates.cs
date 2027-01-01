/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Linq;
using Cgs.Localization;
using Cgs.Play.Multiplayer;
using UnityEngine;
using UnityEngine.UI;

namespace Cgs.Play
{
    /// <summary>
    /// Shows who is at the table: each player's name and hand size around the edge of the screen, with this player
    /// at the bottom, and a short notice when someone leaves.
    /// </summary>
    public class PlayerNameplates : MonoBehaviour
    {
        private const float SecondsPerRefresh = 0.25f;
        private const float NoticeSeconds = 6;

        [SerializeField] RectTransform plateArea;
        [SerializeField] RectTransform plateTemplate;
        [SerializeField] GameObject notice;
        [SerializeField] Text noticeText;

        private readonly List<Plate> _plates = new();
        private readonly Queue<string> _departedPlayers = new();
        private float _secondsSinceRefresh = SecondsPerRefresh;
        private float _noticeSecondsLeft;

        private sealed class Plate
        {
            public RectTransform Transform { get; set; }
            public Text Label { get; set; }
            public string PlayerName { get; set; }
            public int HandCount { get; set; }
        }

        protected void Update()
        {
            UpdateNotice();

            _secondsSinceRefresh += Time.unscaledDeltaTime;
            if (_secondsSinceRefresh < SecondsPerRefresh)
                return;
            _secondsSinceRefresh = 0;
            Refresh();
        }

        /// <summary>Tells this player that another player has left the game.</summary>
        public void ShowLeft(string playerName)
        {
            _departedPlayers.Enqueue(playerName);
        }

        private void UpdateNotice()
        {
            _noticeSecondsLeft -= Time.unscaledDeltaTime;
            if (_noticeSecondsLeft > 0)
                return;

            if (_departedPlayers.Count < 1)
            {
                if (notice.activeSelf)
                    notice.SetActive(false);
                return;
            }

            var playerName = _departedPlayers.Dequeue();
            _noticeSecondsLeft = NoticeSeconds;
            notice.SetActive(true);
            LocalizedUiText.Set(noticeText, UiMessage.With("network.player.left", $"{playerName} left the game.",
                ("name", playerName)));
        }

        private void Refresh()
        {
            var players = GetPlayersFromLocal();
            while (_plates.Count > players.Count)
            {
                Destroy(_plates[^1].Transform.gameObject);
                _plates.RemoveAt(_plates.Count - 1);
            }

            while (_plates.Count < players.Count)
                _plates.Add(CreatePlate());

            for (var i = 0; i < players.Count; i++)
            {
                SetPlayer(_plates[i], players[i].Name, players[i].HandCount);
                Place(_plates[i].Transform, i, players.Count);
            }
        }

        // This player first, and then the others in the order of their seats. Someone playing alone needs no names.
        private static IReadOnlyList<CgsNetPlayer> GetPlayersFromLocal()
        {
            var manager = CgsNetManager.Instance;
            if (manager == null || !manager.IsOnline || manager.LocalPlayer == null || manager.SpawnManager == null)
                return new List<CgsNetPlayer>();

            var localSeat = manager.LocalPlayer.SeatIndex;
            var players = manager.SpawnManager.PlayerObjects
                .Where(playerObject => playerObject != null && playerObject.IsSpawned)
                .Select(playerObject => playerObject.GetComponent<CgsNetPlayer>())
                .Where(player => player != null)
                .OrderByDescending(player => player == manager.LocalPlayer)
                .ThenBy(player => player.SeatIndex < localSeat)
                .ThenBy(player => player.SeatIndex)
                .ToList();
            return players.Count > 1 ? players : new List<CgsNetPlayer>();
        }

        private Plate CreatePlate()
        {
            var plateTransform = Instantiate(plateTemplate, plateArea);
            plateTransform.gameObject.SetActive(true);
            return new Plate
            {
                Transform = plateTransform, Label = plateTransform.GetComponentInChildren<Text>(true), HandCount = -1
            };
        }

        private static void SetPlayer(Plate plate, string playerName, int handCount)
        {
            if (plate.PlayerName == playerName && plate.HandCount == handCount)
                return;
            plate.PlayerName = playerName;
            plate.HandCount = handCount;
            LocalizedUiText.Set(plate.Label, UiMessage.With("play.player.hand", $"{playerName}\nHand: {handCount}",
                ("name", playerName), ("count", handCount)));
        }

        private static void Place(RectTransform plate, int index, int playerCount)
        {
            var anchor = GetEdgePosition(index / (float)playerCount);
            plate.anchorMin = anchor;
            plate.anchorMax = anchor;
            // Keeps the plate inside the area on whichever edge it is
            plate.pivot = anchor;
            plate.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// Where someone sits around the edge of the table, as a fraction of its size. The turn runs clockwise from the
        /// middle of the bottom edge, so half a turn is straight across.
        /// </summary>
        public static Vector2 GetEdgePosition(float turn)
        {
            var radians = turn * 2 * Mathf.PI;
            var direction = new Vector2(-Mathf.Sin(radians), -Mathf.Cos(radians));
            direction /= Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
            return (direction + Vector2.one) / 2;
        }
    }
}
