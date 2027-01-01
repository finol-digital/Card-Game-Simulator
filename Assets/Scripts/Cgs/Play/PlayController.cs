/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Performance;
using Cgs.Localization;
using Cgs.GameContent;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cgs.CardGameView;
using Cgs.CardGameView.Multiplayer;
using Cgs.CardGameView.Viewer;
using Cgs.Cards;
using Cgs.Decks;
using Cgs.Play.Drawer;
using Cgs.Play.Multiplayer;
using Cgs.Play.Sessions;
using Cgs.UI.ScrollRects;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.UI;
using UnityExtensionMethods;
using CardAction = FinolDigital.Cgs.Json.CardAction;

namespace Cgs.Play
{
    [RequireComponent(typeof(Canvas))]
    [NoAutoStaticsCleanup]
    public class PlayController : MonoBehaviour, ICardDropHandler, ICardContainer
    {
        public const string MainMenuPrompt = "Go back to the main menu?";
        public const string RestartPrompt = "Restart?";
        public const string DefaultStackName = "Stack";
        public const string InvalidPlayerSeatMessage = "Invalid playerSeat {0}. Supported playerSeat range is 1 through {1}.";
        public const string SoloHostingFailedMessage =
            "Could not host this table on the local network, so other players cannot join it.";

        public static string LoadStartDecksAsk
        {
            get
            {
                var text = new StringBuilder("Load ");
                var deckUrls = StartDeckUrls;
                text.Append($"'{deckUrls[0].Name}'");
                for (var i = 1; i < deckUrls.Count; i++)
                    text.Append($", '{deckUrls[i].Name}'");
                text.Append("?");
                return text.ToString();
            }
        }

        private static IReadOnlyList<DeckUrl> StartDeckUrls
        {
            get
            {
                var deckUrls = CardGameManager.Current.GameStartDecks;
                var localPlayer = CgsNetManager.Instance.LocalPlayer;
                if (!CgsNetManager.Instance.IsOnline || localPlayer == null || deckUrls.Count == 0)
                    return deckUrls;
                return new List<DeckUrl> { deckUrls[localPlayer.SeatIndex % deckUrls.Count] };
            }
        }

        public const float PlayableMoveSpeed = 600f;
        private const float PlayAreaBuffer = 8;
        private const float DeckPositionBuffer = 50;
        private const float PlayMatFitMargin = 1.02f;

        public static PlayController Instance { get; private set; }

        [UsedImplicitly]
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        [SerializeField] GameObject cardViewerPrefab;
        [SerializeField] GameObject playableViewerPrefab;
        [SerializeField] GameObject lobbyMenuPrefab;
        [SerializeField] GameObject playSettingsMenuPrefab;
        [SerializeField] GameObject deckLoadMenuPrefab;
        [SerializeField] GameObject searchMenuPrefab;
        [SerializeField] GameObject handDealerPrefab;
        [SerializeField] GameObject moveMenuPrefab;
        [SerializeField] GameObject playHelpMenuPrefab;

        [SerializeField] GameObject boardPrefab;
        [SerializeField] GameObject cardStackPrefab;
        [SerializeField] GameObject cardModelPrefab;
        [SerializeField] GameObject diePrefab;
        [FormerlySerializedAs("tokenPrefab")] [SerializeField] GameObject counterPrefab;

        [SerializeField] GameObject diceZonePrefab;
        [SerializeField] GameObject horizontalCardZonePrefab;
        [SerializeField] GameObject verticalCardZonePrefab;
        [SerializeField] GameObject playMatPrefab;

        public readonly struct CardModelCreationOptions
        {
            public CardModelCreationOptions(string defaultAction = "", ulong? ownerClientId = null,
                int? siblingIndex = null, CardOperation operation = default)
            {
                DefaultAction = defaultAction;
                OwnerClientId = ownerClientId;
                SiblingIndex = siblingIndex;
                Operation = operation;
            }

            public string DefaultAction { get; }
            public ulong? OwnerClientId { get; }
            public int? SiblingIndex { get; }
            public CardOperation Operation { get; }
        }

        [SerializeField] Transform stackViewers;

        [SerializeField] RotateZoomableScrollRect playArea;
        [SerializeField] CardZone playAreaCardZone;
        [SerializeField] Image playMatImage;
        [SerializeField] List<CardDropArea> playDropZones;
        [SerializeField] CardDrawer drawer;
        [SerializeField] PlayMenu menu;
        [SerializeField] Scoreboard scoreboard;
        [SerializeField] PlayerNameplates playerNameplates;

        public Transform StackViewers => stackViewers;

        public RotateZoomableScrollRect PlayArea => playArea;

        public CardZone PlayAreaCardZone => playAreaCardZone;

        public CardDrawer Drawer => drawer;

        public PlayMenu Menu => menu;

        public Scoreboard Scoreboard => scoreboard;

        public PlayerNameplates PlayerNameplates => playerNameplates;

        public bool IsBlocked => CardViewer.IsShown || CardViewer.WasShown ||
                                 CardViewer.IsZoomed || PlayableViewer.IsShown ||
                                 PlayableViewer.WasShown || scoreboard.NameInputField.isFocused ||
                                 scoreboard.PointsInputField.isFocused || CardGameManager.Instance.ModalCanvas != null;

        public Vector2 NewPlayablePosition
        {
            get
            {
                var allCardStacks = AllCardStacks.ToList();
                if (allCardStacks.Count < CardGameManager.Current.GamePlayDeckPositions.Count)
                {
                    var position = CardGameManager.Current.GamePlayDeckPositions[allCardStacks.Count];
                    return new Vector2(CardGameManager.PixelsPerInch * position.X,
                        CardGameManager.PixelsPerInch * position.Y);
                }

                var cardStack = cardStackPrefab.GetComponent<CardStack>();
                var cardStackLabelHeight =
                    ((RectTransform)cardStack.DeckLabel.transform.parent).rect.height * playArea.CurrentZoom;
                var cardSize = CardGameManager.PixelsPerInch * playArea.CurrentZoom *
                               new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);

                var up = Vector2.up * (Screen.height - cardSize.y * 2f - cardStackLabelHeight);
                var right = Vector2.right * (cardSize.x * 2f);
                RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)playAreaCardZone.transform,
                    (up + right),
                    null, out var nextDeckPosition);

                // Positions on the table do not depend on how far this player has zoomed in
                var tableCardSize = cardSize / playArea.CurrentZoom;
                var tableLabelHeight = cardStackLabelHeight / playArea.CurrentZoom;
                var limit = Vector2.Max(Vector2.zero, (CardGameManager.PixelsPerInch * new Vector2(
                    CardGameManager.Current.PlayMatSize.X, CardGameManager.Current.PlayMatSize.Y) - tableCardSize) / 2);
                nextDeckPosition = Vector2.Max(-limit, Vector2.Min(limit, nextDeckPosition));

                // Down from there and then in the next columns, or in the same place if the whole table is taken
                var step = new Vector2(tableCardSize.x + DeckPositionBuffer, tableCardSize.y + tableLabelHeight);
                var rotation = CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null
                    ? CgsNetManager.Instance.LocalPlayer.DefaultRotation
                    : Quaternion.identity;
                foreach (var x in GetSteps(nextDeckPosition.x, step.x, limit.x))
                {
                    foreach (var y in GetSteps(nextDeckPosition.y, -step.y, limit.y))
                    {
                        var position = new Vector2(x, y);
                        if (!allCardStacks.Any(stack => OverlapsStack(stack, position, rotation)))
                            return position;
                    }
                }

                return nextDeckPosition;
            }
        }

        /// <summary>
        /// From the start to the limit in the direction of the step, and then from the start the other way. Each way
        /// ends at the limit itself, where there can be room even if a full step does not fit.
        /// </summary>
        internal static IEnumerable<float> GetSteps(float start, float step, float limit)
        {
            var direction = Mathf.Sign(step);
            for (var value = start; value * direction < limit; value += step)
                yield return value;
            yield return direction * limit;
            for (var value = start - step; value * direction > -limit; value -= step)
                yield return value;
            yield return -direction * limit;
        }

        // Distinct extra group names in order of first appearance; defines each group's fixed slot offset
        private static List<string> ExtraGroupNames
        {
            get
            {
                var extraGroupNames = new List<string>();
                foreach (var groupName in CardGameManager.Current.Extras.Select(extraDef =>
                             !string.IsNullOrEmpty(extraDef.Group)
                                 ? extraDef.Group
                                 : ExtraDef.DefaultExtraGroup).Where(groupName => !extraGroupNames.Contains(groupName)))
                    extraGroupNames.Add(groupName);

                return extraGroupNames;
            }
        }

        // GamePlayDeckPositions is interpreted as consecutive per-seat blocks of (deck + extra group) slots,
        // but only when it is authored in whole block multiples; otherwise callers fall back to load-order filling
        private static bool TryGetSeatSlotPosition(int blockIndex, int slotOffset, out Vector2 position)
        {
            position = Vector2.zero;
            if (blockIndex < 0 || slotOffset < 0)
                return false;

            var deckPositions = CardGameManager.Current.GamePlayDeckPositions;
            var slotsPerPlayer = 1 + ExtraGroupNames.Count;
            if (deckPositions.Count == 0 || deckPositions.Count % slotsPerPlayer != 0 ||
                slotOffset >= slotsPerPlayer)
                return false;

            var slotIndex = blockIndex * slotsPerPlayer + slotOffset;
            if (slotIndex >= deckPositions.Count)
                return false;

            var slotPosition = deckPositions[slotIndex];
            position = CardGameManager.PixelsPerInch * new Vector2(slotPosition.X, slotPosition.Y);
            return true;
        }

        public IEnumerable<CardStack> AllCardStacks => playAreaCardZone.GetComponentsInChildren<CardStack>();

        public IEnumerable<CardZone> AllCardZones => playAreaCardZone.GetComponentsInChildren<CardZone>();

        // Placeholders look for card zones and stacks every frame, so reuse the lists
        private readonly List<CardZone> _cardZones = new();
        private readonly List<CardStack> _cardStacks = new();

        /// <summary>Finds a row by its index among the zones that the game defines.</summary>
        internal CardZone FindCardZone(int zoneIndex)
        {
            var index = 0;
            foreach (Transform child in playAreaCardZone.transform)
            {
                var isCardZone = child.TryGetComponent<CardZone>(out var cardZone);
                if (!isCardZone && !child.TryGetComponent<DiceZone>(out _))
                    continue;
                if (index++ == zoneIndex)
                    return cardZone;
            }

            return null;
        }

        public CardZone FindCardZoneAt(Vector2 worldPosition)
        {
            playAreaCardZone.GetComponentsInChildren(_cardZones);
            foreach (var cardZone in _cardZones)
            {
                if (cardZone == playAreaCardZone ||
                    cardZone.Type is not (CardZoneType.Horizontal or CardZoneType.Vertical))
                    continue;

                var rectTransform = (RectTransform)cardZone.transform;
                if (rectTransform.rect.Contains((Vector2)rectTransform.InverseTransformPoint(worldPosition)))
                    return cardZone;
            }

            return null;
        }

        /// <summary>Matches cards that the server creates with where they came from.</summary>
        public CardArrivals Arrivals { get; } = new();

        /// <summary>Stops showing cards that are on their way, since the table that they are on goes away.</summary>
        public void EndCardMovement()
        {
            Arrivals.Clear();
            CardFlight.EndAll();
        }

        public CardStack CurrentDeckStack { get; set; }

        // Solo play: which seat block the next deck load occupies (counts deck loads, not stacks)
        internal int SoloDeckLoadCount { get; set; }

        /// <summary>Keeps this table saved.</summary>
        public GameSessionRecorder Recorder => _recorder ??= gameObject.GetOrAddComponent<GameSessionRecorder>();

        private GameSessionRecorder _recorder;

        /// <summary>The seats of players who are not here; only the host uses these.</summary>
        internal HeldSeats HeldSeats { get; } = new();

        /// <summary>The guest that the host is being asked about, so that there is one question at a time.</summary>
        internal CgsNetPlayer SeatAsker { get; set; }

        // Solo play: the last session or the start decks are being asked about or loaded, so hosting waits
        private bool _isStartingDecks;

        public LobbyMenu Lobby => _lobby ??= Instantiate(lobbyMenuPrefab).GetOrAddComponent<LobbyMenu>();

        private LobbyMenu _lobby;

        private PlaySettingsMenu Settings =>
            _settings ??= Instantiate(playSettingsMenuPrefab).GetOrAddComponent<PlaySettingsMenu>();

        private PlaySettingsMenu _settings;

        private DeckLoadMenu DeckLoader =>
            _deckLoader ??= Instantiate(deckLoadMenuPrefab).GetOrAddComponent<DeckLoadMenu>();

        private DeckLoadMenu _deckLoader;

        private CardSearchMenu CardSearcher =>
            _cardSearcher ??= Instantiate(searchMenuPrefab).GetOrAddComponent<CardSearchMenu>();

        private CardSearchMenu _cardSearcher;

        private HandDealer Dealer => _dealer ??= Instantiate(handDealerPrefab).GetOrAddComponent<HandDealer>();

        private HandDealer _dealer;

        private MoveMenu Mover => _moveMenu ??= Instantiate(moveMenuPrefab).GetOrAddComponent<MoveMenu>();

        private MoveMenu _moveMenu;

        private PlayHelpMenu Helper =>
            _playHelpMenu ??= Instantiate(playHelpMenuPrefab).GetOrAddComponent<PlayHelpMenu>();

        private PlayHelpMenu _playHelpMenu;

        /// <summary>How long after the table starts the card and playable viewers are created, unless used sooner.</summary>
        internal const float ViewerPrepareDelaySeconds = 0.5f;

        protected void Awake()
        {
            Instance = this;
            CgsNetManager.GetOrCreate();
            _ = Recorder;
        }

        protected void OnEnable()
        {
            // The viewers are created when first used, so they are not on the way to a playable table
            CardViewer.Create = () => InstantiateScaled(cardViewerPrefab).GetOrAddComponent<CardViewer>();
            CardViewer.Created = cardViewer =>
            {
                if (Cgs.Menu.Settings.PreviewOnMouseOver)
                    cardViewer.Mode = CardViewerMode.Expanded;
                cardViewer.IsActionable = true;
            };
            PlayableViewer.Create = () => InstantiateScaled(playableViewerPrefab).GetOrAddComponent<PlayableViewer>();
            CardGameManager.Instance.OnSceneActions.Add(ResetPlayArea);

            InputSystem.actions.FindAction(Tags.PlayGameMenu).performed += InputPlayGameMenu;
            InputSystem.actions.FindAction(Tags.PlayGameHelp).performed += InputPlayHelp;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        // The scene's canvases were scaled to the Settings resolution when it loaded, before this one existed
        private static GameObject InstantiateScaled(GameObject prefab)
        {
            var instance = Instantiate(prefab);
            ResolutionManager.ScaleResolution(instance);
            return instance;
        }

        protected IEnumerator Start()
        {
            StartupTimeline.Mark(StartupMilestone.PlaySceneLoaded);
            gameObject.GetOrAddComponent<CgsNetDiagnostics>();
            gameObject.GetOrAddComponent<DiceShakeRoller>();
            CardGameManager.Instance.CardCanvases.Add(GetComponent<Canvas>());

            playAreaCardZone.OnAddCardActions.Add(AddCardToPlayArea);
            playDropZones.ForEach(dropZone => dropZone.DropHandler = this);
            // Start Game does not wait for a game that is still loading; the table shows the load's progress instead
            CardGameManager.Instance.RequireContentForScene();

            yield return null;
            // The play area resets when the content fills in, so start only after that
            yield return CardGameManager.WaitForCurrentContent();

            StartLobby();

            // The table does not need the viewers to show, so they are created once it is up, or sooner if used
            yield return new WaitForSecondsRealtime(ViewerPrepareDelaySeconds);
            PrepareViewers();
        }

        protected void Update()
        {
            Arrivals.RemoveExpired();
        }

        private static void PrepareViewers()
        {
            if (CardViewer.Instance == null || PlayableViewer.Instance == null)
                Debug.LogWarning("PlayController: a viewer could not be created");
        }

        private void Restart()
        {
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestRestart();
            else
            {
                Recorder.Close();
                ResetPlayArea();
                drawer.Clear();
                HeldSeats.Clear();
                CurrentDeckStack = null;
                Recorder.BeginNew(Recorder.TableId);
                StartDecks();
            }
        }

        public void ResetPlayArea()
        {
            SoloDeckLoadCount = 0;
            EndCardMovement();

            var rectTransform = (RectTransform)playAreaCardZone.transform;
            if (!NetworkManager.Singleton.IsConnectedClient)
                rectTransform.DestroyAllChildren();
            else if (CgsNetManager.Instance.IsHost)
            {
                foreach (var cardStack in playAreaCardZone.GetComponentsInChildren<CardStack>())
                    if (cardStack != null && cardStack.MyNetworkObject != null && cardStack.MyNetworkObject.IsSpawned)
                        cardStack.MyNetworkObject.Despawn();
                foreach (var cardModel in playAreaCardZone.GetComponentsInChildren<CardModel>())
                    if (cardModel != null && cardModel.MyNetworkObject != null && cardModel.MyNetworkObject.IsSpawned)
                        cardModel.MyNetworkObject.Despawn();
                foreach (var die in playAreaCardZone.GetComponentsInChildren<Die>())
                    if (die != null && die.MyNetworkObject != null && die.MyNetworkObject.IsSpawned)
                        die.MyNetworkObject.Despawn();
                foreach (var counter in playAreaCardZone.GetComponentsInChildren<Counter>())
                    if (counter != null && counter.MyNetworkObject != null && counter.MyNetworkObject.IsSpawned)
                        counter.MyNetworkObject.Despawn();
                foreach (var zone in playAreaCardZone.GetComponentsInChildren<CardZone>())
                    if (zone != null && zone.MyNetworkObject != null && zone.MyNetworkObject.IsSpawned
                        && zone != playAreaCardZone)
                        zone.MyNetworkObject.Despawn();
                foreach (var zone in playAreaCardZone.GetComponentsInChildren<DiceZone>())
                    if (zone != null && zone.MyNetworkObject != null && zone.MyNetworkObject.IsSpawned)
                        zone.MyNetworkObject.Despawn();
                rectTransform.DestroyAllChildren();
            }

            rectTransform.sizeDelta = new Vector2(CardGameManager.Current.PlayMatSize.X + PlayAreaBuffer,
                CardGameManager.Current.PlayMatSize.Y + PlayAreaBuffer) * CardGameManager.PixelsPerInch;

            var isOfflineOrHost = !NetworkManager.Singleton.IsConnectedClient || CgsNetManager.Instance.IsHost;

            // The playmat is not a networked object, so even connected clients must refresh their local playmat,
            // e.g. after downloading the host's game
            if (isOfflineOrHost || playMatImage == null)
                playMatImage = Instantiate(playMatPrefab.gameObject, playAreaCardZone.transform)
                    .GetOrAddComponent<Image>();
            var playMatRectTransform = (RectTransform)playMatImage.transform;
            playMatRectTransform.anchoredPosition = Vector2.zero;
            playMatRectTransform.sizeDelta = new Vector2(CardGameManager.Current.PlayMatSize.X,
                CardGameManager.Current.PlayMatSize.Y) * CardGameManager.PixelsPerInch;
            GameContentImage.Set(playMatImage, CardGameManager.Current, CardGameManager.Current.PlayMatImageSprite, false, "playMatImageUrl");
            playMatImage.transform.SetAsFirstSibling();

            playArea.FitSize = playMatRectTransform.sizeDelta * PlayMatFitMargin;
            if (playArea.IsFitted || !PlaySettings.HasSavedZoom)
                playArea.Fit();

            if (isOfflineOrHost)
                CreateZones();

            scoreboard.ChangePoints(CardGameManager.Current.GameStartPointsCount.ToString());
        }

        private void StartLobby()
        {
            if (CardGameManager.Instance.IsSearchingForServer)
                Lobby.Show();
            else
            {
                StartSolo();
                StartCoroutine(HostSoloTableWhenReady());
            }
        }

        private void StartSolo()
        {
            var game = CardGameManager.Current;
            if (GameSessionRecorder.IsDisabled ||
                PlaySettings.GetLoadLastSession(game.Id) == LastSessionLoading.Never ||
                !Directory.Exists(game.SessionsDirectoryPath))
            {
                StartNewGame();
                return;
            }

            _isStartingDecks = true;
            StartCoroutine(ReadSessions(game, sessions => OfferLastSession(game, sessions.FirstOrDefault())));
        }

        private void StartNewGame()
        {
            Recorder.BeginNew();
            StartDecks();
            // Without start decks there is nothing to wait for
            if (CardGameManager.Current.GameStartDecks.Count == 0)
                _isStartingDecks = false;
        }

        private void OfferLastSession(UnityCardGame game, [CanBeNull] GameSession session)
        {
            if (session == null)
            {
                StartNewGame();
                return;
            }

            if (PlaySettings.GetLoadLastSession(game.Id) == LastSessionLoading.Always)
            {
                LoadSessionOrStartNew(session);
                return;
            }

            var isAnswered = false;
            CardGameManager.Instance.Messenger.Ask(SessionMessages.LoadLast(session),
                () => Answer(StartNewGame),
                () => Answer(() => LoadSessionOrStartNew(session)),
                () => Answer(() =>
                {
                    PlaySettings.SetLoadLastSession(game.Id, LastSessionLoading.Always);
                    LoadSessionOrStartNew(session);
                }),
                // Closing the prompt without an answer also starts a new game
                () => Answer(StartNewGame));
            return;

            void Answer(Action action)
            {
                if (isAnswered)
                    return;
                isAnswered = true;
                action();
            }
        }

        /// <summary>Reads the sessions of this game without holding up the screen, where there are threads.</summary>
        internal static IEnumerator ReadSessions(UnityCardGame game, Action<IReadOnlyList<GameSession>> onRead)
        {
            var store = new GameSessionStore(game.SessionsDirectoryPath);
#if UNITY_WEBGL && !UNITY_EDITOR
            yield return null;
            onRead(store.List());
#else
            var reading = System.Threading.Tasks.Task.Run(store.List);
            while (!reading.IsCompleted)
                yield return null;
            if (reading.IsFaulted)
                Debug.Log(SessionMessages.LoadError + reading.Exception);
            onRead(reading.IsFaulted ? Array.Empty<GameSession>() : reading.Result);
#endif
        }

        private void LoadSessionOrStartNew(GameSession session)
        {
            if (TryLoadSession(session))
                _isStartingDecks = false;
            else
                StartNewGame();
        }

        /// <summary>Replaces the table, which must not be hosted, with a saved one.</summary>
        /// <returns>Whether it could be loaded. If not, the player is told, and the table is empty.</returns>
        public bool TryLoadSession(GameSession session)
        {
            Recorder.Close();
            try
            {
                var restorable = RestorableSession.Of(session);
                GameSessionRestore.Restore(this, restorable.Session);
                // The original stays as it was, in case the game gets back what is missing
                if (restorable.IsIncomplete)
                    Recorder.ContinueIncomplete(session);
                else
                    Recorder.Continue(session);
                StartupTimeline.Mark(StartupMilestone.TablePlayable);
                if (restorable.MissingCardCount > 0)
                    CardGameManager.Instance.Messenger.Show(SessionMessages.MissingCards(restorable.MissingCardCount));
                return true;
            }
            catch (Exception e)
            {
                // A plain log, because development builds show warnings and errors as another dialog
                Debug.Log(SessionMessages.LoadError + e);
                CardGameManager.Instance.Messenger.Show(SessionMessages.LoadFailed(e.Message));
                ClearTable();
                return false;
            }
        }

        private void ClearTable()
        {
            ResetPlayArea();
            drawer.SetLocalHands(Array.Empty<SessionHand>(), 0);
            HeldSeats.Clear();
            CurrentDeckStack = null;
        }

        /// <summary>Goes on alone with the table that was hosted, once hosting it has ended.</summary>
        internal void ContinueOffline(GameSession session)
        {
            TryLoadSession(session);
        }

        // A solo table is still hosted on the local network so that others can join, but only once the start decks
        // are dealt and no prompt or menu is open, so that hosting never delays play; the host then keeps what is
        // already on the table
        private IEnumerator HostSoloTableWhenReady()
        {
            // Waiting a frame each time lets the table draw before hosting starts
            do
            {
                yield return null;
            } while (_isStartingDecks || CardGameManager.Instance.ModalCanvas != null);

            if (CgsNetManager.Instance.IsOnline)
                yield break;

            Lobby.IsLanConnectionSource = true;
            // A solo player who never uses a network feature is not interrupted if hosting fails
            if (!CgsNetManager.Instance.StartLanHost())
                Debug.Log(SoloHostingFailedMessage);
        }

        public void StartDecks()
        {
            var game = CardGameManager.Current;
            if (game.GameStartDecks.Count > 0)
            {
                _isStartingDecks = true;
                if (PlaySettings.GetAlwaysLoadStartDecks(game.Id))
                {
                    StartLoadStartDecks();
                    return;
                }

                var isAnswered = false;
                CardGameManager.Instance.Messenger.Ask(GameContentMessage.Create(game, display =>
                        UiMessage.With("play.load.decks", LoadStartDecksAsk,
                            ("names", string.Join(", ", StartDeckUrls.Select(deck =>
                                $"'{display.DeckName(deck.Name, true)}'"))))),
                    () =>
                    {
                        isAnswered = true;
                        DeclineStartDecks();
                    },
                    () =>
                    {
                        isAnswered = true;
                        StartLoadStartDecks();
                    },
                    () =>
                    {
                        isAnswered = true;
                        AlwaysLoadStartDecks(game.Id);
                    },
                    () =>
                    {
                        // Escape closes the prompt without an answer; the table is then set up, so hosting may start
                        if (!isAnswered)
                            _isStartingDecks = false;
                    });
            }
            else
                ShowDeckMenu();
        }

        /// <summary>
        /// Offers the start decks once hosting from the lobby has started, so that each player gets their seat's deck.
        /// Hosting on the Internet first signs in and allocates a relay, which can take a while, so there is no time limit.
        /// </summary>
        public void StartDecksOnceHosting()
        {
            Recorder.BeginNew();
            StartCoroutine(StartDecksOnceHostingRoutine());
        }

        private IEnumerator StartDecksOnceHostingRoutine()
        {
            var netManager = CgsNetManager.Instance;
            // Signing in and allocating a relay can take a while; IsStartingHost clears when hosting starts or fails
            while (netManager.IsStartingHost)
                yield return null;
            // The host's player spawns once hosting starts; this ends with the play screen if it never does
            while (netManager.IsOnline && netManager.LocalPlayer == null)
                yield return null;
            // If hosting failed or stopped, the lobby has already reported it; offline start decks would not be this
            // player's seat deck
            if (!netManager.IsOnline)
                yield break;
            if (!AllCardStacks.Any())
                StartDecks();
        }

        private void AlwaysLoadStartDecks(string gameId)
        {
            PlaySettings.SetAlwaysLoadStartDecks(gameId, true);
            StartLoadStartDecks();
        }

        private void DeclineStartDecks()
        {
            _isStartingDecks = false;
            ShowDeckMenu();
        }

        private void StartLoadStartDecks()
        {
            StartCoroutine(LoadStartDecks());
        }

        private IEnumerator LoadStartDecks()
        {
            try
            {
                yield return LoadEachStartDeck();
            }
            finally
            {
                _isStartingDecks = false;
            }
        }

        private IEnumerator LoadEachStartDeck()
        {
            foreach (var deckUrl in StartDeckUrls)
            {
                if (string.IsNullOrEmpty(deckUrl.Name) || !deckUrl.IsAvailable)
                {
                    Debug.Log($"Ignoring deckUrl {deckUrl}");
                    continue;
                }

                var deckFilePath = BuiltInGameContent.DeckPath(CardGameManager.Current, deckUrl.Name, deckUrl.Url?.IsAbsoluteUri == true ? deckUrl.Url.AbsoluteUri : null) ??
                    Path.Combine(CardGameManager.Current.DecksDirectoryPath,
                        deckUrl.Name + "." + CardGameManager.Current.DeckFileType.ToString().ToLowerInvariant());

                if (!File.Exists(deckFilePath))
                {
                    if (!string.IsNullOrEmpty(CardGameManager.Current.AllDecksUrlTxtRoot) &&
                        !string.IsNullOrEmpty(deckUrl.Txt))
                        yield return AuthoredDeckFiles.Download(CardGameManager.Current, deckUrl.Name,
                            CardGameManager.Current.AllDecksUrlTxtRoot + deckUrl.Txt, deckFilePath);
                    else if (deckUrl.Url.IsAbsoluteUri)
                        yield return AuthoredDeckFiles.Download(CardGameManager.Current, deckUrl.Name, deckUrl.Url.AbsoluteUri, deckFilePath);
                    else
                    {
                        Debug.Log($"Empty url for deckUrl {deckUrl}");
                        continue;
                    }
                }

                try
                {
                    var newDeck = UnityDeck.LoadFile(CardGameManager.Current, deckFilePath, deckUrl.Name);
                    DeckLoadMenu.ShowMissingCardsWarning(newDeck);
                    LoadDeck(newDeck);
                }
                catch (Exception e)
                {
                    Debug.LogError(DeckLoadMenu.DeckLoadErrorMessage + e);
                    CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.deck.load", DeckLoadMenu.DeckLoadErrorMessage + e.Message, ("detail", e.Message)));
                }
            }
        }

        private void InputPlayGameMenu(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            if (CardViewer.Instance.PreviewCardModel == null)
                menu.ToggleMenu();
        }

        private void InputPlayHelp(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            ShowPlayHelpMenu();
        }

        [UsedImplicitly]
        public void ShowPlayHelpMenu()
        {
            Helper.Show();
        }

        public void ShowPlaySettingsMenu()
        {
            Settings.Show();
        }

        public void ShowCardsMenu()
        {
            CardSearcher.Show(DisplayResults);
        }

        public void ShowDeckMenu()
        {
            DeckLoader.Show(LoadDeck);
        }

        private void LoadDeck(UnityDeck deck)
        {
            foreach (var card in deck.Cards)
            {
                foreach (var gameBoardCard in CardGameManager.Current.GameBoardCards.Where(boardCard =>
                             card.Id.Equals(boardCard.Card)))
                    CreateGameBoards(gameBoardCard.Boards);
            }

            var extraGroups = deck.GetExtraGroups();
            var extraCards = deck.GetExtraCards();
            var deckCards = deck.Cards.Where(card => !extraCards.Contains(card)).Cast<UnityCard>().ToList();
            deckCards.Shuffle();

            var deckName = !string.IsNullOrEmpty(CardGameManager.Current.GamePlayDeckName)
                ? CardGameManager.Current.GamePlayDeckName
                : deck.Name;
            var deckLabel = GameContentLabel.ForDeck(CardGameManager.Current, deck);
            var extraGroupNames = ExtraGroupNames;
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
            {
                var seatIndex = CgsNetManager.Instance.LocalPlayer.SeatIndex;
                var startingDeckCount = AllCardStacks.ToList().Count;
                if (!TryGetSeatSlotPosition(seatIndex, 0, out var newDeckPosition))
                    newDeckPosition = NewPlayablePosition;
                CgsNetManager.Instance.LocalPlayer.RequestNewDeck(deckName, deckCards, newDeckPosition, false, deckLabel);
                var i = 1;
                foreach (var (stackName, cards) in extraGroups)
                {
                    var slotOffset = 1 + extraGroupNames.IndexOf(stackName);
                    if (slotOffset < 1 || !TryGetSeatSlotPosition(seatIndex, slotOffset, out var position))
                    {
                        position = newDeckPosition +
                                   Vector2.right *
                                   (CardGameManager.PixelsPerInch * i * CardGameManager.Current.CardSize.X +
                                    DeckPositionBuffer);

                        var deckCount = startingDeckCount + i;
                        if (deckCount < CardGameManager.Current.GamePlayDeckPositions.Count)
                        {
                            var targetPosition = CardGameManager.Current.GamePlayDeckPositions[deckCount];
                            position = CardGameManager.PixelsPerInch * new Vector2(targetPosition.X, targetPosition.Y);
                        }
                    }

                    CgsNetManager.Instance.LocalPlayer.RequestNewCardStack(stackName, cards.Cast<UnityCard>().Reverse(),
                        position, CgsNetManager.Instance.LocalPlayer.DefaultRotation, false,
                        GameContentLabel.ForExtraGroup(CardGameManager.Current, stackName));
                    i++;
                }

                CgsNetManager.Instance.LocalPlayer.RequestDecks(i);
            }
            else
            {
                var blockIndex = SoloDeckLoadCount;
                SoloDeckLoadCount++;
                if (!TryGetSeatSlotPosition(blockIndex, 0, out var newDeckPosition))
                    newDeckPosition = NewPlayablePosition;
                List<CardStack> cardStacks = new();
                CurrentDeckStack = CreateCardStack(deckName, deckCards, newDeckPosition, Quaternion.identity, new CardStackCreationOptions { Label = deckLabel });
                cardStacks.Add(CurrentDeckStack);
                var i = 1;
                foreach (var (groupName, cards) in extraGroups)
                {
                    var slotOffset = 1 + extraGroupNames.IndexOf(groupName);
                    if (slotOffset < 1 || !TryGetSeatSlotPosition(blockIndex, slotOffset, out var position))
                    {
                        position = newDeckPosition + Vector2.right *
                            (CardGameManager.PixelsPerInch * i * CardGameManager.Current.CardSize.X);

                        var deckCount = AllCardStacks.ToList().Count;
                        if (deckCount < CardGameManager.Current.GamePlayDeckPositions.Count)
                        {
                            var targetPosition = CardGameManager.Current.GamePlayDeckPositions[deckCount];
                            position = CardGameManager.PixelsPerInch * new Vector2(targetPosition.X, targetPosition.Y);
                        }
                    }

                    var cardStack = CreateCardStack(groupName, cards.Cast<UnityCard>().Reverse().ToList(), position,
                        Quaternion.identity, new CardStackCreationOptions
                        {
                            Label = GameContentLabel.ForExtraGroup(CardGameManager.Current, groupName)
                        });
                    cardStacks.Add(cardStack);
                    i++;
                }

                DecksCallback(cardStacks, blockIndex + 1);
            }
        }

        private void CreateGameBoards(IEnumerable<GameBoard> gameBoards)
        {
            foreach (var gameBoard in gameBoards)
            {
                var size = new Vector2(gameBoard.Size.X, gameBoard.Size.Y);
                var position = new Vector2(gameBoard.OffsetMin.X, gameBoard.OffsetMin.Y) *
                               CardGameManager.PixelsPerInch;
                if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                    CgsNetManager.Instance.LocalPlayer.RequestNewBoard(gameBoard.Id, size, position);
                else
                    CreateBoard(gameBoard.Id, size, position);
            }
        }

        public Board CreateBoard(string gameBoardId, Vector2 size, Vector2 position)
        {
            var board = Instantiate(boardPrefab, playAreaCardZone.transform).GetComponent<Board>();
            if (!string.IsNullOrEmpty(gameBoardId))
                board.GameBoardId = gameBoardId;
            if (!Vector2.zero.Equals(size))
                board.Size = size;
            var rectTransform = (RectTransform)board.transform;
            if (!Vector2.zero.Equals(position))
                rectTransform.localPosition = position;
            board.Position = rectTransform.localPosition;
            return board;
        }

        public CardStack CreateCardStack(string stackName, IReadOnlyList<UnityCard> cards, Vector2 position,
            Quaternion rotation, bool isFaceup, ulong? ownerClientId = null, bool? autoStackCards = null)
        {
            return CreateCardStack(stackName, cards, position, rotation, new CardStackCreationOptions
            {
                IsFaceup = isFaceup, OwnerClientId = ownerClientId, AutoStackCards = autoStackCards
            });
        }

        public CardStack CreateCardStack(string stackName, IReadOnlyList<UnityCard> cards, Vector2 position,
            Quaternion rotation, CardStackCreationOptions options)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            // Loading a deck does not produce a drop event. Resolve overlaps before spawning so
            // the returned stack remains valid for drawing cards and multiplayer deck callbacks.
            if ((options.AutoStackCards ?? PlaySettings.AutoStackCards) && cards != null && cards.Count > 0)
            {
                var existingStack = FindOverlappingStack(position, rotation);
                if (existingStack != null)
                {
                    foreach (var card in cards)
                        existingStack.OwnerInsert(existingStack.Cards.Count, card.Id);
                    return existingStack;
                }
            }

            var cardStack = Instantiate(cardStackPrefab, playAreaCardZone.transform).GetComponent<CardStack>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (options.OwnerClientId.HasValue)
                    cardStack.MyNetworkObject.SpawnWithOwnership(options.OwnerClientId.Value);
                else
                    cardStack.MyNetworkObject.Spawn();
            }

            if (!string.IsNullOrEmpty(stackName))
                cardStack.Name = stackName;
            if (cards != null)
                cardStack.Cards = cards;
            cardStack.SetContentLabel(options.Label);
            GameContentNetwork.Current?.Changed(cardStack);

            cardStack.Position = position;
            cardStack.Rotation = rotation;

            if (options.IsFaceup)
                cardStack.IsTopFaceup = true;

            return cardStack;
        }

        /// <summary>
        /// Finds the stack that takes the cards of a new stack created at this pose, when cards stack automatically.
        /// </summary>
        internal CardStack FindOverlappingStack(Vector2 position, Quaternion rotation)
        {
            playAreaCardZone.GetComponentsInChildren(_cardStacks);
            foreach (var existingStack in _cardStacks)
                if (!existingStack.ToDelete && existingStack.transform.parent == playAreaCardZone.transform &&
                    existingStack.HasCards && OverlapsStack(existingStack, position, rotation))
                    return existingStack;

            return null;
        }

        /// <summary>
        /// Finds what takes the cards when a card joins this card or stack: two cards make a new stack, which merges
        /// into any stack that it overlaps.
        /// </summary>
        internal CgsNetPlayable FindStackingTarget(CgsNetPlayable target)
        {
            var overlappingStack = target is CardModel
                ? FindOverlappingStack(target.SettledLocalPosition, target.Rotation)
                : null;
            return overlappingStack != null ? overlappingStack : target;
        }

        /// <summary>
        /// Shows two cards becoming a stack, or joining the stack that it merges into, and shows the other players.
        /// </summary>
        internal void ShowStacking(CardModel card, CardModel target)
        {
            var result = FindStackingTarget(target);
            var to = CardMotionEnd.Of(result);
            var end = result is CardStack ? CardFlightEnd.OnStack(result) : CardFlightEnd.OnTable(to.Position,
                Quaternion.Euler(0, 0, to.Rotation));
            card.ShowStacking(result, end, to);
            if (result != target)
                target.ShowStacking(result, end, to);
        }

        /// <summary>Shows a new stack at this place joining the stack that it merges into, if any.</summary>
        private void ShowMerging(IReadOnlyList<UnityCard> cards, Vector2 position, Quaternion rotation)
        {
            var stack = PlaySettings.AutoStackCards && cards.Count > 0
                ? FindOverlappingStack(position, rotation)
                : null;
            if (stack == null)
                return;

            var from = CardMotionEnd.OnTable(position, rotation);
            var back = CardFace.Of(cards[^1], true);
            CardFlight.Launch(CardFlightEnd.OnTable(position, rotation), CardFlightEnd.OnStack(stack), back, back);
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.AnnounceMotion(null, from, CardMotionEnd.Of(stack), stack);
        }

        private static bool OverlapsStack(CardStack stack, Vector2 position, Quaternion rotation)
        {
            // Use game dimensions and logical poses: Start may not have sized a newly loaded
            // stack yet, and its visible rotation may still be animating.
            var halfSize = CardGameManager.PixelsPerInch * 0.5f *
                           new Vector2(CardGameManager.Current.CardSize.X, CardGameManager.Current.CardSize.Y);
            var right = (Vector2)(rotation * Vector3.right);
            var up = (Vector2)(rotation * Vector3.up);
            var stackRight = (Vector2)(stack.Rotation * Vector3.right);
            var stackUp = (Vector2)(stack.Rotation * Vector3.up);
            var offset = stack.SettledLocalPosition - position;

            return OverlapsOnAxis(right, offset, halfSize, right, up, stackRight, stackUp) &&
                   OverlapsOnAxis(up, offset, halfSize, right, up, stackRight, stackUp) &&
                   OverlapsOnAxis(stackRight, offset, halfSize, right, up, stackRight, stackUp) &&
                   OverlapsOnAxis(stackUp, offset, halfSize, right, up, stackRight, stackUp);
        }

        private static bool OverlapsOnAxis(Vector2 axis, Vector2 offset, Vector2 halfSize,
            Vector2 right, Vector2 up, Vector2 stackRight, Vector2 stackUp)
        {
            var extent = halfSize.x * (Mathf.Abs(Vector2.Dot(axis, right)) +
                                       Mathf.Abs(Vector2.Dot(axis, stackRight))) +
                         halfSize.y * (Mathf.Abs(Vector2.Dot(axis, up)) +
                                       Mathf.Abs(Vector2.Dot(axis, stackUp)));
            return Mathf.Abs(Vector2.Dot(axis, offset)) < extent;
        }

        public void DecksCallback(IReadOnlyList<CardStack> cardStacks, int playerSeat)
        {
            if (cardStacks != null && cardStacks.Count > 0)
                StartupTimeline.Mark(StartupMilestone.TablePlayable);
            var supportedSeatCount = GetSupportedSeatCount();
            if (supportedSeatCount > 0 && (playerSeat < 1 || playerSeat > supportedSeatCount))
                Debug.LogError(string.Format(InvalidPlayerSeatMessage, playerSeat, supportedSeatCount));

            var decksToCardsToPlay = FindDeckToCardsToPlay(cardStacks, playerSeat);

            var deckPlayCardsAsk = BuildAskForDeckPlayCards(decksToCardsToPlay);
            if (deckPlayCardsAsk != null)
                CardGameManager.Instance.Messenger.Ask(deckPlayCardsAsk, PromptForHand,
                    () => MoveToPlay(decksToCardsToPlay));
            else
                PromptForHand();
        }

        private static int GetSupportedSeatCount()
        {
            var slotsPerPlayer = 1 + ExtraGroupNames.Count;
            var deckPositionCount = CardGameManager.Current.GamePlayDeckPositions.Count;
            return deckPositionCount % slotsPerPlayer == 0 ? deckPositionCount / slotsPerPlayer : 0;
        }

        private static Dictionary<DeckPlayCard, Dictionary<CardStack, List<int>>> FindDeckToCardsToPlay(
            IReadOnlyList<CardStack> cardStacks, int playerSeat)
        {
            var deckToCardsToPlay = new Dictionary<DeckPlayCard, Dictionary<CardStack, List<int>>>();
            var chosenCards = new HashSet<(CardStack, int)>();

            var deckQuery = "playerSeat=" + playerSeat;
            foreach (var deckPlayCard in CardGameManager.Current.DeckPlayCards.Where(deckPlayCard =>
                         string.IsNullOrEmpty(deckPlayCard.DeckQuery) || deckPlayCard.DeckQuery.Equals(deckQuery)))
                deckToCardsToPlay[deckPlayCard] = FindCardsToPlay(deckPlayCard, cardStacks, chosenCards);

            return deckToCardsToPlay;
        }

        private static Dictionary<CardStack, List<int>> FindCardsToPlay(DeckPlayCard deckPlayCard,
            IEnumerable<CardStack> cardStacks, HashSet<(CardStack, int)> chosenCards)
        {
            var cardsToPlay = new Dictionary<CardStack, List<int>>();

            var cardSearchFilters = new CardSearchFilters();
            cardSearchFilters.Parse(deckPlayCard.CardQuery);
            var matchingCards = CardGameManager.Current.FilterCards(cardSearchFilters).ToList();

            foreach (var cardStack in cardStacks)
            {
                var cardIndexes = new List<int>();
                var cards = cardStack.Cards;
                for (var i = 0; i < cards.Count; i++)
                    if (matchingCards.Contains(cards[i]) && cardIndexes.Count == 0 && // Only play the first match
                        !chosenCards.Contains((cardStack, i)))
                        cardIndexes.Add(i);
                chosenCards.UnionWith(cardIndexes.Select(index => (cardStack, index)));
                if (cardIndexes.Any())
                    cardsToPlay[cardStack] = cardIndexes;
            }

            return cardsToPlay;
        }

        private static UiMessage BuildAskForDeckPlayCards(
            Dictionary<DeckPlayCard, Dictionary<CardStack, List<int>>> deckToCardsToPlay)
        {
            var cards = deckToCardsToPlay.Values.SelectMany(stacks => stacks.SelectMany(pair =>
                pair.Value.Select(index => pair.Key.Cards[index]))).ToArray();
            if (cards.Length == 0)
                return null;
            return GameContentMessage.Create(CardGameManager.Current, display =>
            {
                var names = cards.Select(card => "'" + display.CardName(card) + "'").ToArray();
                return UiMessage.With("play.start.cards", "Play " + string.Join(" and ", names) + "?",
                    ("names", string.Join(", ", names)));
            });
        }

        private void MoveToPlay(Dictionary<DeckPlayCard, Dictionary<CardStack, List<int>>> deckToCardsToPlay)
        {
            // All indices are from before any card is removed, so play each stack's cards from its top down
            var playsByStack = deckToCardsToPlay
                .SelectMany(deckPlayCard => deckPlayCard.Value.SelectMany(cardStackToPlay =>
                    cardStackToPlay.Value.Select(index => (Stack: cardStackToPlay.Key, Play: new StackCardPlay
                    {
                        Index = index,
                        CardId = cardStackToPlay.Key.Cards[index].Id,
                        Position = new Vector2(deckPlayCard.Key.Position.X, deckPlayCard.Key.Position.Y) *
                                   CardGameManager.PixelsPerInch,
                        Rotation = deckPlayCard.Key.Rotation
                    }))))
                .GroupBy(play => play.Stack, play => play.Play);
            foreach (var plays in playsByStack)
            {
                var orderedPlays = plays.OrderByDescending(play => play.Index).ToArray();
                if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                    CgsNetManager.Instance.LocalPlayer.RequestPlayStackCards(plays.Key, orderedPlays);
                else
                    PlayStackCards(plays.Key, orderedPlays);
            }

            StartupTimeline.Mark(StartupMilestone.FirstCardAction);
            PromptForHand();
        }

        private void PlayStackCards(CardStack stack, IReadOnlyList<StackCardPlay> plays)
        {
            var from = CardFlightEnd.At(stack.transform);
            var topIndex = stack.IsTopFaceup ? stack.Cards.Count - 1 : -1;
            for (var i = 0; i < plays.Count; i++)
            {
                var play = plays[i];
                var card = CardGameManager.Current.Cards[play.CardId];
                var cardModel = CreateCardAt(card, play.Position, Quaternion.Euler(0, 0, play.Rotation), false,
                    stack.IsDeckShared);
                CardFlight.Launch(from, CardFlightEnd.AtCard(cardModel), CardFace.Of(card, play.Index != topIndex),
                    CardFace.Of(card, cardModel.IsFacedown), CardFlight.GetDelay(i, plays.Count));
                stack.RequestRemoveAt(play.Index);
            }
        }

        /// <summary>
        /// Creates a card at this place on the table, or directly in the row that is there, which also turns the card.
        /// </summary>
        public CardModel CreateCardAt(UnityCard card, Vector2 position, Quaternion rotation, bool isFacedown,
            bool isCardShared, ulong? ownerClientId = null, CardOperation operation = default)
        {
            CardModel cardModel;
            var worldPosition = playAreaCardZone.transform.TransformPoint(position);
            var row = FindCardZoneAt(worldPosition);
            if (row != null)
            {
                isFacedown = row.GetFacedown(card, isFacedown);
                // Without its own rotation for cards, the row leaves the card as it is turned on the table
                rotation = row.DefaultCardRotation != 0
                    ? Quaternion.Euler(0, 0, row.DefaultCardRotation)
                    : Quaternion.Inverse(row.transform.rotation) * playAreaCardZone.transform.rotation * rotation;
                cardModel = CreateCardModel(row.gameObject, card.Id, row.transform.InverseTransformPoint(worldPosition),
                    rotation, isFacedown, isCardShared, new CardModelCreationOptions(row.DefaultAction.ToString(),
                        ownerClientId, row.FindInsertionIndex(worldPosition), operation));
                if (!cardModel.IsSpawned)
                    row.OnAdd(cardModel);
                return cardModel;
            }

            cardModel = CreateCardModel(playAreaCardZone.gameObject, card.Id, position, rotation,
                isFacedown && !card.IsBackFaceCard, isCardShared,
                new CardModelCreationOptions(ownerClientId: ownerClientId, operation: operation));
            if (!cardModel.IsSpawned)
                SetPlayAreaActions(cardModel);
            return cardModel;
        }

        private void PromptForHand()
        {
            if (CardGameManager.Current.GameStartHandCount > 0 && !drawer.HasCards)
                ShowDealer();
        }

        public void ShowDealer()
        {
            Dealer.Show(DealHand);
        }

        private void DealHand()
        {
            drawer.SemiShow();
            DealHand(Dealer.Count);
        }

        public void DealHand(int cardCount)
        {
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null &&
                CgsNetManager.Instance.LocalPlayer.CurrentDeck != null)
                CgsNetManager.Instance.LocalPlayer.RequestDeal(CgsNetManager.Instance.LocalPlayer.CurrentDeck,
                    cardCount);
            else
                DealSoloHand(cardCount);
        }

        private void DealSoloHand(int cardCount)
        {
            if (CurrentDeckStack == null)
                return;

            // The deck is gone once it is empty
            var from = CardFlightEnd.At(CurrentDeckStack.transform);
            var isFacedown = !CurrentDeckStack.IsTopFaceup;
            AddCardsToHand(PopSoloDeckCards(cardCount), from, isFacedown);
        }

        /// <summary>Adds the cards to the hand, and shows them moving there one after another.</summary>
        public void AddCardsToHand(IReadOnlyList<UnityCard> cards, CardFlightEnd from, bool isFromFacedown)
        {
            drawer.SelectTab(0);
            for (var i = 0; i < cards.Count; i++)
            {
                var cardModel = drawer.AddCard(cards[i]);
                CardFlight.Launch(from, CardFlightEnd.AtCard(cardModel), CardFace.Of(cards[i], isFromFacedown),
                    CardFace.Of(cards[i], false), CardFlight.GetDelay(i, cards.Count));
            }

            if (cards.Count > 0)
                StartupTimeline.Mark(StartupMilestone.FirstCardAction);
        }

        /// <summary>Shows cards moving to the hand one after another as the server adds them there.</summary>
        public void ShowDealtCards(IReadOnlyList<UnityCard> cards, CardFlightEnd from, bool isFromFacedown)
        {
            for (var i = 0; i < cards.Count; i++)
                drawer.ExpectCard(cards[i].Id, from, CardFace.Of(cards[i], isFromFacedown),
                    CardFlight.GetDelay(i, cards.Count));
            drawer.SelectTab(0);

            if (cards.Count > 0)
                StartupTimeline.Mark(StartupMilestone.FirstCardAction);
        }

        private IReadOnlyList<UnityCard> PopSoloDeckCards(int count)
        {
            var cards = new List<UnityCard>();
            for (var i = 0; i < count && CurrentDeckStack.Cards.Count > 0; i++)
                cards.Add(CardGameManager.Current.Cards[CurrentDeckStack.OwnerPopCard()]);
            return cards;
        }

        public void ShowMoveMenu(CardModel cardModel)
        {
            Mover.Show(cardModel);
        }

        public void ShowMoveMenu(CardStack cardStack)
        {
            if (cardStack == null)
            {
                Debug.LogWarning("Ignoring move request since there is no card stack to move from.");
                return;
            }

            Mover.Show(cardStack);
        }

        public void AddCard(Card card)
        {
            AddCard(card, false);
        }

        /// <returns>The new card, or null if the server creates it.</returns>
        public CardModel AddCard(Card card, bool isFacedown)
        {
            isFacedown = isFacedown && !card.IsBackFaceCard;

            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewCard(card.Id, Vector2.zero, Quaternion.identity,
                    isFacedown, SharePreference.Share == CardGameManager.Current.DeckSharePreference);
            else
            {
                StartupTimeline.Mark(StartupMilestone.FirstCardAction);
                return CreateCardAt((UnityCard)card, Vector2.zero, Quaternion.identity, isFacedown,
                    SharePreference.Share == CardGameManager.Current.DeckSharePreference);
            }

            return null;
        }

        private static void AddCardToPlayArea(CardZone cardZone, CardModel cardModel)
        {
            if (cardModel == null)
                return;

            StartupTimeline.Mark(StartupMilestone.FirstCardAction);

            if (cardModel.IsFacedown && cardModel.Value.IsBackFaceCard)
                cardModel.IsFacedown = false;

            // A card added over a card zone moves into that zone, which then applies its own add actions
            if (cardModel.MoveToOverlappingCardZone())
                return;
            if (CgsNetManager.Instance.IsOnline && !cardModel.IsSpawned)
                CgsNetManager.Instance.LocalPlayer.MoveCardToServer(cardZone, cardModel);
            else
                SetPlayAreaActions(cardModel);
        }

        public static void SetPlayAreaActions(CardModel cardModel)
        {
            cardModel.DefaultAction =
                CardActionPanel.CardActionDictionary[CardGameManager.Current.GameDefaultCardAction];
            cardModel.SecondaryDragAction = cardModel.Rotate;
        }

        private void DisplayResults(string filters, List<UnityCard> cards)
        {
            var position = Vector2.left * (CardGameManager.PixelsPerInch * CardGameManager.Current.CardSize.X);
            ShowMerging(cards, position, Quaternion.identity);
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewCardStack(filters, cards, position, Quaternion.identity,
                    false);
            else
                CreateCardStack(filters, cards, position, Quaternion.identity, false);
        }

        public CardModel CreateCardModel(GameObject container, string cardId, Vector3 position, Quaternion rotation,
            bool isFacedown, bool isCardShared, CardModelCreationOptions options = default)
        {
            if (container == null)
                container = playAreaCardZone.gameObject;
            var cardModel = Instantiate(cardModelPrefab, position, rotation, container.transform)
                .GetComponent<CardModel>();
            cardModel.Operation = options.Operation;
            if (CgsNetManager.Instance.IsOnline)
            {
                if (options.OwnerClientId.HasValue)
                    cardModel.MyNetworkObject.SpawnWithOwnership(options.OwnerClientId.Value);
                else
                    cardModel.MyNetworkObject.Spawn();
            }

            cardModel.Value = CardGameManager.Current.Cards[cardId];
            cardModel.Container = container;
            cardModel.Position = position;
            cardModel.Rotation = rotation;
            if (options.SiblingIndex is >= 0)
                cardModel.SiblingIndex = options.SiblingIndex.Value;
            cardModel.IsCardShared = isCardShared;
            cardModel.IsFacedown = isFacedown;
            if (!string.IsNullOrEmpty(options.DefaultAction) &&
                Enum.TryParse<CardAction>(options.DefaultAction, out var cardAction))
                cardModel.DefaultAction = CardActionPanel.CardActionDictionary[cardAction];

            // An RPC can only be sent once spawned; a solo table that is not hosted yet hides it locally
            if (cardModel.IsSpawned)
                cardModel.HideHighlightClientRpc();
            else
                cardModel.HighlightMode = HighlightMode.Off;

            return cardModel;
        }

        public void CreateDefaultDie()
        {
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewDie(Vector2.zero,
                    CgsNetManager.Instance.LocalPlayer.DefaultRotation, PlaySettings.DieFaceCount, Die.DefaultValue,
                    new Vector3(Color.white.r, Color.white.g, Color.white.b));
            else
                CreateDie(Vector2.zero, Quaternion.identity, PlaySettings.DieFaceCount, Die.DefaultValue, Color.white);
        }

        public Die CreateDie(Vector2 position, Quaternion rotation, int max, int value, Color color,
            ulong? ownerClientId = null)
        {
            var die = Instantiate(diePrefab, playAreaCardZone.transform).GetOrAddComponent<Die>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (ownerClientId.HasValue)
                    die.MyNetworkObject.SpawnWithOwnership(ownerClientId.Value);
                else
                    die.MyNetworkObject.Spawn();
            }

            die.Position = position;
            die.Rotation = rotation;
            die.Max = max;
            die.Value = value;
            die.DieColor = color;

            return die;
        }

        public void CreateDefaultCounter()
        {
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewCounter(Vector2.zero,
                    CgsNetManager.Instance.LocalPlayer.DefaultRotation, Counter.DefaultValue, Vector3.one);
            else
                CreateCounter(Vector2.zero, Quaternion.identity, Counter.DefaultValue, Color.white);
        }

        public Counter CreateCounter(Vector2 position, Quaternion rotation, int value, Color color,
            ulong? ownerClientId = null)
        {
            var counter = Instantiate(counterPrefab, playAreaCardZone.transform).GetOrAddComponent<Counter>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (ownerClientId.HasValue)
                    counter.MyNetworkObject.SpawnWithOwnership(ownerClientId.Value);
                else
                    counter.MyNetworkObject.Spawn();
            }

            counter.Position = position;
            counter.Rotation = rotation;
            counter.Value = value;
            counter.CounterColor = color;

            return counter;
        }

        private void CreateZones()
        {
            foreach (var gamePlayZone in CardGameManager.Current.GamePlayZones)
                CreateZone(gamePlayZone);
        }

        // Zones created before the network session starts (ResetPlayArea runs at scene load, before hosting begins)
        // are local-only, so the host must spawn them when it starts hosting
        public void SpawnUnspawnedZones()
        {
            foreach (var cardZone in AllCardZones)
                if (cardZone != playAreaCardZone && !cardZone.IsSpawned && cardZone.MyNetworkObject != null)
                    cardZone.MyNetworkObject.Spawn();

            foreach (var diceZone in playAreaCardZone.GetComponentsInChildren<DiceZone>())
                if (!diceZone.IsSpawned && diceZone.MyNetworkObject != null)
                    diceZone.MyNetworkObject.Spawn();
        }

        /// <summary>
        /// Spawns the table objects that were created before hosting started, such as the start decks and any cards,
        /// dice, and counters already moved onto the table, so that players who join see the same table.
        /// Only the host calls this, as it starts hosting.
        /// </summary>
        /// <returns>The card stacks that were spawned.</returns>
        public IReadOnlyList<CardStack> SpawnLocalTable()
        {
            SpawnUnspawnedZones();

            // Zones were spawned first, so cards in a zone keep their zone. The rest are spawned from the bottom up, so
            // that what is on top of something else also is for the players who join.
            var pieces = playAreaCardZone.GetComponentsInChildren<CgsNetPlayable>().Where(playable =>
                playable is Board or CardStack or CardModel or Die or Counter && IsLocalOnly(playable)).ToList();
            foreach (var piece in pieces)
                piece.SpawnWithLocalState();

            return pieces.OfType<CardStack>().ToList();
        }

        private static bool IsLocalOnly(CgsNetPlayable playable) =>
            playable != null && !playable.IsSpawned && !playable.ToDelete && playable.MyNetworkObject != null;

        // A joining client's locally-created zones are superseded by the host's spawned zones
        public void DestroyUnspawnedZones()
        {
            foreach (var cardZone in AllCardZones)
                if (cardZone != playAreaCardZone && !cardZone.IsSpawned)
                    Destroy(cardZone.gameObject);

            foreach (var diceZone in playAreaCardZone.GetComponentsInChildren<DiceZone>())
                if (!diceZone.IsSpawned)
                    Destroy(diceZone.gameObject);
        }

        private void CreateZone(GamePlayZone gamePlayZone)
        {
            var cardAction = gamePlayZone.DefaultCardAction ?? CardGameManager.Current.GameDefaultCardAction;
            var zone = new GamePlayZoneParams
            {
                Type = gamePlayZone.Type.ToString(),
                Name = gamePlayZone.Name,
                Position = CardGameManager.PixelsPerInch *
                           new Vector2(gamePlayZone.Position.X, gamePlayZone.Position.Y),
                Rotation = Quaternion.Euler(0, 0, gamePlayZone.Rotation),
                Size = CardGameManager.PixelsPerInch *
                       new Vector2(gamePlayZone.Size.X, gamePlayZone.Size.Y),
                Face = gamePlayZone.Face.ToString(),
                Action = cardAction.ToString(),
                DefaultCardRotation = gamePlayZone.DefaultCardRotation
            };

            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestNewZone(zone);
            else
                CreateZone(zone);
        }

        public CgsNetPlayable CreateZone(GamePlayZoneParams zone, ulong? ownerClientId = null)
        {
            if (Enum.TryParse(zone.Type, true, out GamePlayZoneType gamePlayZoneType))
            {
                CgsNetPlayable playable = gamePlayZoneType switch
                {
                    GamePlayZoneType.Area => CreateAreaZone(zone.Position, zone.Rotation),
                    GamePlayZoneType.Dice => CreateDiceZone(zone.Position, zone.Rotation, ownerClientId),
                    GamePlayZoneType.Horizontal => CreateHorizontalZone(zone.Position, zone.Rotation, ownerClientId),
                    GamePlayZoneType.Vertical => CreateVerticalZone(zone.Position, zone.Rotation, ownerClientId),
                    _ => CreateAreaZone(zone.Position, zone.Rotation)
                };

                playable.Position = zone.Position;
                playable.Rotation = zone.Rotation;
                playable.Size = zone.Size;

                if (playable is not CardZone cardZone)
                    return playable;

                cardZone.Name = zone.Name;
                if (Enum.TryParse(zone.Face, true, out FacePreference facePreference))
                    cardZone.DefaultFace = facePreference;
                if (Enum.TryParse(zone.Action, true, out CardAction cardAction))
                    cardZone.DefaultAction = cardAction;
                cardZone.DefaultCardRotation = zone.DefaultCardRotation;

                return playable;
            }

            Debug.LogError($"CreateZone failed to parse gamePlayZoneType: {zone.Type}");
            return null;
        }

#pragma warning disable S2325
        // ReSharper disable once MemberCanBeMadeStatic.Local
        private CardZone CreateAreaZone(Vector2 position, Quaternion rotation)
#pragma warning restore S2325
        {
            Debug.LogWarning($"CreateAreaZone position: {position}, rotation: {rotation}");
            return null;
        }

        private DiceZone CreateDiceZone(Vector2 position, Quaternion rotation, ulong? ownerClientId = null)
        {
            var diceZone = Instantiate(diceZonePrefab, position, rotation, playAreaCardZone.transform)
                .GetOrAddComponent<DiceZone>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (ownerClientId.HasValue)
                    diceZone.MyNetworkObject.SpawnWithOwnership(ownerClientId.Value);
                else
                    diceZone.MyNetworkObject.Spawn();
            }
            return diceZone;
        }

        private CardZone CreateHorizontalZone(Vector2 position, Quaternion rotation, ulong? ownerClientId = null)
        {
            var cardZone = Instantiate(horizontalCardZonePrefab, position, rotation, playAreaCardZone.transform)
                .GetOrAddComponent<CardZone>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (ownerClientId.HasValue)
                    cardZone.MyNetworkObject.SpawnWithOwnership(ownerClientId.Value);
                else
                    cardZone.MyNetworkObject.Spawn();
            }
            cardZone.Type = CardZoneType.Horizontal;
            return cardZone;
        }

        private CardZone CreateVerticalZone(Vector2 position, Quaternion rotation, ulong? ownerClientId = null)
        {
            var cardZone = Instantiate(verticalCardZonePrefab, position, rotation, playAreaCardZone.transform)
                .GetComponent<CardZone>();
            if (CgsNetManager.Instance.IsOnline)
            {
                if (ownerClientId.HasValue)
                    cardZone.MyNetworkObject.SpawnWithOwnership(ownerClientId.Value);
                else
                    cardZone.MyNetworkObject.Spawn();
            }
            cardZone.Type = CardZoneType.Vertical;
            return cardZone;
        }

        public void OnDrop(CardModel cardModel)
        {
            AddCardToPlayArea(playAreaCardZone, cardModel);
        }

        [UsedImplicitly]
        public void FocusPlayArea()
        {
            foreach (var stackViewer in AllCardStacks.Select(stack => stack.Viewer).Where(v => v != null && !v.IsNew))
                stackViewer.Close();
        }

        private void InputCancel(InputAction.CallbackContext context)
        {
            if (IsBlocked)
                return;

            var isAnyStackViewer = AllCardStacks.Select(stack => stack.Viewer).Any(v => v != null && !v.IsNew);
            if (isAnyStackViewer)
                FocusPlayArea();
            else if (menu.Panels.activeSelf)
                menu.ToggleMenu();
            else
#if CGS_SINGLEPLAYER
                menu.ToggleFullscreen();
#else
                PromptBackToMainMenu();
#endif
        }

        [UsedImplicitly]
        public void PromptBackToMainMenu()
        {
            CardGameManager.Instance.Messenger.Prompt(new UiMessage("play.back", MainMenuPrompt), BackToMainMenu);
        }

        [UsedImplicitly]
        public void PromptRestart()
        {
            CardGameManager.Instance.Messenger.Prompt(new UiMessage("play.restart", RestartPrompt), Restart);
        }

        [UsedImplicitly]
        public void BackToMainMenu()
        {
            StopNetworking();
            SceneManager.LoadScene(Tags.MainMenuSceneIndex);
        }

        private void StopNetworking()
        {
            Recorder.Close();
            if (CgsNetManager.Instance != null)
                CgsNetManager.Instance.Stop();
        }

        protected void OnDisable()
        {
            CardViewer.Create = null;
            CardViewer.Created = null;
            PlayableViewer.Create = null;
            StopNetworking();
            EndCardMovement();

            InputSystem.actions.FindAction(Tags.PlayGameMenu).performed -= InputPlayGameMenu;
            InputSystem.actions.FindAction(Tags.PlayGameHelp).performed -= InputPlayHelp;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }

        protected void OnDestroy()
        {
            // Other screens check Instance; it must not keep pointing at a Play screen that has closed
            if (Instance == this)
                Instance = null;
        }
    }
}
