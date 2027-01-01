/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.CardGameView.Multiplayer;
using Cgs.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Scripting.LifecycleManagement;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityExtensionMethods;

namespace Cgs.Play.Multiplayer
{
    [NoAutoStaticsCleanup]
    public class CgsNetManager : NetworkManager
    {
        public const string GenericConnectionErrorMessage =
            "[CgsNet] ERROR: Exception thrown when attempting to connect to Server! Exception: ";

        internal const string SignInFailedMessage = "[CgsNet] Sign in anonymously failed: ";

        private const string StartHostFailedDetail = "The host could not start.";

        internal const int DefaultPort = 7777;
        private const int MaxPlayers = 10;
        private const string RelayClientDisconnectedErrorMessage = "The network client disconnected before joining the host.";
        private string _relayJoinReference;
        private LobbyConnectionDiagnostics.Context _relayJoinContext;

        private const string PrefabResourcePath = "CgsNetManager";

        /// <summary>The network manager, or null until the Main Menu or the play screen creates it.</summary>
        public static CgsNetManager Instance => (CgsNetManager)Singleton;

        /// <summary>Creates the network manager from its prefab, if it does not exist yet.</summary>
        /// <remarks>It stays out of the launch path, and then lasts as long as the CardGameManager.</remarks>
        public static CgsNetManager GetOrCreate()
        {
            if (Instance != null)
                return Instance;
            _created = Instantiate(Resources.Load<CgsNetManager>(PrefabResourcePath));
            _created.name = PrefabResourcePath;
            return _created;
        }

        private static CgsNetManager _created;

        /// <summary>Removes the network manager that <see cref="GetOrCreate"/> made, if any.</summary>
        internal static void DestroyCreated()
        {
            if (_created != null)
                Destroy(_created.gameObject);
            _created = null;
        }

        /// <summary>Starts Unity Services; replaced by tests to observe when online services start.</summary>
        internal static Func<Task> InitializeServices { get; set; } = () => UnityServices.InitializeAsync();

        private static Task _servicesInitialization;
        private static Task _signIn;

        public static bool IsSignedIn => UnityServices.State == ServicesInitializationState.Initialized &&
                                         AuthenticationService.Instance.IsSignedIn;

        public bool IsOnline => IsHost || IsConnectedClient;

        public CgsNetPlayer LocalPlayer { get; set; }

        public UnityTransport Transport
        {
            get => (UnityTransport)NetworkConfig.NetworkTransport;
            set => NetworkConfig.NetworkTransport = value;
        }

        public Transports Transports { get; private set; }

        public CgsNetDiscovery Discovery
        {
            get
            {
                if (_cgsNetDiscovery == null)
                    _cgsNetDiscovery = gameObject.GetOrAddComponent<CgsNetDiscovery>();
                return _cgsNetDiscovery;
            }
        }

        private CgsNetDiscovery _cgsNetDiscovery;

        public BrowserLanTransport BrowserTransport
        {
            get
            {
                if (_browserTransport == null)
                    _browserTransport = gameObject.GetOrAddComponent<BrowserLanTransport>();
                return _browserTransport;
            }
        }

        private BrowserLanTransport _browserTransport;

        public BrowserNetworkLan BrowserNetworkLan =>
            _browserNetworkLan ??= new BrowserNetworkLan(BrowserTransport, new UnityBrowserLanLobbies());

        private BrowserNetworkLan _browserNetworkLan;

        private const string LanAnnounceErrorMessage = "[CgsNet] This game will not be listed on the local network: ";

        // The transport tries once per second, and hosts on the local network answer quickly
        private const int MaxLanConnectAttempts = 15;

        public const string BrowserNetworkJoinErrorMessage =
            "Couldn't connect to that game over the local network. Make sure both devices are on the same network " +
            "and the game is still hosted, or use Internet multiplayer.";

        public const string HostLeftMessage =
            "The game has ended because the host left or the connection was lost.";

        public string RoomIdIp
        {
            get
            {
                if (NetworkConfig.NetworkTransport is BrowserLanTransport browser)
                    return browser.RoomId;
                return "127.0.0.1".Equals(Transport.ConnectionData.Address, StringComparison.Ordinal)
                    ? RoomId
                    : Transport.ConnectionData.Address;
            }
        }

        private string RoomId => PlayController.Instance != null && PlayController.Instance.Lobby != null &&
                                 !string.IsNullOrEmpty(CurrentLobby?.LobbyCode)
            ? CurrentLobby.LobbyCode
            : LocalAddress;

        // The scoreboard reads this every frame, so look it up only now and then, to notice network changes
        private string LocalAddress
        {
            get
            {
                if (_localAddress != null && Time.realtimeSinceStartup < _localAddressExpiry)
                    return _localAddress;
                _localAddress = LanDiscoveryAddresses.GetLocalAddress().ToString();
                _localAddressExpiry = Time.realtimeSinceStartup + LocalAddressSeconds;
                return _localAddress;
            }
        }

        private const float LocalAddressSeconds = 5;
        private string _localAddress;
        private float _localAddressExpiry;

        private Lobby CurrentLobby
        {
            get => _currentLobby;
            set
            {
                if (_currentLobby != null)
                {
                    var playerId = AuthenticationService.Instance.PlayerId;
                    if (_currentLobby.HostId == playerId)
                        LobbyService.Instance.DeleteLobbyAsync(_currentLobby.Id);
                    else
                        LobbyService.Instance.RemovePlayerAsync(_currentLobby.Id, playerId);
                }

                _currentLobby = value;
            }
        }

        private Lobby _currentLobby;

        public void RecordRoomShare(string sharedCode)
        {
            var relayCode = CurrentLobby?.Data != null &&
                            CurrentLobby.Data.TryGetValue(LobbyData.KeyRelayJoinCode, out var relay)
                ? relay.Value : null;
            LobbyConnectionDiagnostics.Record("room-share", null, new LobbyConnectionDiagnostics.Context
            {
                LobbyId = CurrentLobby?.Id, LobbyCode = CurrentLobby?.LobbyCode,
                RelayCode = relayCode, SharedCode = sharedCode,
                Transport = NetworkConfig.NetworkTransport.GetType().Name
            });
        }

        protected void Start()
        {
            gameObject.GetOrAddComponent<GameContentNetwork>();
            Transports = GetComponent<Transports>();
            OnClientConnectedCallback += OnJoinedGame;
            OnClientStopped += OnGameStopped;
            OnPreShutdown += SaveHostedTable;
        }

        // Stopping on purpose has already saved the table, but a network failure can also stop the game
        private void SaveHostedTable()
        {
            if (IsServer && LocalPlayer != null && LocalPlayer.IsSpawned && PlayController.Instance != null)
                PlayController.Instance.Recorder.Close(true);
        }

        // Whether this player is in another player's game, so that a stop they did not ask for means the host is gone
        private bool _isInJoinedGame;

        private void OnJoinedGame(ulong clientId)
        {
            if (!IsServer && clientId == LocalClientId)
                _isInJoinedGame = true;
        }

        private void OnGameStopped(bool wasHost)
        {
            if (!_isInJoinedGame)
                return;
            _isInJoinedGame = false;

            var table = PlayController.Instance;
            if (table == null || CardGameManager.Instance == null)
                return;
            Debug.Log(HostLeftMessage);
            CardGameManager.Instance.Messenger.Ask(new UiMessage("network.host.left", HostLeftMessage), null, null,
                true, () =>
                {
                    if (table != null)
                        table.BackToMainMenu();
                });
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetServices()
        {
            _servicesInitialization = null;
            _signIn = null;
        }

        /// <summary>Starts Unity Services on the first online action instead of at launch.</summary>
        /// <remarks>A failed start is retried by the next caller.</remarks>
        public static Task EnsureServicesAsync()
        {
            if (_servicesInitialization is not { IsFaulted: false, IsCanceled: false })
                _servicesInitialization = InitializeServices();
            return _servicesInitialization;
        }

        /// <summary>Whether hosting is starting now, while Netcode spawns the network objects already in the scene.</summary>
        internal static bool IsSpawningSceneObjects { get; private set; }

        public new bool StartHost()
        {
            gameObject.GetOrAddComponent<GameContentNetwork>();
            bool isStarted;
            IsSpawningSceneObjects = true;
            try
            {
                isStarted = base.StartHost();
            }
            finally
            {
                IsSpawningSceneObjects = false;
                // Also when hosting fails or throws, so no hand or viewer card stays spawned or tracked
                CgsNetPlayable.DespawnLocalViews();
            }

            return isStarted;
        }

        public new bool StartClient()
        {
            gameObject.GetOrAddComponent<GameContentNetwork>();
            return base.StartClient();
        }

        /// <summary>Signs in, starting Unity Services first if needed.</summary>
        /// <remarks>Callers during an attempt share it; the next call after a failure tries again.</remarks>
        public static Task SignInAnonymouslyAsync()
        {
            if (_signIn is not { IsCompleted: false })
                _signIn = SignInOnceAsync();
            return _signIn;
        }

        private static async Task SignInOnceAsync()
        {
            try
            {
                await EnsureServicesAsync();
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                Debug.Log("[CgsNet] Sign in anonymously succeeded!");
            }
            catch (Exception ex)
            {
                // Callers report the failure to the player; a plain log keeps quiet retries from opening dialogs
                Debug.Log(SignInFailedMessage + ex);
                throw;
            }
        }

        /// <summary>Whether Internet hosting is signing in or allocating its relay, before the host starts.</summary>
        public bool IsStartingHost { get; private set; }

        public void StartBroadcastHost(string password = "")
        {
            var servicePassword = LobbyPassword.ToServicePassword(password);
            IsStartingHost = true;
            StartCoroutine(BroadcastHostCoroutine(servicePassword));
        }

        private IEnumerator BroadcastHostCoroutine(string servicePassword)
        {
            if (!IsSignedIn)
            {
                var signInTask = SignInAnonymouslyAsync();
                while (!signInTask.IsCompleted)
                    yield return null;
                if (signInTask.IsFaulted)
                {
                    Debug.LogError(GenericConnectionErrorMessage + signInTask.Exception?.Message);
                    CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.connection", GenericConnectionErrorMessage + signInTask.Exception?.Message, ("detail", signInTask.Exception?.Message)));
                    IsStartingHost = false;
                    yield break;
                }
            }

            var serverRelayUtilityTask = AllocateRelayServerAndGetCode(MaxPlayers);
            while (!serverRelayUtilityTask.IsCompleted)
                yield return null;

            if (serverRelayUtilityTask.IsFaulted)
            {
                Debug.LogError(GenericConnectionErrorMessage + serverRelayUtilityTask.Exception?.Message);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.connection", GenericConnectionErrorMessage + serverRelayUtilityTask.Exception?.Message, ("detail", serverRelayUtilityTask.Exception?.Message)));
                IsStartingHost = false;
                yield break;
            }

            var relayServerData = serverRelayUtilityTask.Result;
            Transport = Transports.RelayUnityTransport;
            Transport.SetRelayServerData(relayServerData.Item1);
#if UNITY_WEBGL && !UNITY_EDITOR
            Transport.UseWebSockets = true;
#endif
            var isHosting = StartHost();
            IsStartingHost = false;
            if (!isHosting)
            {
                // Without a host, a lobby would list a game that no one can join
                Debug.LogError(GenericConnectionErrorMessage + StartHostFailedDetail);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.connection",
                    GenericConnectionErrorMessage + StartHostFailedDetail, ("detail", StartHostFailedDetail)));
                yield break;
            }

            yield return null;

            Debug.Log($"[CgsNet] Creating lobby with relay code {relayServerData.Item2}...");

            var createLobbyUtilityTask = CreateLobby(relayServerData.Item1, relayServerData.Item2, servicePassword);
            while (!createLobbyUtilityTask.IsCompleted)
                yield return null;

            if (createLobbyUtilityTask.IsFaulted)
            {
                yield return StopHostingButKeepTable();
                Debug.LogError(GenericConnectionErrorMessage + createLobbyUtilityTask.Exception?.Message);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.connection", GenericConnectionErrorMessage + createLobbyUtilityTask.Exception?.Message, ("detail", createLobbyUtilityTask.Exception?.Message)));
                yield break;
            }

            Debug.Log($"[CgsNet] Created lobby with lobby code {createLobbyUtilityTask.Result.LobbyCode} success!");

            CurrentLobby = createLobbyUtilityTask.Result;
            LobbyConnectionDiagnostics.Record("lobby-created", null, new LobbyConnectionDiagnostics.Context
            {
                LobbyId = CurrentLobby.Id, LobbyCode = CurrentLobby.LobbyCode,
                RelayCode = relayServerData.Item2, Transport = Transport.GetType().Name
            });

            while (IsOnline)
            {
                LobbyService.Instance.SendHeartbeatPingAsync(CurrentLobby.Id);
                yield return new WaitForSecondsRealtime(15);
            }

            CurrentLobby = null;
        }

        // Stopping removes what was shared, so the host gets the table back as it was for playing alone
        internal IEnumerator StopHostingButKeepTable()
        {
            var table = PlayController.Instance;
            var session = table != null ? table.Recorder.Close() : null;
            Shutdown();
            while (ShutdownInProgress)
                yield return null;
            // What was shared is destroyed at the end of the frame
            yield return null;
            if (table == null)
                yield break;
            if (session != null)
                table.ContinueOffline(session);
            else
                table.Recorder.BeginNew(table.Recorder.TableId);
        }

        private static async Task<Tuple<RelayServerData, string>> AllocateRelayServerAndGetCode(int maxConnections,
            string region = null)
        {
            Allocation allocation;
            try
            {
                allocation = await RelayService.Instance.CreateAllocationAsync(maxConnections, region);
            }
            catch (Exception e)
            {
                Debug.LogError($"[CgsNet] ERROR: Relay allocation request failed {e.Message}!");
                throw;
            }

            Debug.Log($"[CgsNet] server: {allocation.ConnectionData[0]} {allocation.ConnectionData[1]}");
            Debug.Log($"[CgsNet] server: {allocation.AllocationId}");

            string relayJoinCode;
            try
            {
                relayJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                Debug.Log($"[CgsNet] relayJoinCode: {relayJoinCode}");
            }
            catch
            {
                Debug.LogError("[CgsNet] ERROR: Relay create join code request failed!");
                throw;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            return Tuple.Create(allocation.ToRelayServerData("wss"), relayJoinCode);
#else
            return Tuple.Create(allocation.ToRelayServerData("dtls"), relayJoinCode);
#endif
        }

        private static async Task<Lobby> CreateLobby(RelayServerData relayServerData, string relayJoinCode,
            string servicePassword)
        {
            Lobby lobby;
            var data = new Dictionary<string, DataObject>
            {
                [LobbyData.KeyRelayJoinCode] = new(DataObject.VisibilityOptions.Public, relayJoinCode),
                [LobbyData.KeyHostName] = new(DataObject.VisibilityOptions.Public, Scoreboard.SavedPlayerName)
            };
            var createLobbyOptions = new CreateLobbyOptions
            {
                IsPrivate = false,
                Player = new Player(id: AuthenticationService.Instance.PlayerId,
                    connectionInfo: relayServerData.ConnectionData.ToString(),
                    data: new Dictionary<string, PlayerDataObject>(),
                    allocationId: relayServerData.AllocationId.ToString()),
                Data = data,
                Password = servicePassword
            };
            try
            {
                lobby = await LobbyService.Instance.CreateLobbyAsync(CardGameManager.Current.Name, MaxPlayers,
                    createLobbyOptions);
                Debug.Log($"[CgsNet] Lobby created: {lobby}");
            }
            catch
            {
                Debug.LogError("[CgsNet] ERROR: Lobby create request failed!");
                throw;
            }

            return lobby;
        }

#if UNITY_EDITOR
        /// <summary>Keeps other devices on the network from joining what tests host.</summary>
        internal bool IsUnreachable { get; set; }
#endif

        public bool StartLanHost()
        {
            StopLanDiscovery();
            if (BrowserLanTransport.IsBrowser)
            {
                NetworkConfig.NetworkTransport = BrowserTransport;
                var roomName = RoomLabel.FormatName(CardGameManager.Current.Name, Scoreboard.SavedPlayerName);
                BrowserTransport.ServerName = roomName;
                if (!StartHost())
                    return false;
                // Tabs of this browser find the room through BroadcastChannel; other devices through Lobby.
                var roomId = BrowserTransport.RoomId;
                StartCoroutine(BrowserNetworkLan.Advertise(roomId, roomName,
                    () => IsServer && NetworkConfig.NetworkTransport == BrowserTransport &&
                          BrowserTransport.RoomId == roomId));
                return true;
            }

            Transport = Transports.UnityTransport;
            // Demo recordings and previews stay unreachable and unannounced on the network.
#if CGS_DEMO
            var isLocalOnly = true;
#elif UNITY_EDITOR
            var isLocalOnly = PreviewProfile.Active || IsUnreachable;
#else
            var isLocalOnly = false;
#endif
            Transport.SetConnectionData("127.0.0.1", DefaultPort, isLocalOnly ? "127.0.0.1" : "0.0.0.0");
            if (!StartHost())
                return false;
            if (!isLocalOnly)
                StartAnnouncingLanHost();
            return true;
        }

        private void StartAnnouncingLanHost()
        {
            try
            {
                Discovery.StartServer();
            }
            catch (SocketException e)
            {
                // The game is hosted, so players can still join with the room ID
                Debug.LogWarning(LanAnnounceErrorMessage + e.Message);
            }
        }

        // Browser discovery supplies snapshots through BrowserTransport.TryReadDiscoveredRooms.
        public bool StartBrowserLanDiscovery()
        {
            StopLanDiscovery();
            return BrowserTransport.StartDiscovery();
        }

        public void StartNativeLanDiscovery(Action<string, DiscoveryResponseData> onServerFound)
        {
            if (onServerFound == null)
                throw new ArgumentNullException(nameof(onServerFound));

            StopLanDiscovery();
            Discovery.OnServerFound = (sender, response) => onServerFound(sender.Address.ToString(), response);
            Discovery.StartClient();
            Discovery.ClientBroadcast(new DiscoveryBroadcastData());
        }

        public void RefreshLanDiscovery()
        {
            if (BrowserLanTransport.IsBrowser)
                BrowserTransport.StartDiscovery();
            else if (_cgsNetDiscovery != null && _cgsNetDiscovery.IsClient)
                _cgsNetDiscovery.ClientBroadcast(new DiscoveryBroadcastData());
        }

        public void StopLanDiscovery()
        {
            if (_browserTransport != null)
                _browserTransport.StopDiscovery();
            if (_cgsNetDiscovery != null && _cgsNetDiscovery.IsRunning)
                _cgsNetDiscovery.StopDiscovery();
        }

        public bool StartJoin(string address, ushort port = DefaultPort)
        {
            if (string.IsNullOrWhiteSpace(address))
                return false;
            if (BrowserLanTransport.IsBrowser)
            {
                NetworkConfig.NetworkTransport = BrowserTransport;
                BrowserTransport.RoomId = address.Trim();
                return StartClient();
            }

            Transport = Transports.UnityTransport;
            Transport.SetConnectionData(address, port);
            Transport.MaxConnectAttempts = MaxLanConnectAttempts;
            if (!StartClient())
                return false;
            TrackLanConnection();
            return true;
        }

        private void TrackLanConnection()
        {
            ClearLanConnectionTracking();
            OnClientConnectedCallback += OnLanClientConnected;
            OnClientDisconnectCallback += OnLanClientDisconnected;
        }

        private void ClearLanConnectionTracking()
        {
            OnClientConnectedCallback -= OnLanClientConnected;
            OnClientDisconnectCallback -= OnLanClientDisconnected;
        }

        private void OnLanClientConnected(ulong clientId)
        {
            if (clientId == LocalClientId)
                ClearLanConnectionTracking();
        }

        // Only called while joining, as connecting ends the tracking
        private void OnLanClientDisconnected(ulong clientId)
        {
            if (clientId != LocalClientId)
                return;
            ClearLanConnectionTracking();
            ShowLocalNetworkJoinFailure();
        }

        private static void ShowLocalNetworkJoinFailure()
        {
            // A plain log, because development builds show warnings as another dialog
            Debug.Log(BrowserNetworkJoinErrorMessage);
            CardGameManager.Instance.Messenger.Show(new UiMessage("network.browser.lan.failed",
                BrowserNetworkJoinErrorMessage));
        }

        /// <summary>Joins a browser on another device on this network; see <see cref="BrowserNetworkLan"/>.</summary>
        public void StartJoinBrowserNetworkRoom(BrowserLanRoom room)
        {
            StopLanDiscovery();
            StartCoroutine(BrowserNetworkLan.Join(room, joined =>
            {
                if (joined && StartJoin(room.RoomId))
                    return;
                ShowLocalNetworkJoinFailure();
            }));
        }

        public void StartJoinLobby(string lobbyId, string password = "")
        {
            LobbyPassword.Validate(password);
            StartCoroutine(JoinLobbyByIdCoroutine(lobbyId, password));
        }

        private IEnumerator JoinLobbyByIdCoroutine(string lobbyId, string password)
        {
            var reference = Guid.NewGuid().ToString("N");
            var context = new LobbyConnectionDiagnostics.Context { LobbyId = lobbyId };
            LobbyConnectionDiagnostics.Record("join-id-start", reference, context);
            if (!IsSignedIn)
            {
                var signInTask = SignInAnonymouslyAsync();
                while (!signInTask.IsCompleted)
                    yield return null;
                if (signInTask.IsFaulted)
                {
                    ShowLobbyJoinFailure("sign-in-failed", reference, context, signInTask.Exception);
                    yield break;
                }
            }

            LobbyConnectionDiagnostics.Record("join-id-request", reference, context);
            var joinLobbyTask = JoinLobbyById(lobbyId, password);
            while (!joinLobbyTask.IsCompleted)
                yield return null;

            if (joinLobbyTask.IsFaulted)
            {
                ShowLobbyJoinFailure("join-id-failed", reference, context, joinLobbyTask.Exception);
                yield break;
            }

            CurrentLobby = joinLobbyTask.Result;
            context.LobbyCode = CurrentLobby.LobbyCode;
            LobbyConnectionDiagnostics.Record("join-id-succeeded", reference, context);
            if (CurrentLobby is { Data: { } } &&
                CurrentLobby.Data.TryGetValue(LobbyData.KeyRelayJoinCode, out var dataObject))
            {
                yield return JoinRelayCoroutine(dataObject.Value, reference);
            }
            else
            {
                Debug.LogError(LobbyMenu.InvalidServerErrorMessage);
                CardGameManager.Instance.Messenger.Show(new UiMessage("network.server.invalid", LobbyMenu.InvalidServerErrorMessage));
            }
        }

        private static async Task<Lobby> JoinLobbyById(string lobbyId, string password)
        {
            Lobby lobby;
            try
            {
                lobby = await LobbyPassword.JoinAsync(password, servicePassword =>
                    LobbyService.Instance.JoinLobbyByIdAsync(lobbyId,
                        new JoinLobbyByIdOptions { Password = servicePassword }));
            }
            catch
            {
                Debug.LogError("[CgsNet] ERROR: Lobby join request failed!");
                throw;
            }

            return lobby;
        }

        public void StartJoinLobbyCode(string lobbyCode, string password = "")
        {
            LobbyPassword.Validate(password);
            StartCoroutine(JoinLobbyByCodeCoroutine(lobbyCode, password));
        }

        private IEnumerator JoinLobbyByCodeCoroutine(string lobbyCode, string password)
        {
            var reference = Guid.NewGuid().ToString("N");
            var context = new LobbyConnectionDiagnostics.Context { LobbyCode = lobbyCode };
            LobbyConnectionDiagnostics.Record("join-code-start", reference, context);
            if (!IsSignedIn)
            {
                var signInTask = SignInAnonymouslyAsync();
                while (!signInTask.IsCompleted)
                    yield return null;
                if (signInTask.IsFaulted)
                {
                    ShowLobbyJoinFailure("sign-in-failed", reference, context, signInTask.Exception);
                    yield break;
                }
            }

            LobbyConnectionDiagnostics.Record("join-code-request", reference, context);
            var joinLobbyTask = JoinLobbyByCode(lobbyCode, password);
            while (!joinLobbyTask.IsCompleted)
                yield return null;

            if (joinLobbyTask.IsFaulted)
            {
                ShowLobbyJoinFailure("join-code-failed", reference, context, joinLobbyTask.Exception);
                yield break;
            }

            CurrentLobby = joinLobbyTask.Result;
            LobbyConnectionDiagnostics.Record("join-code-succeeded", reference,
                new LobbyConnectionDiagnostics.Context { LobbyId = CurrentLobby.Id, LobbyCode = CurrentLobby.LobbyCode });
            if (CurrentLobby is { Data: { } } &&
                CurrentLobby.Data.TryGetValue(LobbyData.KeyRelayJoinCode, out var dataObject))
            {
                yield return JoinRelayCoroutine(dataObject.Value, reference);
            }
            else
            {
                Debug.LogError(LobbyMenu.InvalidServerErrorMessage);
                CardGameManager.Instance.Messenger.Show(new UiMessage("network.server.invalid", LobbyMenu.InvalidServerErrorMessage));
            }
        }

        private static void ShowLobbyJoinFailure(string stage, string reference,
            LobbyConnectionDiagnostics.Context context, Exception error)
        {
            LobbyConnectionDiagnostics.Record(stage, reference, context, error);
            CardGameManager.Instance.Messenger.Show(LobbyConnectionDiagnostics.JoinFailureMessage(error, reference));
        }

        private static async Task<Lobby> JoinLobbyByCode(string lobbyCode, string password)
        {
            Lobby lobby;
            try
            {
                lobby = await LobbyPassword.JoinAsync(password, servicePassword =>
                    LobbyService.Instance.JoinLobbyByCodeAsync(lobbyCode,
                        new JoinLobbyByCodeOptions { Password = servicePassword }));
            }
            catch
            {
                Debug.LogError("[CgsNet] ERROR: Lobby join request failed!");
                throw;
            }

            return lobby;
        }

        private IEnumerator JoinRelayCoroutine(string relayJoinCode, string reference = null)
        {
            reference ??= Guid.NewGuid().ToString("N");
            var context = new LobbyConnectionDiagnostics.Context
            {
                LobbyId = CurrentLobby?.Id, LobbyCode = CurrentLobby?.LobbyCode, RelayCode = relayJoinCode
            };
            LobbyConnectionDiagnostics.Record("relay-join-request", reference, context);
            var clientRelayUtilityTask = JoinRelay(relayJoinCode);
            while (!clientRelayUtilityTask.IsCompleted)
                yield return null;

            if (clientRelayUtilityTask.IsFaulted)
            {
                LobbyConnectionDiagnostics.Record("relay-join-failed", reference, context, clientRelayUtilityTask.Exception);
                CardGameManager.Instance.Messenger.Show(
                    LobbyConnectionDiagnostics.JoinFailureMessage(clientRelayUtilityTask.Exception, reference));
                yield break;
            }

            var relayServerData = clientRelayUtilityTask.Result;

            Transport = Transports.RelayUnityTransport;
            Transport.SetRelayServerData(relayServerData);
#if UNITY_WEBGL && !UNITY_EDITOR
            Transports.RelayUnityTransport.UseWebSockets = true;
#endif
            context.Transport = Transport.GetType().Name;
            TrackRelayConnection(reference, context);
            var started = StartClient();
            LobbyConnectionDiagnostics.Record("relay-client-start", reference, context,
                error: started ? null : new InvalidOperationException("The network client could not start."));
            if (!started)
            {
                ClearRelayConnectionTracking();
                CardGameManager.Instance.Messenger.Show(LobbyConnectionDiagnostics.JoinFailureMessage(null, reference));
                yield break;
            }

            yield return null;

#pragma warning disable CS4014
            UpdatePlayerRelayInfoAsync(relayServerData.AllocationId.ToString(),
                relayServerData.ConnectionData.ToString());
#pragma warning restore CS4014
        }

        private void TrackRelayConnection(string reference, LobbyConnectionDiagnostics.Context context)
        {
            ClearRelayConnectionTracking();
            _relayJoinReference = reference;
            _relayJoinContext = context;
            OnClientConnectedCallback += OnRelayClientConnected;
            OnClientDisconnectCallback += OnRelayClientDisconnected;
        }

        private void ClearRelayConnectionTracking()
        {
            OnClientConnectedCallback -= OnRelayClientConnected;
            OnClientDisconnectCallback -= OnRelayClientDisconnected;
            _relayJoinReference = null;
            _relayJoinContext = null;
        }

        private void OnRelayClientConnected(ulong clientId)
        {
            if (_relayJoinReference == null || clientId != LocalClientId)
                return;
            var reference = _relayJoinReference;
            var context = _relayJoinContext;
            ClearRelayConnectionTracking();
            LobbyConnectionDiagnostics.Record("relay-client-connected", reference, context);
        }

        private void OnRelayClientDisconnected(ulong clientId)
        {
            if (_relayJoinReference == null || clientId != LocalClientId)
                return;
            var reference = _relayJoinReference;
            var context = _relayJoinContext;
            ClearRelayConnectionTracking();
            ShowLobbyJoinFailure("relay-client-disconnected", reference, context,
                new InvalidOperationException(RelayClientDisconnectedErrorMessage + " " + DisconnectReason));
        }

        private static async Task<RelayServerData> JoinRelay(string relayJoinCode)
        {
            JoinAllocation allocation;
            try
            {
                allocation = await RelayService.Instance.JoinAllocationAsync(relayJoinCode);
            }
            catch
            {
                Debug.LogError("[CgsNet] ERROR: Relay join request failed!");
                throw;
            }

            Debug.Log($"[CgsNet] client: {allocation.ConnectionData[0]} {allocation.ConnectionData[1]}");
            Debug.Log($"[CgsNet] host: {allocation.HostConnectionData[0]} {allocation.HostConnectionData[1]}");
            Debug.Log($"[CgsNet] client: {allocation.AllocationId}");

#if UNITY_WEBGL && !UNITY_EDITOR
            return allocation.ToRelayServerData("wss");
#else
            return allocation.ToRelayServerData("dtls");
#endif
        }

        private async Task UpdatePlayerRelayInfoAsync(string allocationId, string connectionInfo)
        {
            var updatePlayerOptions = new UpdatePlayerOptions
            {
                Data = new Dictionary<string, PlayerDataObject>(),
                AllocationId = allocationId,
                ConnectionInfo = connectionInfo
            };
            var lobby = await LobbyService.Instance.UpdatePlayerAsync(CurrentLobby.Id,
                AuthenticationService.Instance.PlayerId, updatePlayerOptions);
            if (lobby.Id != CurrentLobby.Id)
                Debug.LogError("[CgsNet] Lobby changed!?");
        }

        public void Stop()
        {
            _isInJoinedGame = false;
            ClearRelayConnectionTracking();
            ClearLanConnectionTracking();
            StopLanDiscovery();
            // The order in which the app's parts are told to quit is not known, so the table is saved here too
            if (PlayController.Instance != null)
                PlayController.Instance.Recorder.Close();
            Shutdown();
            CurrentLobby = null;
            // Stopping ends a hosting attempt before it can clear this itself
            IsStartingHost = false;
            // Stopping coroutines also stops browser LAN advertising before it can remove its lobby
            _browserNetworkLan?.StopAdvertising();
            StopAllCoroutines();
        }

        protected void OnApplicationQuit()
        {
            Stop();
        }
    }
}
