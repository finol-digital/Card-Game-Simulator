/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Cgs.Menu;
using Cgs.Play.Sessions;
using Cgs.UI;
using JetBrains.Annotations;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Play.Multiplayer
{
    [RequireComponent(typeof(Modal))]
    public class LobbyMenu : SelectionPanel
    {
        public const string ShareWarningMessage =
            "WARNING: \n" +
            "You may need to ensure that all connecting players have manually loaded the latest .zip for this game.\n" +
            "For assistance, contact david@finoldigital.com";

        public const string InvalidPasswordWarningMessage =
            LobbyPassword.InvalidPasswordMessage;

        public const string InvalidServerErrorMessage =
            "Error: Attempted to join a game without having selected a valid server!";

        private const int MaxInternetLobbies = 15;
        private const int MaxLobbyQueryCount = 100;
        private const string ConnectionStartErrorMessage = "Unable to start the multiplayer connection.";
        private const string BrowserConnectionStartErrorMessage =
            "Unable to connect. For browser LAN, open this site in another tab of the same browser, host there, " +
            "then select its room or enter its room ID here.";

        private const float SecondsPerRefresh = 5;

        // Unity Lobby codes always have this many letters and digits
        private const int RoomCodeLength = 6;

        [SerializeField] ToggleGroup lanToggleGroup;
        [SerializeField] Toggle lanToggle;
        [SerializeField] Toggle internetToggle;
        [SerializeField] Button joinButton;
        [SerializeField] InputField roomIdIpInputField;
        [SerializeField] InputField passwordInputField;
        [SerializeField] InputField playerNameInputField;
        [SerializeField] Button loadSessionButton;
        [SerializeField] GameObject sessionLoadMenuPrefab;

        [UsedImplicitly]
        public bool IsLanConnectionSource
        {
            get => _isLanConnectionSource;
            set
            {
                if (_isLanConnectionSource != value)
                {
                    RefreshSoon();
                    // A game selected in the other list is no longer shown, but entered text still is
                    if (string.IsNullOrEmpty(roomIdIpInputField.text))
                        _selectedServer = string.Empty;
                }

                _isLanConnectionSource = value;
            }
        }

        private bool _isLanConnectionSource;

        [UsedImplicitly]
        public bool IsInternetConnectionSource
        {
            get => !IsLanConnectionSource;
            set => IsLanConnectionSource = !value;
        }

        private readonly LanRoomList _lanRooms = new();

        private Dictionary<string, DiscoveryResponseData> DiscoveredServers => _lanRooms.Rooms;

        // Browser LAN lists rooms in this browser (by room ID) and on this network (by lobby ID).
        private Dictionary<string, DiscoveryResponseData> BrowserRooms { get; } = new();

        private Dictionary<string, BrowserLanRoom> NetworkRooms { get; } = new();

        private bool _isFindingNetworkRooms;

        private Dictionary<string, LobbyData> Lobbies { get; } = new();

        private string _selectedServer = string.Empty;

        private string _password = string.Empty;

        private Modal Menu => _menu ??= gameObject.GetOrAddComponent<Modal>();

        private Modal _menu;

        private SessionLoadMenu SessionLoader =>
            _sessionLoader ??= Instantiate(sessionLoadMenuPrefab).GetOrAddComponent<SessionLoadMenu>();

        private SessionLoadMenu _sessionLoader;

        private IReadOnlyList<GameSession> _sessions = Array.Empty<GameSession>();

        private bool IsBlocked => Menu.IsBlocked || roomIdIpInputField.isFocused || passwordInputField.isFocused ||
                                  playerNameInputField.isFocused;

        private float _secondsSinceRefresh;

        private bool _shouldRedisplay;

        private bool _isSigningIn;
        private bool _isSignInErrorShown;

        private InputAction _moveAction;
        private InputAction _pageAction;
        private InputAction _shiftAction;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.ViewerSelectPrevious).performed += InputToggleConnection;
            InputSystem.actions.FindAction(Tags.ViewerSelectNext).performed += InputToggleConnection;
            InputSystem.actions.FindAction(Tags.SubMenuFocusPrevious).performed += InputFocusPrevious;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed += InputFocusNext;
            InputSystem.actions.FindAction(Tags.SubMenuHost).performed += InputHost;
            InputSystem.actions.FindAction(Tags.SubMenuLoadSession).performed += InputLoadSession;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        protected void Start()
        {
            _moveAction = InputSystem.actions.FindAction(Tags.PlayerMove);
            _pageAction = InputSystem.actions.FindAction(Tags.PlayerPage);
            _shiftAction = InputSystem.actions.FindAction(Tags.SubMenuShift);

            roomIdIpInputField.onValidateInput += (_, _, addedChar) => Tags.FilterFocusInput(addedChar);
            passwordInputField.onValidateInput += (_, _, addedChar) => Tags.FilterFocusInput(addedChar);
            playerNameInputField.onValidateInput += (_, _, addedChar) => Tags.FilterFocusInput(addedChar);
            playerNameInputField.onValueChanged.AddListener(SetPlayerName);
        }

        // Online services start only for the Internet list; LAN play never signs in
        private IEnumerator SignInAnonymouslyCoroutine()
        {
            _isSigningIn = true;
            var signInTask = CgsNetManager.SignInAnonymouslyAsync();
            while (!signInTask.IsCompleted)
                yield return null;
            _isSigningIn = false;

            if (signInTask.IsFaulted)
            {
                var detail = signInTask.Exception?.Message;
                // Later refreshes retry quietly: a plain log, because development builds show warnings and errors
                if (_isSignInErrorShown)
                {
                    Debug.Log(CgsNetManager.GenericConnectionErrorMessage + detail);
                    yield break;
                }

                _isSignInErrorShown = true;
                Debug.LogError(CgsNetManager.GenericConnectionErrorMessage + detail);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.connection",
                    CgsNetManager.GenericConnectionErrorMessage + detail, ("detail", detail)));
                yield break;
            }

            _isSignInErrorShown = false;
            Refresh();
        }

        protected void Update()
        {
            if (IsLanConnectionSource && BrowserLanTransport.IsBrowser &&
                CgsNetManager.Instance.BrowserTransport.TryReadDiscoveredRooms(out var rooms))
            {
                BrowserRooms.Clear();
                foreach (var room in rooms)
                    BrowserRooms[room.Key] = room.Value;
                RebuildBrowserServers();
            }

            _secondsSinceRefresh += Time.deltaTime;
            if (_secondsSinceRefresh >= SecondsPerRefresh)
                Refresh();

            if (_shouldRedisplay)
                Redisplay();

            // Poll for Vector2 inputs
            if (IsBlocked)
                return;

            var pageVector2 = _pageAction?.ReadValue<Vector2>() ?? Vector2.zero;
            if ((_pageAction?.WasPressedThisFrame() ?? false) && Mathf.Abs(pageVector2.x) > 0.5f)
                ToggleConnectionSource();
            else if (Mathf.Abs(pageVector2.y) > 0)
            {
                var delta = pageVector2.y * Time.deltaTime;
                ScrollRect.verticalNormalizedPosition = Mathf.Clamp01(ScrollRect.verticalNormalizedPosition + delta);
            }

            if (!(_moveAction?.WasPressedThisFrame() ?? false))
                return;
            var moveVector2 = _moveAction.ReadValue<Vector2>();
            switch (moveVector2.y)
            {
                case > 0:
                    SelectPrevious();
                    break;
                case < 0:
                    SelectNext();
                    break;
                default:
                {
                    if (Mathf.Abs(moveVector2.x) > 0)
                        ToggleConnectionSource();
                    break;
                }
            }
        }

        public void Show()
        {
            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            // The placeholder asks players who have not chosen a name yet
            var playerName = Scoreboard.SavedPlayerName;
            playerNameInputField.SetTextWithoutNotify(playerName == Scoreboard.DefaultPlayerName
                ? string.Empty
                : playerName);

            _selectedServer = string.Empty;
            _lanRooms.Clear();
            BrowserRooms.Clear();
            NetworkRooms.Clear();
            if (BrowserLanTransport.IsBrowser)
                CgsNetManager.Instance.StartBrowserLanDiscovery();
            else
                CgsNetManager.Instance.StartNativeLanDiscovery(OnServerFound);
            if (IsInternetConnectionSource)
                RefreshSoon();

            Redisplay();

            ReadSessions();
        }

        internal bool IsReadingSessions { get; private set; }

        private void ReadSessions()
        {
            IsReadingSessions = true;
            loadSessionButton.interactable = false;
            StartCoroutine(PlayController.ReadSessions(CardGameManager.Current, sessions =>
            {
                IsReadingSessions = false;
                _sessions = sessions;
                loadSessionButton.interactable = sessions.Count > 0;
            }));
        }

        // The chosen list searches on the next frame instead of waiting for the refresh interval
        private void RefreshSoon() => _secondsSinceRefresh = SecondsPerRefresh;

        private void Refresh()
        {
            if (IsInternetConnectionSource && CgsNetManager.IsSignedIn)
            {
#pragma warning disable CS4014
                RefreshLobbies();
#pragma warning restore CS4014
                Debug.Log("LobbyMenu Refreshed Lobbies");
            }
            else if (IsInternetConnectionSource)
            {
                if (!_isSigningIn)
                    StartCoroutine(SignInAnonymouslyCoroutine());
                Debug.Log("LobbyMenu Signing In");
            }
            else
            {
                if (!BrowserLanTransport.IsBrowser)
                    DropClosedLanRooms();
                CgsNetManager.Instance.RefreshLanDiscovery();
                if (BrowserLanTransport.IsBrowser && !_isFindingNetworkRooms)
                    StartCoroutine(FindNetworkRooms());
                Debug.Log("LobbyMenu Refreshed Discovery");
            }

            _secondsSinceRefresh = 0;
        }

        private void DropClosedLanRooms()
        {
            var dropped = _lanRooms.BeginSearch();
            if (dropped.Count < 1)
                return;

            // An entered address may still be reachable, even if it stopped answering searches
            if (string.IsNullOrEmpty(roomIdIpInputField.text) && dropped.Contains(_selectedServer))
                _selectedServer = string.Empty;
            _shouldRedisplay = true;
        }

        private IEnumerator FindNetworkRooms()
        {
            _isFindingNetworkRooms = true;
            IReadOnlyList<BrowserLanRoom> found = null;
            yield return CgsNetManager.Instance.BrowserNetworkLan.FindRooms(rooms => found = rooms);
            _isFindingNetworkRooms = false;
            if (!IsLanConnectionSource)
                yield break;

            NetworkRooms.Clear();
            foreach (var room in found)
                NetworkRooms[room.LobbyId] = room;
            RebuildBrowserServers();
        }

        private void RebuildBrowserServers()
        {
            DiscoveredServers.Clear();
            foreach (var room in BrowserRooms)
                DiscoveredServers[room.Key] = room.Value;
            // A room hosted in this browser appears once, through its faster same-browser connection.
            foreach (var room in NetworkRooms.Values)
            {
                if (!BrowserRooms.ContainsKey(room.RoomId))
                    DiscoveredServers[room.LobbyId] = new DiscoveryResponseData { ServerName = room.Name };
                else if (_selectedServer == room.LobbyId)
                    _selectedServer = room.RoomId;
            }
            _shouldRedisplay = true;
        }

        private async Task RefreshLobbies()
        {
            var queryLobbiesOptions = new QueryLobbiesOptions
            {
                // Browser LAN rooms are also lobbies, so fetch extra and list at most MaxInternetLobbies of the rest
                Count = MaxLobbyQueryCount,
                // Filter for open lobbies only
                Filters = new List<QueryFilter>
                {
                    new(
                        field: QueryFilter.FieldOptions.AvailableSlots,
                        op: QueryFilter.OpOptions.GT,
                        value: "0")
                },
                // Order by newest lobbies first
                Order = new List<QueryOrder>
                {
                    new(
                        asc: false,
                        field: QueryOrder.FieldOptions.Created)
                }
            };

            var response = await LobbyService.Instance.QueryLobbiesAsync(queryLobbiesOptions);

            Lobbies.Clear();
            // Browser LAN rooms are listed under LAN by browsers on the same network.
            foreach (var lobby in response.Results.Where(lobby => !UnityBrowserLanLobbies.IsBrowserLanLobby(lobby))
                         .Take(MaxInternetLobbies))
            {
                var lobbyData = new LobbyData
                {
                    Id = lobby.Id,
                    Name = lobby.Name,
                    PlayerCount = lobby.Players.Count,
                    MaxPlayers = lobby.MaxPlayers
                };
                if (lobby.Data != null && lobby.Data.TryGetValue(LobbyData.KeyRelayJoinCode, out var code))
                    lobbyData.RelayJoinCode = code.Value;
                if (lobby.Data != null && lobby.Data.TryGetValue(LobbyData.KeyHostName, out var hostName))
                    lobbyData.HostName = hostName.Value;
                Lobbies[lobbyData.Id] = lobbyData;
            }

            Debug.Log($"[CgsNet LobbyMenu] RefreshLobbies: {Lobbies.Count}");

            _shouldRedisplay = true;
        }

        private void InputToggleConnection(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ToggleConnectionSource();
        }

        private void ToggleConnectionSource()
        {
            var isInternetConnectionSource = !IsInternetConnectionSource;
            lanToggle.isOn = !isInternetConnectionSource;
            internetToggle.isOn = isInternetConnectionSource;
        }

        private void OnServerFound(string sender, DiscoveryResponseData response)
        {
            Debug.Log($"OnServerFound {sender} {response}");
            _lanRooms.Found(sender, response);
            _shouldRedisplay = true;
        }

        private void Redisplay()
        {
            if (IsLanConnectionSource)
                Rebuild(DiscoveredServers, SelectServer, _selectedServer);
            else
                Rebuild(Lobbies, SelectServer, _selectedServer);

            joinButton.interactable =
                !string.IsNullOrEmpty(_selectedServer) &&
                Uri.IsWellFormedUriString(_selectedServer, UriKind.RelativeOrAbsolute);

            _shouldRedisplay = false;
        }

        [UsedImplicitly]
        public void SelectServer(Toggle toggle, string server)
        {
            if (toggle.isOn)
            {
                _selectedServer = server;
                if (!string.IsNullOrEmpty(roomIdIpInputField.text))
                    roomIdIpInputField.text = string.Empty;
                joinButton.interactable = true;
            }
            else if (!roomIdIpInputField.isFocused && !toggle.group.AnyTogglesOn() &&
                     server.Equals(_selectedServer))
                Join();
        }

        private void InputFocusPrevious(InputAction.CallbackContext callbackContext)
        {
            if (!Menu.IsFocused || !Menu.WasFocused)
                return;

            Menu.FocusInputField();
        }

        [UsedImplicitly]
        public void SetTargetIpAddress(string targetIpAddress)
        {
            if (string.IsNullOrEmpty(targetIpAddress))
                return;

            // Pasted text can include spaces
            _selectedServer = targetIpAddress.Trim();
            lanToggleGroup.SetAllTogglesOff();
            joinButton.interactable = !string.IsNullOrWhiteSpace(_selectedServer)
                                      && Uri.IsWellFormedUriString(_selectedServer, UriKind.RelativeOrAbsolute);
        }

        private void InputFocusNext(InputAction.CallbackContext callbackContext)
        {
            if (!Menu.IsFocused || !Menu.WasFocused || _shiftAction?.ReadValue<float>() > 0.9f)
                return;

            Menu.FocusInputField();
        }

        private static void SetPlayerName(string playerName)
        {
            Scoreboard.SavedPlayerName = playerName;
            if (PlayController.Instance != null)
                PlayController.Instance.Scoreboard.NameInputField.SetTextWithoutNotify(Scoreboard.SavedPlayerName);
        }

        [UsedImplicitly]
        public void SetPassword(string password)
        {
            _password = password ?? string.Empty;
        }

        private void InputHost(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            Host();
        }

        [UsedImplicitly]
        public void Host()
        {
            if (!ValidatePassword(IsInternetConnectionSource))
                return;
            if (StartHost())
            {
                Hide();
                PlayController.Instance.StartDecksOnceHosting();
            }
            else
                ShowConnectionStartError();
        }

        private void InputLoadSession(InputAction.CallbackContext callbackContext)
        {
            if (!IsBlocked && loadSessionButton.interactable)
                LoadSession();
        }

        [UsedImplicitly]
        public void LoadSession()
        {
            SessionLoader.Show(_sessions, HostSession);
        }

        // The table is loaded before hosting starts, which then shares it as if it had just been played
        internal void HostSession(GameSession session)
        {
            if (!ValidatePassword(IsInternetConnectionSource) || !PlayController.Instance.TryLoadSession(session))
                return;
            if (StartHost())
            {
                Hide();
                return;
            }

            PlayController.Instance.Recorder.Close();
            ReadSessions();
            ShowConnectionStartError();
        }

        private bool ValidatePassword(bool isInternet)
        {
            if (!isInternet || LobbyPassword.IsValid(_password))
                return true;
            Debug.Log(InvalidPasswordWarningMessage);
            CardGameManager.Instance.Messenger.Show(new UiMessage("network.password.invalid",
                InvalidPasswordWarningMessage), true);
            return false;
        }

        private static void ShowConnectionStartError()
        {
            CardGameManager.Instance.Messenger.Show(new UiMessage(BrowserLanTransport.IsBrowser
                ? "network.browser.start.failed" : "network.connection.failed", BrowserLanTransport.IsBrowser
                ? BrowserConnectionStartErrorMessage : ConnectionStartErrorMessage));
        }

        private bool StartHost()
        {
            if (IsInternetConnectionSource)
            {
                if (CardGameManager.Current.AutoUpdateUrl == null ||
                    !CardGameManager.Current.AutoUpdateUrl.IsWellFormedOriginalString())
                    CardGameManager.Instance.Messenger.Show(new UiMessage("network.game.zip.warning", ShareWarningMessage));
                CgsNetManager.Instance.StartBroadcastHost(_password);
            }
            else
            {
                return CgsNetManager.Instance.StartLanHost();
            }
            return true;
        }

        private void InputSubmit(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (joinButton.interactable)
                Join();
        }

        // An entered address or room code says how to connect, even if the other list is showing
        private bool JoinsOverInternet()
        {
            if (BrowserLanTransport.IsBrowser)
                return IsInternetConnectionSource;
            return IsInternetConnectionSource
                ? Lobbies.ContainsKey(_selectedServer) || !IsIpAddress(_selectedServer)
                : !DiscoveredServers.ContainsKey(_selectedServer) && IsRoomCode(_selectedServer);
        }

        // IPAddress also parses plain numbers, which can be room codes
        internal static bool IsIpAddress(string server) =>
            server.IndexOfAny(new[] { '.', ':' }) >= 0 && IPAddress.TryParse(server, out _);

        internal static bool IsRoomCode(string server) =>
            server.Length == RoomCodeLength && server.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9');

        [UsedImplicitly]
        public void Join()
        {
            var isInternet = JoinsOverInternet();
            if (!ValidatePassword(isInternet))
                return;
            if (isInternet)
            {
                if (Lobbies.TryGetValue(_selectedServer, out var lobby))
                    CgsNetManager.Instance.StartJoinLobby(lobby.Id, _password);
                else
                {
                    if (Uri.IsWellFormedUriString(_selectedServer, UriKind.Absolute))
                        CgsNetManager.Instance.StartJoin(_selectedServer);
                    else
                        CgsNetManager.Instance.StartJoinLobbyCode(_selectedServer, _password);
                }
            }
            else if (BrowserLanTransport.IsBrowser && NetworkRooms.TryGetValue(_selectedServer, out var networkRoom)
                                                   && !BrowserRooms.ContainsKey(networkRoom.RoomId))
            {
                CgsNetManager.Instance.StartJoinBrowserNetworkRoom(networkRoom);
            }
            else
            {
                if (DiscoveredServers.TryGetValue(_selectedServer, out var discoveryResponse))
                {
                    if (!CgsNetManager.Instance.StartJoin(_selectedServer, discoveryResponse.Port))
                    {
                        ShowConnectionStartError();
                        return;
                    }
                }
                else if (Uri.IsWellFormedUriString(_selectedServer, UriKind.RelativeOrAbsolute))
                {
                    if (!CgsNetManager.Instance.StartJoin(_selectedServer))
                    {
                        ShowConnectionStartError();
                        return;
                    }
                }
                else
                {
                    Debug.LogError(InvalidServerErrorMessage);
                    CardGameManager.Instance.Messenger.Show(new UiMessage("network.server.invalid", InvalidServerErrorMessage));
                    return;
                }
            }

            Hide();
        }

        public void Hide()
        {
            if (!CgsNetManager.Instance.IsServer)
                CgsNetManager.Instance.StopLanDiscovery();

            Menu.Hide();
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            Close();
        }

        [UsedImplicitly]
        public void Close()
        {
            if (!CgsNetManager.Instance.IsServer)
                CgsNetManager.Instance.StopLanDiscovery();

            SceneManager.LoadScene(Tags.MainMenuSceneIndex);
        }

        protected void OnDisable()
        {
            // Deactivation stops the sign-in coroutine; a shared attempt still in progress is reused on return
            _isSigningIn = false;
            // It also stops the browser LAN room search, so let the next refresh start a new one
            _isFindingNetworkRooms = false;
            InputSystem.actions.FindAction(Tags.ViewerSelectPrevious).performed -= InputToggleConnection;
            InputSystem.actions.FindAction(Tags.ViewerSelectNext).performed -= InputToggleConnection;
            InputSystem.actions.FindAction(Tags.SubMenuFocusPrevious).performed -= InputFocusPrevious;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed -= InputFocusNext;
            InputSystem.actions.FindAction(Tags.SubMenuHost).performed -= InputHost;
            InputSystem.actions.FindAction(Tags.SubMenuLoadSession).performed -= InputLoadSession;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
