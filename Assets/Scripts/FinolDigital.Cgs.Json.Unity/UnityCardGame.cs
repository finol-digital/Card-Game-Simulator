/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityExtensionMethods;
using Object = UnityEngine.Object;

// The version that Unity gives assemblies by default
[assembly: System.Reflection.AssemblyVersion("0.0.0.0")]

namespace FinolDigital.Cgs.Json.Unity
{
    public enum GameDownloadStage
    {
        None, Specification, Banner, CardBack, CardBacks, Playmat, Boards, Decks, DeckProgress, Sets, Cards, Complete
    }

    public delegate void LoadJTokenDelegate(JToken jToken, string defaultValue);

    public delegate IEnumerator CardGameCoroutineDelegate(UnityCardGame cardGame);

    [NoAutoStaticsCleanup]
    public class UnityCardGame : CardGame
    {
        private static readonly Regex JsonLineBreakRegex = new(@"\[br\]|<br\s*/?>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex CardImageUrlPropertyRegex = new(@"\{(?<property>[\w\.\[\d\]\.]+)\}",
            RegexOptions.Compiled);

        private static readonly HashSet<string> CardImageUrlKeywords = new()
            {"cardId", "cardName", "cardSet", "cardImageFileType"};

        public static readonly UnityCardGame UnityInvalid = new(null);

        public static string GamesImportPath => Path.Combine(Application.temporaryCachePath, "cgsGamesImport");
#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
        public static string GamesDirectoryPath => Path.Combine(PreviewProfile.DataPath, "games");
#else
        public static string GamesDirectoryPath => Path.Combine(Application.persistentDataPath, "games");
#endif
        public static string GamesExportPath => GamesDirectoryPath + "Export";

        /// <summary>Saved sessions are not in the games folder, because a game's folder is exported and replaced.</summary>
#if UNITY_EDITOR || (CGS_DEMO && UNITY_STANDALONE_OSX)
        public static string SessionsRootPath => Path.Combine(PreviewProfile.DataPath, "sessions");
#else
        public static string SessionsRootPath => Path.Combine(Application.persistentDataPath, "sessions");
#endif

        /// <summary>Where the sessions of this game are saved.</summary>
        public string SessionsDirectoryPath => Path.Combine(SessionsRootPath, UnityFileMethods.GetSafeFileName(Id));

        public string GameDirectoryPath => Path.Combine(GamesDirectoryPath, UnityFileMethods.GetSafeFileName(Id));

        public string GameBackupFilePath => Path.Combine(GameDirectoryPath,
            UnityFileMethods.GetSafeFileName(Name) + UnityFileMethods.JsonExtension);

        public string GameFilePath => GameDirectoryPath + "/cgs.json";

        public string CardsFilePath => GameDirectoryPath + "/AllCards.json";
        public string DecksFilePath => GameDirectoryPath + "/AllDecks.json";
        public string SetsFilePath => GameDirectoryPath + "/AllSets.json";

        public string BannerImageFilePath => GameDirectoryPath + "/Banner." +
                                             UnityFileMethods.GetSafeFileName(BannerImageFileType);

        public string CardBackImageFilePath => GameDirectoryPath + "/CardBack." +
                                               UnityFileMethods.GetSafeFileName(CardBackImageFileType);

        public string PlayMatImageFilePath => GameDirectoryPath + "/PlayMat." +
                                              UnityFileMethods.GetSafeFileName(PlayMatImageFileType);

        public string BacksDirectoryPath => GameDirectoryPath + "/backs";
        public string DecksDirectoryPath => GameDirectoryPath + "/decks";
        public string GameBoardsDirectoryPath => GameDirectoryPath + "/boards";
        public string SetsDirectoryPath => GameDirectoryPath + "/sets";

        public float CardAspectRatio => CardSize.Y > 0 ? Mathf.Abs(CardSize.X / CardSize.Y) : 0.715f;
        public IReadOnlyDictionary<string, UnityCard> Cards => LoadedCards;
        public IReadOnlyDictionary<string, Set> Sets => LoadedSets;

        public bool IsUploaded => CgsGamesLink != null && CgsGamesLink.IsWellFormedOriginalString()
                                  || AutoUpdateUrl != null && AutoUpdateUrl.IsWellFormedOriginalString();

        public MonoBehaviour CoroutineRunner { get; set; }

        public bool HasReadProperties { get; private set; }

        /// <summary>The banner and card back shown in game selection have been decoded.</summary>
        public bool HasPreviewImages { get; private set; }

#if UNITY_EDITOR || CGS_DEMO
        // A completed load may still be showing the shared fallback sprites.
        [JsonIgnore] public bool HasDecodedPreviewArtwork =>
            HasPreviewImages && _bannerImageSprite != null && _cardBackImageSprite != null;
#endif

        [JsonIgnore] public long DefinitionGeneration { get; private set; }
        public event Action<UnityCardGame> DefinitionChanged;
        [JsonIgnore] public LocalizationOrigin DefinitionOrigin { get; private set; }
        [JsonIgnore] public long ContentGeneration { get; private set; }
        public event Action<UnityCardGame> ContentChanged;

        internal void NotifyContentChanged()
        {
            ContentGeneration++;
            ContentChanged?.Invoke(this);
        }

        public bool IsDownloading
        {
            get => _isDownloading;
            private set
            {
                _isDownloading = value;
                Debug.Log("Download " + (_isDownloading ? "Start" : "End"));
            }
        }

        private bool _isDownloading;

        public float DownloadProgress { get; private set; }

        public string DownloadStatus
        {
            get => _downloadStatus;
            private set
            {
                _downloadStatus = value;
                Debug.Log(_downloadStatus);
            }
        }

        private string _downloadStatus = "N / A";

        [JsonIgnore] public GameDownloadStage DownloadStage { get; private set; }
        [JsonIgnore] public int DownloadItemCount { get; private set; }
        [JsonIgnore] public int DownloadItemTotal { get; private set; }

        private void SetDownloadStatus(GameDownloadStage stage, string diagnostic, int count = 0, int total = 0)
        {
            DownloadStage = stage;
            DownloadItemCount = count;
            DownloadItemTotal = total;
            DownloadStatus = diagnostic;
        }

        public bool HasDownloaded { get; private set; }
        public bool IsLoading { get; private set; }

        /// <summary>How much of the running load has finished, from 0 to 1, as shown in loading progress.</summary>
        public float ContentLoadProgress { get; private set; }

        public bool HasLoaded { get; private set; }
        public string Error { get; private set; }

        public HashSet<string> CardNames { get; } = new();

        protected Dictionary<string, UnityCard> LoadedCards { get; } = new();

        protected Dictionary<string, Set> LoadedSets { get; } = new(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> _warnedCardImageUrlProperties = new();

        public Sprite BannerImageSprite
        {
            // The built-in default is shared and must never be destroyed, so it is not kept in _bannerImageSprite
            get => _bannerImageSprite != null ? _bannerImageSprite : DefaultBannerImageSprite;
            private set
            {
                if (_bannerImageSprite != null)
                {
                    Object.Destroy(_bannerImageSprite.texture);
                    Object.Destroy(_bannerImageSprite);
                }

                _bannerImageSprite = value;
            }
        }

        private Sprite _bannerImageSprite;

        private static Sprite DefaultBannerImageSprite
        {
            get
            {
                if (_defaultBannerImageSprite == null)
                    _defaultBannerImageSprite = Resources.Load<Sprite>("Banner");
                return _defaultBannerImageSprite;
            }
        }

        private static Sprite _defaultBannerImageSprite;

        public Sprite CardBackImageSprite
        {
            // The built-in default is shared and must never be destroyed, so it is not kept in _cardBackImageSprite
            get => _cardBackImageSprite != null ? _cardBackImageSprite : DefaultCardBackImageSprite;
            private set
            {
                if (_cardBackImageSprite != null)
                {
                    Object.Destroy(_cardBackImageSprite.texture);
                    Object.Destroy(_cardBackImageSprite);
                }

                _cardBackImageSprite = value;
            }
        }

        public Dictionary<string, Sprite> CardBackFaceImageSprites { get; } = new();

        private Sprite _cardBackImageSprite;

        private static Sprite DefaultCardBackImageSprite
        {
            get
            {
                if (_defaultCardBackImageSprite == null)
                    _defaultCardBackImageSprite = Resources.Load<Sprite>("CardBack");
                return _defaultCardBackImageSprite;
            }
        }

        private static Sprite _defaultCardBackImageSprite;

        // The file version that each sprite was decoded from. A load decodes a file again only once it has changed,
        // because replacing a sprite destroys it while game selection may still be showing it.
        private (string Path, DateTime WriteTimeUtc) _bannerImageFile;
        private (string Path, DateTime WriteTimeUtc) _cardBackImageFile;

        private static (string Path, DateTime WriteTimeUtc) FileVersion(string path) =>
            (path, File.GetLastWriteTimeUtc(path));

        private static bool HasChanged(string path, (string Path, DateTime WriteTimeUtc) decoded) =>
            File.Exists(path) && FileVersion(path) != decoded;

        public Sprite PlayMatImageSprite
        {
            get
            {
                if (_playMatImageSprite == null)
                    _playMatImageSprite = Resources.Load<Sprite>("PlayMat");
                return _playMatImageSprite;
            }
            private set
            {
                if (_playMatImageSprite != null && _hasPlayMatImage)
                {
                    Object.Destroy(_playMatImageSprite.texture);
                    Object.Destroy(_playMatImageSprite);
                }

                _hasPlayMatImage = true;
                _playMatImageSprite = value;
            }
        }

        private Sprite _playMatImageSprite;
        private bool _hasPlayMatImage;

        public UnityCardGame(MonoBehaviour coroutineRunner, string id = DefaultName, string autoUpdateUrl = "")
            : base(id, autoUpdateUrl)
        {
            CoroutineRunner = coroutineRunner;
        }

        public void ClearDefinitionLists()
        {
            CardBackFaceImageUrls.Clear();
            CardProperties.Clear();
            _warnedCardImageUrlProperties.Clear();
            DeckPlayCards.Clear();
            DeckUrls.Clear();
            Enums.Clear();
            Extras.Clear();
            GameBoardCards.Clear();
            GameBoardUrls.Clear();
            GamePlayDeckPositions.Clear();
            GamePlayZones.Clear();
            GameStartDecks.Clear();
        }

        public void ReadProperties() => ReadProperties(true);

        /// <param name="loadPreviewImages">Decodes the banner and card back now. Startup passes false and decodes them
        /// later, so that reading every installed game does not delay the first frame.</param>
        public void ReadProperties(bool loadPreviewImages)
        {
            string movedFrom = null;
            string movedTo = null;
            try
            {
                // We need to read the cgs.json file, but reading it can cause *Game:ID* to change, so account for that
                var gameDirectoryPath = GameDirectoryPath;
                var sessionsDirectoryPath = SessionsDirectoryPath;
                var gameFilePath = GameFilePath;
                if (!File.Exists(gameFilePath))
                    gameFilePath = GameBackupFilePath;

                // Clone configuration only. Never let a failed PopulateObject mutate the
                // installed definition, its collections, or the loaded gameplay objects.
                var staged = StageDefinition(gameFilePath);

                if (!gameDirectoryPath.Equals(staged.GameDirectoryPath) && Directory.Exists(gameDirectoryPath) &&
                    !Directory.Exists(staged.GameDirectoryPath))
                {
                    LocalizationCache.Invalidate(gameDirectoryPath);
                    Directory.Move(gameDirectoryPath, staged.GameDirectoryPath);
                    movedFrom = gameDirectoryPath;
                    movedTo = staged.GameDirectoryPath;
                    gameFilePath = Path.Combine(movedTo, Path.GetFileName(gameFilePath));
                }

                if (!gameFilePath.Equals(staged.GameFilePath) && File.Exists(gameFilePath) && !File.Exists(staged.GameFilePath))
                    File.Copy(gameFilePath, staged.GameFilePath, true);

                // CardGame's JSON contract consists of configuration auto-properties.
                // Copy the validated values without reparsing or touching runtime data.
                var contract = (JsonObjectContract)new DefaultContractResolver().ResolveContract(typeof(CardGame));
                foreach (var provider in contract.Properties.Where(property => !property.Ignored && property.Writable)
                             .Select(property => property.ValueProvider))
                    // ReSharper disable once PossibleNullReferenceException - Writable properties have a provider
                    provider.SetValue(this, provider.GetValue(staged));
                LocalizationSpecified = staged.LocalizationSpecified;
                RefreshId();
                _warnedCardImageUrlProperties.Clear();
                DefinitionOrigin = LocalizationFiles.ReadDefinitionOrigin(GameDirectoryPath, GameFilePath);
                DefinitionGeneration++;
                HasReadProperties = true;
                if (movedFrom != null)
                    MoveSessions(sessionsDirectoryPath, SessionsDirectoryPath);
            }
            catch (Exception e)
            {
                if (movedFrom != null && Directory.Exists(movedTo) && !Directory.Exists(movedFrom))
                {
                    try
                    {
                        Directory.Move(movedTo, movedFrom);
                    }
                    catch (Exception rollbackError)
                    {
                        Error += rollbackError.Message + Environment.NewLine;
                    }
                }

                Error += e.Message + e.StackTrace + Environment.NewLine;
                HasReadProperties = false;
                return;
            }

            try
            {
                BuiltInGameContent.EnsureDecks(this);
            }
            catch (Exception error)
            {
                Debug.LogWarning("Built-in authored decks unavailable: " + error.Message);
            }

            // These could be shown before the game is selected
            if (loadPreviewImages)
                LoadPreviewImages();
            else
                HasPreviewImages = false;

            var definitionChanged = DefinitionChanged;
            if (definitionChanged == null)
                return;
            foreach (var handler in definitionChanged.GetInvocationList().Cast<Action<UnityCardGame>>())
            {
                try
                {
                    handler(this);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("Game-content presentation refresh failed: " + e.Message);
                }
            }
        }

        // The sessions follow their game when its id changes; failing to move them does not stop the game from loading
        private static void MoveSessions(string from, string to)
        {
            try
            {
                if (!Directory.Exists(from) || from == to)
                    return;
                if (!Directory.Exists(to))
                {
                    Directory.Move(from, to);
                    return;
                }

                // Each session has an ID of its own, so only a copy of the same session can already be there
                var existing = Directory.GetFiles(to).Select(SessionOf).ToHashSet();
                foreach (var file in Directory.GetFiles(from).Where(file => !existing.Contains(SessionOf(file))))
                    File.Move(file, Path.Combine(to, Path.GetFileName(file)));
                if (!Directory.EnumerateFileSystemEntries(from).Any())
                    Directory.Delete(from);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Saved sessions could not be moved: " + e.Message);
            }
        }

        // A session has several files, such as id.a.json
        private static string SessionOf(string file) => Path.GetFileName(file).Split('.')[0];

        /// <summary>Decodes the banner and card back now.</summary>
        public void LoadPreviewImages()
        {
            try
            {
                DecodePreviewImages();
            }
            catch (Exception e)
            {
                // Optional artwork cannot roll back a successfully installed definition.
                Error += e.Message + e.StackTrace + Environment.NewLine;
            }
        }

        /// <summary>
        /// Decodes the banner and card back whose files have changed since they were last decoded. A file that fails to
        /// decode keeps the current sprite and is tried again by the next load.
        /// </summary>
        private void DecodePreviewImages()
        {
            if (HasChanged(BannerImageFilePath, _bannerImageFile))
            {
                var bannerFile = FileVersion(BannerImageFilePath);
                var bannerSprite = UnityFileMethods.CreateSprite(BannerImageFilePath);
                if (bannerSprite != null)
                {
                    BannerImageSprite = bannerSprite;
                    _bannerImageFile = bannerFile;
                }
            }

            if (HasChanged(CardBackImageFilePath, _cardBackImageFile))
            {
                var cardBackFile = FileVersion(CardBackImageFilePath);
                var cardBackSprite = UnityFileMethods.CreateSprite(CardBackImageFilePath);
                if (cardBackSprite != null)
                {
                    CardBackImageSprite = cardBackSprite;
                    _cardBackImageFile = cardBackFile;
                }
            }

            HasPreviewImages = true;
        }

        /// <summary>
        /// Decodes the banner and card back over several frames, unless another load decodes them first: sprites already
        /// shown are never replaced from here.
        /// </summary>
        public IEnumerator LoadPreviewImagesAsync()
        {
            Sprite bannerSprite = null;
            var bannerFile = FileVersion(BannerImageFilePath);
            if (HasChanged(BannerImageFilePath, _bannerImageFile))
                yield return UnityFileMethods.CreateSpriteFromFileAsync(BannerImageFilePath,
                    output => bannerSprite = output);

            Sprite cardBackSprite = null;
            var cardBackFile = FileVersion(CardBackImageFilePath);
            if (!HasPreviewImages && HasChanged(CardBackImageFilePath, _cardBackImageFile))
                yield return UnityFileMethods.CreateSpriteFromFileAsync(CardBackImageFilePath,
                    output => cardBackSprite = output);

            if (HasPreviewImages)
            {
                DestroySprite(bannerSprite);
                DestroySprite(cardBackSprite);
                yield break;
            }

            if (bannerSprite != null)
            {
                BannerImageSprite = bannerSprite;
                _bannerImageFile = bannerFile;
            }

            if (cardBackSprite != null)
            {
                CardBackImageSprite = cardBackSprite;
                _cardBackImageFile = cardBackFile;
            }

            HasPreviewImages = true;
        }

        private static void DestroySprite(Sprite sprite)
        {
            if (sprite == null)
                return;
            Object.Destroy(sprite.texture);
            Object.Destroy(sprite);
        }

        private UnityCardGame StageDefinition(string filePath)
        {
            var staged = new UnityCardGame(null, Id);
            JsonConvert.PopulateObject(JsonConvert.SerializeObject(this), staged);
            staged.ClearDefinitionLists();
            staged.Localization = null;
            var authoredJson = File.ReadAllText(filePath);
            JsonConvert.PopulateObject(authoredJson, staged);
            BuiltInGameContent.ApplyCatalog(staged, JObject.Parse(authoredJson));
            staged.RefreshId();
            return staged;
        }

        // Validate before replacing the installed document. Optional localization
        // metadata failures preserve base-game availability with an unknown origin.
        public bool InstallDownloadedDefinition(string downloadedPath, FileDownloadResult result)
        {
            if (result == null || !result.Succeeded)
                return false;
            try
            {
                var staged = StageDefinition(downloadedPath);
                var hasOriginRecord = File.Exists(Path.Combine(GameDirectoryPath, "localization", "state.json"));
                if ((staged.Localization != null || hasOriginRecord) &&
                    !LocalizationFiles.RecordDefinitionOrigin(GameDirectoryPath, downloadedPath, result))
                    LocalizationFiles.RecordUnavailableOrigin(GameDirectoryPath, downloadedPath);
                if (File.Exists(GameFilePath))
                    File.Replace(downloadedPath, GameFilePath, null);
                else
                    File.Move(downloadedPath, GameFilePath);
                return true;
            }
            catch (Exception error)
            {
                Debug.LogWarning("Could not install downloaded game definition: " + error.Message);
                return false;
            }
        }

        public IEnumerator Download(bool isRedo = false)
        {
            if (IsDownloading)
            {
                Debug.LogWarning($"Duplicate Download Request Ignored for {Name}");
                yield break;
            }

            IsDownloading = true;

            if (isRedo)
            {
                DeckUrls.Clear();
                GameStartDecks.Clear();
                LoadedSets.Clear();
                LoadedCards.Clear();
                CardNames.Clear();
            }

            // We should always first get the cgs.json file and read it before doing anything else
            DownloadProgress = 0f / (7f + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Specification, "Downloading: Card Game Specification...");
            if (AutoUpdateUrl != null && AutoUpdateUrl.IsAbsoluteUri)
            {
                var stagedPath = GameFilePath + "." + Guid.NewGuid().ToString("N") + ".download";
                try
                {
                    FileDownloadResult result = null;
                    yield return UnityFileMethods.SaveUrlToFile(AutoUpdateUrl.AbsoluteUri, stagedPath,
                        completed: completed => result = completed);
                    InstallDownloadedDefinition(stagedPath, result);
                }
                finally
                {
                    if (File.Exists(stagedPath))
                        File.Delete(stagedPath);
                }
            }
            ReadProperties();
            if (!HasReadProperties)
            {
                // ReadProperties() should have already populated the Error
                IsDownloading = false;
                HasDownloaded = false;
                yield break;
            }

            DownloadProgress = 1f / (8f + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Banner, "Downloading: Banner");
            if (BannerImageUrl != null && BannerImageUrl.IsAbsoluteUri)
                yield return UnityFileMethods.SaveUrlToFile(BannerImageUrl.AbsoluteUri, BannerImageFilePath);

            DownloadProgress = 2f / (8f + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.CardBack, "Downloading: CardBack");
            if (CardBackImageUrl != null && CardBackImageUrl.IsAbsoluteUri)
                yield return UnityFileMethods.SaveUrlToFile(CardBackImageUrl.AbsoluteUri, CardBackImageFilePath);

            var cardBack = 0;
            foreach (var cardBackFaceImageUrl in CardBackFaceImageUrls)
            {
                cardBack++;
                DownloadProgress = (2f + cardBack) /
                                   (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
                SetDownloadStatus(GameDownloadStage.CardBacks,
                    $"Downloading: CardBacks: {cardBack,5} / {CardBackFaceImageUrls.Count}", cardBack, CardBackFaceImageUrls.Count);

                if (string.IsNullOrEmpty(cardBackFaceImageUrl.Id))
                {
                    Debug.Log($"Ignoring cardBack {cardBack}");
                    continue;
                }

                var backFilePath = Path.Combine(BacksDirectoryPath,
                    cardBackFaceImageUrl.Id + "." + CardBackImageFileType.ToLowerInvariant());
                if (cardBackFaceImageUrl.Url.IsAbsoluteUri)
                    yield return UnityFileMethods.SaveUrlToFile(cardBackFaceImageUrl.Url.AbsoluteUri, backFilePath);
                else
                    Debug.Log($"Empty url for cardBackFaceImageUrl {cardBackFaceImageUrl}");
            }

            DownloadProgress = (3f + CardBackFaceImageUrls.Count) /
                               (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Playmat, "Downloading: PlayMat");
            if (PlayMatImageUrl != null && PlayMatImageUrl.IsAbsoluteUri)
                yield return UnityFileMethods.SaveUrlToFile(PlayMatImageUrl.AbsoluteUri, PlayMatImageFilePath);

            DownloadProgress = (4f + CardBackFaceImageUrls.Count) /
                               (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Boards, "Downloading: Boards");
            foreach (var gameBoardUrl in GameBoardUrls.Where(gameBoardUrl =>
                         !string.IsNullOrEmpty(gameBoardUrl.Id) &&
                         gameBoardUrl.Url.IsAbsoluteUri))
                yield return UnityFileMethods.SaveUrlToFile(gameBoardUrl.Url.AbsoluteUri,
                    $"{GameBoardsDirectoryPath}/{gameBoardUrl.Id}.{GameBoardImageFileType}");

            DownloadProgress = (5f + CardBackFaceImageUrls.Count) /
                               (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Decks, "Downloading: Decks");
            string deckRequestBody = null;
            if (!string.IsNullOrEmpty(AllDecksUrlPostBodyContent))
                deckRequestBody = "{" + AllDecksUrlPostBodyContent + "}";
            if (AllDecksUrl != null && AllDecksUrl.IsAbsoluteUri)
                yield return UnityFileMethods.SaveUrlToFile(AllDecksUrl.AbsoluteUri, DecksFilePath,
                    deckRequestBody);
            if (File.Exists(DecksFilePath))
            {
                try
                {
                    var root = JToken.Parse(File.ReadAllText(DecksFilePath));
                    JArray dataContainer;
                    if (!string.IsNullOrEmpty(AllDecksUrlDataIdentifier))
                    {
                        var childProcessor = root;
                        foreach (var childName in AllDecksUrlDataIdentifier.Split(new[] { '.' },
                                     StringSplitOptions.RemoveEmptyEntries))
                            (childProcessor as JObject)?.TryGetValue(childName, out childProcessor);
                        dataContainer = childProcessor as JArray;
                    }
                    else
                        dataContainer = root as JArray;

                    if (dataContainer != null)
                        DeckUrls.AddRange(dataContainer.ToObject<List<DeckUrl>>() ?? new List<DeckUrl>());
                    else
                        Debug.Log("Empty AllDecks.json");
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Unable to read AllDecks.json! {e}");
                }
            }

            var deck = 0;
            foreach (var deckUrl in DeckUrls)
            {
                deck++;
                DownloadProgress = (5f + CardBackFaceImageUrls.Count + deck) /
                                   (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
                SetDownloadStatus(GameDownloadStage.DeckProgress,
                    $"Downloading: Decks: {deck,5} / {DeckUrls.Count}", deck, DeckUrls.Count);

                if (string.IsNullOrEmpty(deckUrl.Name) || !deckUrl.IsAvailable)
                {
                    Debug.Log($"Ignoring deckUrl {deckUrl}");
                    continue;
                }

                var deckFilePath = Path.Combine(DecksDirectoryPath,
                    deckUrl.Name + "." + DeckFileType.ToString().ToLowerInvariant());
                if (!string.IsNullOrEmpty(AllDecksUrlTxtRoot) && !string.IsNullOrEmpty(deckUrl.Txt))
                    yield return AuthoredDeckFiles.Download(this, deckUrl.Name, AllDecksUrlTxtRoot + deckUrl.Txt, deckFilePath);
                else if (deckUrl.Url != null && deckUrl.Url.IsAbsoluteUri)
                    yield return AuthoredDeckFiles.Download(this, deckUrl.Name, deckUrl.Url.AbsoluteUri, deckFilePath);
                else
                    Debug.Log($"Empty url for deckUrl {deckUrl}");
            }

            DownloadProgress = (6f + CardBackFaceImageUrls.Count + DeckUrls.Count) /
                               (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount);
            SetDownloadStatus(GameDownloadStage.Sets, "Downloading: AllSets.json");
            var setsFilePath = SetsFilePath + (AllSetsUrlZipped ? UnityFileMethods.ZipExtension : string.Empty);
            if (AllSetsUrl != null && AllSetsUrl.IsAbsoluteUri)
                yield return UnityFileMethods.SaveUrlToFile(AllSetsUrl.AbsoluteUri, setsFilePath);
            if (AllSetsUrlZipped)
                UnityFileMethods.ExtractZip(setsFilePath, GameDirectoryPath);
            if (AllSetsUrlWrapped)
                UnityFileMethods.UnwrapFile(SetsFilePath);

            if (AllCardsUrl != null && AllCardsUrl.IsWellFormedOriginalString())
            {
                for (var page = AllCardsUrlPageCountStartIndex;
                     page < AllCardsUrlPageCountStartIndex + AllCardsUrlPageCount;
                     page++)
                {
                    Debug.Log($"Downloading page {page} / {AllCardsUrlPageCount} total pages ");
                    DownloadProgress = (7f + CardBackFaceImageUrls.Count + DeckUrls.Count + page -
                                        AllCardsUrlPageCountStartIndex) /
                                       (8f + CardBackFaceImageUrls.Count + DeckUrls.Count + AllCardsUrlPageCount -
                                        AllCardsUrlPageCountStartIndex);
                    var pageCount = page - AllCardsUrlPageCountStartIndex + 1;
                    SetDownloadStatus(GameDownloadStage.Cards,
                        $"Downloading: Cards: {pageCount,5} / {AllCardsUrlPageCount}",
                        pageCount, AllCardsUrlPageCount);
                    var cardsUrl = AllCardsUrl.OriginalString;
                    if (AllCardsUrlPageCount > 1 && string.IsNullOrEmpty(AllCardsUrlPostBodyContent))
                        cardsUrl += AllCardsUrlPageIdentifier + page;
                    var cardsFilePath = CardsFilePath;
                    if (page != AllCardsUrlPageCountStartIndex)
                        cardsFilePath += page.ToString();
                    if (AllCardsUrlZipped)
                        cardsFilePath += UnityFileMethods.ZipExtension;
                    string jsonBody = null;
                    if (!string.IsNullOrEmpty(AllCardsUrlPostBodyContent))
                    {
                        jsonBody = "{" + AllCardsUrlPostBodyContent;
                        if (AllCardsUrlPageCount > 1 || !string.IsNullOrEmpty(AllCardsUrlPageCountIdentifier))
                            jsonBody += AllCardsUrlPageIdentifier + page;
                        jsonBody += "}";
                    }

                    var headers = new Dictionary<string, string>();
                    if (!string.IsNullOrEmpty(AllCardsUrlRequestHeader) &&
                        !string.IsNullOrEmpty(AllCardsUrlRequestHeaderValue))
                        headers.Add(AllCardsUrlRequestHeader, AllCardsUrlRequestHeaderValue);
                    yield return UnityFileMethods.SaveUrlToFile(cardsUrl, cardsFilePath, jsonBody, headers);
                    if (AllCardsUrlZipped)
                        UnityFileMethods.ExtractZip(cardsFilePath, GameDirectoryPath);
                    if (AllCardsUrlWrapped)
                        UnityFileMethods.UnwrapFile(cardsFilePath.EndsWith(UnityFileMethods.ZipExtension)
                            ? cardsFilePath.Remove(cardsFilePath.Length - UnityFileMethods.ZipExtension.Length)
                            : cardsFilePath);

                    // Sometimes, we need to get the AllCardsUrlPageCount from the first page of AllCardsUrl
                    if (page != AllCardsUrlPageCountStartIndex ||
                        string.IsNullOrEmpty(AllCardsUrlPageCountIdentifier)) continue;

                    // Get it from the response header if we can
                    if (headers.TryGetValue(AllCardsUrlPageCountIdentifier, out var pageCountString) &&
                        int.TryParse(pageCountString, out var pageCountInt) && pageCountInt > 0)
                        AllCardsUrlPageCount = Mathf.CeilToInt(pageCountInt / (float)AllCardsUrlPageCountDivisor);
                    else // Or load it from the json if we have to
                        LoadCards(page);
                }
            }

            IsDownloading = false;
            SetDownloadStatus(GameDownloadStage.Complete, "Complete!");
            HasDownloaded = true;
            HasLoaded = false;
        }

        /// <summary>
        /// Loads synchronously, blocking the frame. Only <see cref="LoadAsync"/> uses it, as a fallback when the game has
        /// no <see cref="CoroutineRunner"/>; everything else loads with <see cref="LoadAsync"/> or
        /// <see cref="LoadRoutine"/> so that loading never freezes the screen.
        /// </summary>
        public void Load(CardGameCoroutineDelegate updateCoroutine, CardGameCoroutineDelegate loadCardsCoroutine,
            CardGameCoroutineDelegate loadSetCardsCoroutine)
        {
            // We should have already read the cgs.json, but we need to be sure
            if (!HasReadProperties)
            {
                ReadProperties();
                if (!HasReadProperties)
                {
                    // ReadProperties() should have already populated the Error
                    HasLoaded = false;
                    return;
                }
            }

            // Don't waste time loading if we need to update first
            var daysSinceUpdate = 0;
            try
            {
                var gameFilePath = GameFilePath;
                if (!File.Exists(gameFilePath))
                    gameFilePath = GameBackupFilePath;
                daysSinceUpdate = (int)DateTime.Today.Subtract(File.GetLastWriteTime(gameFilePath).Date).TotalDays;
            }
            catch
            {
                Debug.Log($"Unable to determine last update date for {Name}. Assuming today.");
            }

            var shouldUpdate = AutoUpdate >= 0 && daysSinceUpdate >= AutoUpdate && updateCoroutine != null;
            if (shouldUpdate)
            {
                if (CoroutineRunner != null)
                    CoroutineRunner.StartCoroutine(updateCoroutine(this));
                else
                    Debug.LogWarning($"Should update {Name}, but CoroutineRunner is null!");
                return;
            }

            // These enum lookups need to be initialized before we load cards and sets
            foreach (var enumDef in Enums)
                enumDef.InitializeLookups();

            // The main load action is to load cards and sets
            CardNames.Clear();
            if (CoroutineRunner != null)
                CoroutineRunner.StartCoroutine(loadCardsCoroutine(this));
            else
                Debug.LogWarning($"Should load cards for {Name}, but CoroutineRunner is null!");
            LoadSets();
            if (CoroutineRunner != null && LoadedSets.Values.Any(set => !string.IsNullOrEmpty(set.CardsUrl)))
                CoroutineRunner.StartCoroutine(loadSetCardsCoroutine(this));

            // We also re-load the banner and cardBack images now in case they've changed since we ReadProperties
            DecodePreviewImages();

            if (Directory.Exists(BacksDirectoryPath))
            {
                foreach (var backFilePath in Directory.EnumerateFiles(BacksDirectoryPath))
                {
                    var id = Path.GetFileNameWithoutExtension(backFilePath);
                    if (CardBackFaceImageSprites.TryGetValue(id, out var sprite))
                    {
                        Object.Destroy(sprite.texture);
                        Object.Destroy(sprite);
                    }

                    CardBackFaceImageSprites[id] = UnityFileMethods.CreateSprite(backFilePath);
                }
            }

            // The play mat can be loaded last
            if (File.Exists(PlayMatImageFilePath))
                PlayMatImageSprite = UnityFileMethods.CreateSprite(PlayMatImageFilePath);

            // Only considered as loaded if none of the steps failed
            if (string.IsNullOrEmpty(Error))
                HasLoaded = true;
        }

        public void LoadAsync(CardGameCoroutineDelegate updateCoroutine, CardGameCoroutineDelegate loadCardsCoroutine,
            CardGameCoroutineDelegate loadSetCardsCoroutine)
        {
            if (CoroutineRunner != null)
                CoroutineRunner.StartCoroutine(
                    LoadRoutine(updateCoroutine, loadCardsCoroutine, loadSetCardsCoroutine));
            else
            {
                Debug.LogWarning($"LoadAsync called for {Name} but CoroutineRunner is null! Falling back to Load.");
                Load(updateCoroutine, loadCardsCoroutine, loadSetCardsCoroutine);
            }
        }

        /// <summary>
        /// Loads cards, sets, and images over several frames, for callers that wait for the load to finish. If a load
        /// is already running, waits for it instead of loading the game twice.
        /// </summary>
        public IEnumerator LoadRoutine(CardGameCoroutineDelegate updateCoroutine,
            CardGameCoroutineDelegate loadCardsCoroutine,
            CardGameCoroutineDelegate loadSetCardsCoroutine)
        {
            if (IsLoading)
            {
                yield return new WaitWhile(() => IsLoading);
                yield break;
            }

            yield return LoadAsyncImpl(updateCoroutine, loadCardsCoroutine, loadSetCardsCoroutine);
        }

        private IEnumerator LoadAsyncImpl(CardGameCoroutineDelegate updateCoroutine,
            CardGameCoroutineDelegate loadCardsCoroutine,
            CardGameCoroutineDelegate loadSetCardsCoroutine)
        {
            IsLoading = true;
            ContentLoadProgress = 0;
            try
            {
                // We should have already read the cgs.json, but we need to be sure
                if (!HasReadProperties)
                {
                    ReadProperties();
                    if (!HasReadProperties)
                    {
                        // ReadProperties() should have already populated the Error
                        HasLoaded = false;
                        IsLoading = false;
                        yield break;
                    }
                }

                // Don't waste time loading if we need to update first
                var daysSinceUpdate = 0;
                try
                {
                    var gameFilePath = GameFilePath;
                    if (!File.Exists(gameFilePath))
                        gameFilePath = GameBackupFilePath;
                    daysSinceUpdate = (int)DateTime.Today.Subtract(File.GetLastWriteTime(gameFilePath).Date).TotalDays;
                }
                catch
                {
                    Debug.Log($"Unable to determine last update date for {Name}. Assuming today.");
                }

                var shouldUpdate = AutoUpdate >= 0 && daysSinceUpdate >= AutoUpdate && updateCoroutine != null;
                if (shouldUpdate)
                {
                    // This load ends here and hands over to the update, which must not wait for it
                    IsLoading = false;
                    if (CoroutineRunner != null)
                        CoroutineRunner.StartCoroutine(updateCoroutine(this));
                    else
                        Debug.LogWarning($"Should update {Name}, but CoroutineRunner is null!");
                    yield break;
                }

                // These enum lookups need to be initialized before we load cards and sets
                foreach (var enumDef in Enums)
                    enumDef.InitializeLookups();

                // The main load action is to load cards and sets
                CardNames.Clear();
                yield return loadCardsCoroutine(this);
                LoadSets();
                if (LoadedSets.Values.Any(set => !string.IsNullOrEmpty(set.CardsUrl)))
                    yield return loadSetCardsCoroutine(this);

                // We also re-load the banner and cardBack images now in case they've changed since we ReadProperties
                if (HasChanged(BannerImageFilePath, _bannerImageFile))
                {
                    var bannerFile = FileVersion(BannerImageFilePath);
                    yield return UnityFileMethods.CreateSpriteFromFileAsync(BannerImageFilePath, bannerSprite =>
                    {
                        if (bannerSprite == null)
                            return;
                        BannerImageSprite = bannerSprite;
                        _bannerImageFile = bannerFile;
                    });

                    yield return null;
                }

                if (HasChanged(CardBackImageFilePath, _cardBackImageFile))
                {
                    var cardBackFile = FileVersion(CardBackImageFilePath);
                    yield return UnityFileMethods.CreateSpriteFromFileAsync(CardBackImageFilePath, cardBackSprite =>
                    {
                        if (cardBackSprite == null)
                            return;
                        CardBackImageSprite = cardBackSprite;
                        _cardBackImageFile = cardBackFile;
                    });

                    yield return null;
                }

                HasPreviewImages = true;

                // Load card back images
                if (Directory.Exists(BacksDirectoryPath))
                {
                    foreach (var backFilePath in Directory.EnumerateFiles(BacksDirectoryPath))
                    {
                        var id = Path.GetFileNameWithoutExtension(backFilePath);
                        if (CardBackFaceImageSprites.TryGetValue(id, out var sprite))
                        {
                            Object.Destroy(sprite.texture);
                            Object.Destroy(sprite);
                        }

                        Sprite backSprite = null;
                        yield return UnityFileMethods.CreateSpriteFromFileAsync(backFilePath,
                            output => backSprite = output);
                        CardBackFaceImageSprites[id] = backSprite;
                        yield return null;
                    }
                }

                // The play mat can be loaded last
                if (File.Exists(PlayMatImageFilePath))
                {
                    Sprite playMatSprite = null;
                    yield return UnityFileMethods.CreateSpriteFromFileAsync(PlayMatImageFilePath,
                        output => playMatSprite = output);
                    PlayMatImageSprite = playMatSprite;
                    yield return null;
                }

                // Only considered as loaded if none of the steps failed
                if (string.IsNullOrEmpty(Error))
                    HasLoaded = true;
            }
            finally
            {
                IsLoading = false;
            }

            IsLoading = false;
        }

        public void LoadCards(int page)
        {
            var cardsFilePath =
                CardsFilePath + (page != AllCardsUrlPageCountStartIndex ? page.ToString() : string.Empty);

            if (File.Exists(cardsFilePath))
                LoadCards(cardsFilePath, SetCodeDefault);
            else
                Debug.Log("LoadCards::NOAllCards.json");

            // Card pages are most of a load's work, so they make up its progress
            if (AllCardsUrlPageCount > 0)
                ContentLoadProgress =
                    Mathf.Clamp01((page - AllCardsUrlPageCountStartIndex + 1f) / AllCardsUrlPageCount);
        }

        public void LoadCards(string cardsFilePath, string defaultSetCode)
        {
            LoadJsonFromFile(cardsFilePath, LoadCardFromJToken, CardDataIdentifier, defaultSetCode);
            NotifyContentChanged();
        }

        /// <summary>
        /// The most time a frame spends creating cards from a card file. A large card file then loads over several
        /// frames instead of stalling one.
        /// </summary>
        public const double CardCreationBudgetMs = 8;

        /// <summary>
        /// Loads one page of cards like <see cref="LoadCards(int)"/>, but over several frames: the file is read and
        /// parsed on a worker thread where there are threads, and its cards are created within
        /// <see cref="CardCreationBudgetMs"/> each frame.
        /// </summary>
        public IEnumerator LoadCardsRoutine(int page)
        {
            var cardsFilePath =
                CardsFilePath + (page != AllCardsUrlPageCountStartIndex ? page.ToString() : string.Empty);
            var pageIndex = page - AllCardsUrlPageCountStartIndex;

            if (File.Exists(cardsFilePath))
            {
                yield return LoadJsonFromFileRoutine(cardsFilePath, LoadCardFromJToken, CardDataIdentifier,
                    SetCodeDefault, fraction =>
                    {
                        if (AllCardsUrlPageCount > 0)
                            ContentLoadProgress = Mathf.Clamp01((pageIndex + fraction) / AllCardsUrlPageCount);
                    });
                NotifyContentChanged();
            }
            else
                Debug.Log("LoadCards::NOAllCards.json");

            if (AllCardsUrlPageCount > 0)
                ContentLoadProgress = Mathf.Clamp01((pageIndex + 1f) / AllCardsUrlPageCount);
        }

        /// <summary>Loads a card file like <see cref="LoadCards(string, string)"/>, but over several frames.</summary>
        public IEnumerator LoadCardsRoutine(string cardsFilePath, string defaultSetCode)
        {
            yield return LoadJsonFromFileRoutine(cardsFilePath, LoadCardFromJToken, CardDataIdentifier,
                defaultSetCode, null);
            NotifyContentChanged();
        }

        public void LoadSets()
        {
            if (File.Exists(SetsFilePath))
                LoadJsonFromFile(SetsFilePath, LoadSetFromJToken, SetDataIdentifier, null);
            else
                Debug.Log("LoadSets::NOAllSets.json");

            if (LoadedSets.TryGetValue(SetCodeDefault, out var defaultSet))
                defaultSet.Name = SetNameDefault;
            NotifyContentChanged();
        }

        private void LoadJsonFromFile(string file, LoadJTokenDelegate load, string dataId, string defaultSetCode)
        {
            if (!File.Exists(file))
            {
                Debug.LogError("LoadJsonFromFile::NoFile");
                return;
            }

            try
            {
                var root = ReadJsonFile(file);
                var dataContainer = DataContainer(root, dataId);
                if (dataContainer != null)
                    foreach (var jToken in dataContainer)
                        load(jToken, defaultSetCode ?? SetCodeDefault);
                else
                    Debug.LogWarning("LoadJsonFromFile::EmptyFile");

                ReadAllCardsUrlPageCount(root);
            }
            catch (Exception e)
            {
                RecordLoadError(e);
            }
        }

        private IEnumerator LoadJsonFromFileRoutine(string file, LoadJTokenDelegate load, string dataId,
            string defaultSetCode, Action<float> progress)
        {
            if (!File.Exists(file))
            {
                Debug.LogError("LoadJsonFromFile::NoFile");
                yield break;
            }

            JToken root;
#if UNITY_WEBGL && !UNITY_EDITOR
            // The web has no worker threads
            try
            {
                root = ReadJsonFile(file);
            }
            catch (Exception e)
            {
                RecordLoadError(e);
                yield break;
            }
#else
            var parse = Task.Run(() => ReadJsonFile(file));
            while (!parse.IsCompleted)
                yield return null;
            if (parse.IsFaulted || parse.IsCanceled)
            {
                RecordLoadError(parse.Exception?.GetBaseException() ?? new OperationCanceledException(file));
                yield break;
            }

            root = parse.Result;
#endif

            List<JToken> tokens;
            try
            {
                tokens = DataContainer(root, dataId)?.ToList();
            }
            catch (Exception e)
            {
                RecordLoadError(e);
                yield break;
            }

            if (tokens != null)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (var index = 0; index < tokens.Count; index++)
                {
                    Exception error = null;
                    try
                    {
                        load(tokens[index], defaultSetCode ?? SetCodeDefault);
                    }
                    catch (Exception e)
                    {
                        error = e;
                    }

                    if (error != null)
                    {
                        RecordLoadError(error);
                        yield break;
                    }

                    if (watch.Elapsed.TotalMilliseconds < CardCreationBudgetMs || index == tokens.Count - 1)
                        continue;
                    progress?.Invoke((index + 1f) / tokens.Count);
                    yield return null;
                    watch.Restart();
                }
            }
            else
                Debug.LogWarning("LoadJsonFromFile::EmptyFile");

            try
            {
                ReadAllCardsUrlPageCount(root);
            }
            catch (Exception e)
            {
                RecordLoadError(e);
            }
        }

        private static JToken ReadJsonFile(string file) => JToken.Parse(File.ReadAllText(file));

        private static IJEnumerable<JToken> DataContainer(JToken root, string dataId)
        {
            if (string.IsNullOrEmpty(dataId))
                return root as JArray ?? (IJEnumerable<JToken>)((JObject)root).PropertyValues();

            var childProcessor = root;
            foreach (var childName in dataId.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries))
                (childProcessor as JObject)?.TryGetValue(childName, out childProcessor);
            return childProcessor;
        }

        private void RecordLoadError(Exception e)
        {
            Error += e.Message + e.StackTrace + Environment.NewLine;
            HasLoaded = false;
        }

        // Determines AllCardsUrlPageCount from a card file, for games that list their page count in it
        private void ReadAllCardsUrlPageCount(JToken root)
        {
            if (string.IsNullOrEmpty(AllCardsUrlPageCountIdentifier))
                return;

            var allCardsUrlPageCountIdentifier = AllCardsUrlPageCountIdentifier;
            var currentJToken = root;

            for (var delimiterIndex =
                     allCardsUrlPageCountIdentifier.IndexOf(PropertyDef.ObjectDelimiter, StringComparison.Ordinal);
                 delimiterIndex != -1;
                 delimiterIndex =
                     allCardsUrlPageCountIdentifier.IndexOf(PropertyDef.ObjectDelimiter, StringComparison.Ordinal))
            {
                var currentObjectIdentifier = allCardsUrlPageCountIdentifier[..delimiterIndex];
                currentJToken = currentJToken[currentObjectIdentifier];
                if (currentJToken == null)
                {
                    Debug.LogWarning("LoadJsonFromFile::allCardsUrlPageCountIdentifier:EmptyObject");
                    return;
                }

                allCardsUrlPageCountIdentifier = allCardsUrlPageCountIdentifier[(delimiterIndex + 1)..];
            }

            var hasAllCardsUrlPageCount =
                (currentJToken as JObject)?.ContainsKey(allCardsUrlPageCountIdentifier) ?? false;
            if (!hasAllCardsUrlPageCount)
                return;

            var allCardsUrlPageCount = currentJToken.Value<int>(allCardsUrlPageCountIdentifier);
            if (allCardsUrlPageCount < 1 || AllCardsUrlPageCount > 1)
                return;

            AllCardsUrlPageCount = allCardsUrlPageCount;
            if (AllCardsUrlPageCountDivisor > 0)
                AllCardsUrlPageCount =
                    Mathf.CeilToInt(AllCardsUrlPageCount / (float)AllCardsUrlPageCountDivisor);
        }

        private void PopulatePrimaryProperty(Dictionary<string, PropertyDefValuePair> cardProperties, JToken cardJToken)
        {
            // Populate primary property if it was set in the CGS UI
            if (cardJToken["properties"] is JObject { HasValues: true } jObject
                && jObject[CardPrimaryProperty] is JObject { HasValues: true } jObject2)
            {
                var propertyDef = CardProperties.Find(def => def.Name.Equals(CardPrimaryProperty));
                var propertyValue = jObject2.Value<string>("value");
                if (propertyDef != null && propertyValue != null)
                {
                    var propertyDefValuePair = new PropertyDefValuePair
                    {
                        Def = propertyDef,
                        Value = propertyValue
                    };
                    cardProperties[CardPrimaryProperty] = propertyDefValuePair;
                }
            }
        }

        private static List<string> ReadBacks(JToken cardJToken)
        {
            if (cardJToken["backs"] is JArray jArray)
                return jArray.Select(token => token?.Type == JTokenType.String ? token.Value<string>() : null).ToList();

            // Legacy field fallback: only use backFaceId when there is no 'backs' array defined
            var backs = new List<string>();
            var backFaceId = cardJToken["backs"] == null ? cardJToken.Value<string>("backFaceId") : null;
            if (!string.IsNullOrEmpty(backFaceId))
                backs.Add(backFaceId);
            return backs;
        }

        private void LoadCardFromJToken(JToken cardJToken, string defaultSetCode)
        {
            if (cardJToken == null)
            {
                Debug.LogError("LoadCardFromJToken::NullCardJToken");
                return;
            }

            var metaProperties = new Dictionary<string, PropertyDefValuePair>();
            var idDef = new PropertyDef(CardIdIdentifier, PropertyType.String);
            PopulateCardProperty(metaProperties, cardJToken, idDef, idDef.Name);
            string cardId;
            if (metaProperties.TryGetValue(CardIdIdentifier, out var cardIdEntry))
            {
                cardId = cardIdEntry.Value;
                if (string.IsNullOrEmpty(cardId))
                {
                    Debug.LogWarning("LoadCardFromJToken::MissingCardId");
                    return;
                }

                if (!string.IsNullOrEmpty(CardIdStop))
                    cardId = cardId.Split(CardIdStop[0])[0];
            }
            else
            {
                Debug.LogWarning("LoadCardFromJToken::ParseIdError");
                return;
            }

            var nameDef = new PropertyDef(CardNameIdentifier, PropertyType.String);
            PopulateCardProperty(metaProperties, cardJToken, nameDef, nameDef.Name);
            var cardName = string.Empty;
            if (metaProperties.TryGetValue(CardNameIdentifier, out var cardNameEntry))
                cardName = cardNameEntry.Value;
            else
                Debug.LogWarning("LoadCardFromJToken::ParseNameError");

            var cardBackName = string.Empty;
            if (!string.IsNullOrEmpty(CardNameBackIdentifier))
            {
                var nameBackDef = new PropertyDef(CardNameBackIdentifier, PropertyType.String);
                PopulateCardProperty(metaProperties, cardJToken, nameBackDef, nameBackDef.Name);
                if (metaProperties.TryGetValue(CardNameBackIdentifier.Replace("[].", "[]0."),
                        out var cardNameBackEntry))
                    cardBackName = cardNameBackEntry.Value;
            }

            var imageFileTypeDef = new PropertyDef(CardImageFileTypeIdentifier, PropertyType.String);
            PopulateCardProperty(metaProperties, cardJToken, imageFileTypeDef, imageFileTypeDef.Name);
            var cardImageFileType = CardImageFileType;
            if (!string.IsNullOrEmpty(CardImageFileTypeIdentifier)
                && metaProperties.TryGetValue(CardImageFileTypeIdentifier, out var cardImageFileTypeEntry)
                && !string.IsNullOrEmpty(cardImageFileTypeEntry.Value))
                cardImageFileType = cardImageFileTypeEntry.Value;

            var cardProperties = new Dictionary<string, PropertyDefValuePair>();
            PopulateCardProperties(cardProperties, cardJToken, CardProperties);

            var cardBackProperties = new Dictionary<string, PropertyDefValuePair>();
            if (!string.IsNullOrEmpty(cardBackName))
                PopulateCardProperties(cardBackProperties, cardJToken, CardProperties, "", true);

            PopulatePrimaryProperty(cardProperties, cardJToken);

            var cardSets = new Dictionary<string, string>();
            PopulateCardSets(cardSets, cardJToken, defaultSetCode);

            var backs = ReadBacks(cardJToken);
            var hasBacksDefinition = cardJToken["backs"] != null;

            var cardImageWebUrl = string.Empty;
            var backCardImageWebUrl = string.Empty;
            if (!string.IsNullOrEmpty(CardImageProperty))
            {
                // Use the front/back from cardProperties if available
                if (cardProperties.TryGetValue(CardImageProperty, out var valuePair))
                {
                    cardImageWebUrl = valuePair.Value;
                    if (cardBackProperties.TryGetValue(CardImageProperty, out var backValuePair))
                    {
                        backCardImageWebUrl = backValuePair.Value;
                    }
                    else
                    {
                        var backImageDef = new PropertyDef(CardImageProperty, PropertyType.String, string.Empty,
                            string.Empty, false, string.Empty,
                            valuePair.Def?.BackName ?? CardImageProperty, string.Empty, new List<PropertyDef>());
                        PopulateCardProperty(metaProperties, cardJToken, backImageDef, CardImageProperty, true);
                        backCardImageWebUrl = metaProperties.TryGetValue(CardImageProperty, out var backValuePair2)
                            ? backValuePair2.Value
                            : cardImageWebUrl;
                    }
                }
                else
                {
                    // CardImageProperty should resolve to a string, but it may be an object and/or a list
                    var isImagePropertyObject = false;
                    var childName = string.Empty;
                    var childProperties = new List<PropertyDef>();
                    var imageDefName = CardImageProperty;
                    if (imageDefName.Contains(PropertyDef.ObjectDelimiter))
                    {
                        isImagePropertyObject = true;
                        var delimiterIndex =
                            imageDefName.LastIndexOf(PropertyDef.ObjectDelimiter, StringComparison.Ordinal);
                        childName = imageDefName[(delimiterIndex + 1)..];
                        childProperties.Add(new PropertyDef(childName, PropertyType.String));
                        imageDefName = imageDefName[..delimiterIndex];
                    }

                    var isImagePropertyList = imageDefName.Contains('[');
                    if (isImagePropertyList)
                        imageDefName = imageDefName[..imageDefName.IndexOf('[')];

                    var imagePropertyType = isImagePropertyObject switch
                    {
                        true when isImagePropertyList => PropertyType.ObjectList,
                        true => PropertyType.Object,
                        _ => isImagePropertyList ? PropertyType.StringList : PropertyType.String
                    };

                    var imageDef = new PropertyDef(imageDefName, imagePropertyType, string.Empty, string.Empty,
                        false, string.Empty, string.Empty, string.Empty, childProperties);
                    PopulateCardProperty(metaProperties, cardJToken, imageDef, imageDefName);
                    if (isImagePropertyObject && metaProperties.TryGetValue(
                            imageDefName + PropertyDef.ObjectDelimiter + childName,
                            out var cardObjectImageEntry))
                        cardImageWebUrl = cardObjectImageEntry.Value;
                    else if (metaProperties.TryGetValue(
                                 CardImageProperty.Split(new[] { '[' }, StringSplitOptions.None)[0],
                                 out var cardImageEntry))
                        cardImageWebUrl =
                            (cardImageEntry.Value).Split(new[] { EnumDef.Delimiter },
                                StringSplitOptions.None)[0];
                }
            }

            var cardImageUrl = CardImageUrl;
            if (string.IsNullOrEmpty(cardImageWebUrl) && !string.IsNullOrEmpty(cardImageUrl))
                WarnUnresolvedCardImageUrlProperties(cardImageUrl, cardProperties);

            if (string.IsNullOrEmpty(CardImageProperty) || !string.IsNullOrEmpty(cardImageWebUrl) ||
                !string.IsNullOrEmpty(cardImageUrl))
            {
                if (cardSets.Count == 0)
                    cardSets.Add(defaultSetCode, defaultSetCode);
                foreach (var set in cardSets)
                {
                    if (!Sets.ContainsKey(set.Key))
                        LoadedSets[set.Key] = new Set(set.Key, set.Value);
                    var isReprint = CardNameIsUnique && CardNames.Contains(cardName);
                    // Repeated entries for the same printing must not hide the original card.
                    if (isReprint && LoadedCards.TryGetValue(cardId, out var existingCard)
                                  && existingCard.Name == cardName && existingCard.SetCode == set.Key)
                        isReprint = existingCard.IsReprint;
                    if (!isReprint)
                        CardNames.Add(cardName);
                    var cardDuplicateId = cardSets.Count > 1 && isReprint
                        ? cardId + PropertyDef.ObjectDelimiter + set.Key
                        : cardId;
                    // Determine primary/back cards behavior:
                    // - If 'backs' was present in the source JSON, the primary card's BackFaceId should be the
                    //   first element (empty/null -> empty string). Any subsequent non-empty backs become separate
                    //   back-face cards with id "<cardId>.<backId>".
                    // - If 'backs' was not present but a legacy 'backFaceId' exists, treat that as the primary card's
                    //   BackFaceId (do not create a separate back card).
                    UnityCard unityCard;
                    if (hasBacksDefinition)
                    {
                        var primaryBack = backs.Count > 0 ? (backs[0] ?? string.Empty) : string.Empty;
                        unityCard = new UnityCard(this, cardDuplicateId, cardName, set.Key, cardProperties, isReprint,
                            false, primaryBack)
                        {
                            ImageFileType = cardImageFileType,
                            ImageWebUrl = cardImageWebUrl
                        };
                        // Always add the primary/front card when 'backs' defined
                        LoadedCards[unityCard.Id] = unityCard;

                        // Create separate back cards for subsequent usable backs
                        const bool variantIsReprint = true;
                        for (var bi = 1; bi < backs.Count; bi++)
                        {
                            var backId = backs[bi];
                            if (string.IsNullOrEmpty(backId))
                                continue;
                            var backCardId = cardDuplicateId + PropertyDef.ObjectDelimiter + backId;
                            var backUnityCard = new UnityCard(this, backCardId, cardName, set.Key, cardProperties,
                                variantIsReprint, false, backId)
                            {
                                ImageFileType = cardImageFileType,
                                ImageWebUrl = cardImageWebUrl
                            };
                            LoadedCards[backUnityCard.Id] = backUnityCard;
                        }
                    }
                    else
                    {
                        var primaryBack = backs.Count > 0 ? backs[0] ?? string.Empty : string.Empty;
                        unityCard = new UnityCard(this, cardDuplicateId, cardName, set.Key, cardProperties, isReprint,
                            false, primaryBack)
                        {
                            ImageFileType = cardImageFileType,
                            ImageWebUrl = cardImageWebUrl
                        };
                        LoadedCards[unityCard.Id] = unityCard;
                    }
                    if (!string.IsNullOrEmpty(cardBackName))
                    {
                        var backCardId = cardDuplicateId + "_b";
                        unityCard =
                            new UnityCard(this, cardDuplicateId, cardName, set.Key, cardProperties, isReprint, true,
                                backCardId)
                            {
                                ImageFileType = cardImageFileType,
                                ImageWebUrl = cardImageWebUrl
                            };
                        var backUnityCard =
                            new UnityCard(this, backCardId, cardBackName, set.Key, cardBackProperties, isReprint, true,
                                cardDuplicateId)
                            {
                                ImageFileType = cardImageFileType,
                                ImageWebUrl = backCardImageWebUrl
                            };
                        LoadedCards[backUnityCard.Id] = backUnityCard;
                        // Ensure the front/main card mapping is updated to the back-face pair
                        LoadedCards[unityCard.Id] = unityCard;
                    }
                    // Note: back cards from 'backs' have already been added when appropriate
                }
            }
            else
                Debug.Log($"LoadCardFromJToken::MissingCardImage {cardId}");
        }

        private void PopulateCardProperties(Dictionary<string, PropertyDefValuePair> cardProperties, JToken cardJToken,
            List<PropertyDef> propertyDefs, string keyPrefix = "", bool isBack = false)
        {
            if (cardProperties == null || cardJToken == null || propertyDefs == null)
            {
                Debug.LogError($"PopulateCardProperties::NullInput:{cardProperties}:{propertyDefs}:{cardJToken}");
                return;
            }

            foreach (var property in propertyDefs)
                PopulateCardProperty(cardProperties, cardJToken, property, keyPrefix + property.Name, isBack);
        }

        private void PopulateCardProperty(Dictionary<string, PropertyDefValuePair> cardProperties, JToken cardJToken,
            PropertyDef property, string key, bool isBack = false)
        {
            if (cardProperties == null || cardJToken == null || property == null)
            {
                Debug.LogError($"PopulateCardProperty::MissingInput:{cardProperties}:{cardJToken}:{property}");
                return;
            }

            try
            {
                var newProperty = new PropertyDefValuePair { Def = property };
                StringBuilder listValueBuilder;
                JToken listTokens;
                JObject jObject;
                var identifier = property.Name;
                if (isBack && !string.IsNullOrEmpty(property.BackName))
                    identifier = property.BackName;
                else if (!string.IsNullOrEmpty(property.FrontName))
                    identifier = property.FrontName;
                switch (property.Type)
                {
                    case PropertyType.ObjectEnumList:
                        listValueBuilder = new StringBuilder();
                        listTokens = cardJToken[identifier];
                        if (listTokens != null)
                            foreach (var jToken in listTokens)
                            {
                                if (listValueBuilder.Length > 0)
                                    listValueBuilder.Append(EnumDef.Delimiter);
                                jObject = jToken as JObject;
                                listValueBuilder.Append(NormalizeJsonLineBreaks(jObject?.Value<string>(CardPropertyIdentifier) ?? string.Empty));
                            }

                        newProperty.Value = listValueBuilder.ToString();
                        cardProperties[key] = newProperty;
                        break;
                    case PropertyType.ObjectList:
                        foreach (var childProperty in property.Properties)
                        {
                            newProperty = new PropertyDefValuePair { Def = childProperty };
                            listValueBuilder = new StringBuilder();
                            var values = new Dictionary<string, PropertyDefValuePair>();
                            var i = 0;
                            listTokens = cardJToken[identifier.Replace("[]", string.Empty)];
                            if (listTokens != null)
                                foreach (var jToken in listTokens)
                                {
                                    var childKey = key + i + PropertyDef.ObjectDelimiter + childProperty.Name;
                                    PopulateCardProperty(values, jToken, childProperty, childKey, isBack);
                                    i++;
                                }

                            foreach (var entry in values)
                            {
                                if (listValueBuilder.Length > 0)
                                    listValueBuilder.Append(EnumDef.Delimiter);
                                listValueBuilder.Append(entry.Value.Value.Replace(EnumDef.Delimiter, ", "));
                            }

                            newProperty.Value = listValueBuilder.ToString();
                            cardProperties[key + PropertyDef.ObjectDelimiter + childProperty.Name] = newProperty;
                            foreach (var newValue in values)
                                cardProperties.Add(newValue.Key, newValue.Value);
                        }

                        break;
                    case PropertyType.ObjectEnum:
                        jObject = cardJToken[identifier] as JObject;
                        newProperty.Value = NormalizeJsonLineBreaks(jObject?.Value<string>(CardPropertyIdentifier) ?? string.Empty);
                        cardProperties[key] = newProperty;
                        break;
                    case PropertyType.Object:
                        jObject = cardJToken[identifier] as JObject;
                        if (jObject is { HasValues: true })
                            PopulateCardProperties(cardProperties, cardJToken[identifier], property.Properties,
                                key + PropertyDef.ObjectDelimiter, isBack);
                        else
                            PopulateEmptyCardProperty(cardProperties, property, key);
                        break;
                    case PropertyType.StringEnumList:
                    case PropertyType.StringList:
                        listValueBuilder = new StringBuilder();
                        if (string.IsNullOrEmpty(property.Delimiter))
                        {
                            listTokens = cardJToken[identifier];
                            if (listTokens != null)
                            {
                                foreach (var jToken in listTokens)
                                {
                                    if (listValueBuilder.Length > 0)
                                        listValueBuilder.Append(EnumDef.Delimiter);
                                    listValueBuilder.Append(NormalizeJsonLineBreaks(jToken.Value<string>() ?? string.Empty));
                                }

                                if (listValueBuilder.Length == 0 && listTokens is JValue)
                                {
                                    var listTokensValueString = listTokens.Value<string>();
                                    if (!string.IsNullOrEmpty(listTokensValueString))
                                    {
                                        foreach (var valueChar in listTokensValueString)
                                        {
                                            if (listValueBuilder.Length > 0)
                                                listValueBuilder.Append(EnumDef.Delimiter);
                                            listValueBuilder.Append(valueChar);
                                        }
                                    }
                                }
                            }
                        }
                        else
                        {
                            foreach (var token in (cardJToken.Value<string>(identifier) ?? string.Empty).Split(
                                         new[] { property.Delimiter }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (listValueBuilder.Length > 0)
                                    listValueBuilder.Append(EnumDef.Delimiter);
                                listValueBuilder.Append(NormalizeJsonLineBreaks(token));
                            }
                        }

                        newProperty.Value = listValueBuilder.ToString();
                        cardProperties[key] = newProperty;
                        break;
                    case PropertyType.EscapedString:
                        newProperty.Value = NormalizeJsonLineBreaks((cardJToken.Value<string>(identifier) ?? string.Empty)
                            .Replace(PropertyDef.EscapeCharacter, string.Empty));
                        cardProperties[key] = newProperty;
                        break;
                    case PropertyType.StringEnum:
                    case PropertyType.Boolean:
                    case PropertyType.Integer:
                    case PropertyType.String:
                    default:
                        if (identifier.Contains('.'))
                        {
                            var segments = identifier.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                            var childProcessorJToken = cardJToken;
                            for (var i = 0; i < segments.Length - 1; i++)
                            {
                                var currentSegment = segments[i];
                                if (currentSegment.EndsWith("[]")
                                    && childProcessorJToken?[currentSegment[..^2]] is JArray { Count: > 0 } arrayToken)
                                    childProcessorJToken = arrayToken[0];
                                else
                                    (childProcessorJToken as JObject)?.TryGetValue(currentSegment,
                                        out childProcessorJToken);
                            }

                            cardJToken = childProcessorJToken;
                            identifier = segments[^1];
                        }

                        newProperty.Value = NormalizeJsonLineBreaks(cardJToken?.Value<string>(identifier) ?? string.Empty);
                        cardProperties[key] = newProperty;
                        break;
                }
            }
            catch
            {
                Debug.LogWarning("PopulateCardProperty::ParsePropertyError:" + property.Name);
                PopulateEmptyCardProperty(cardProperties, property, key);
            }
        }

        private void WarnUnresolvedCardImageUrlProperties(string cardImageUrl,
            IReadOnlyDictionary<string, PropertyDefValuePair> cardProperties)
        {
            foreach (Match match in CardImageUrlPropertyRegex.Matches(cardImageUrl))
            {
                var property = match.Groups["property"].Value;
                property = property.Replace("[", string.Empty).Replace("]", string.Empty);
                if (CardImageUrlKeywords.Contains(property) || cardProperties.ContainsKey(property))
                    continue;

                if (_warnedCardImageUrlProperties.Add(property))
                    Debug.LogWarning("LoadCardFromJToken::UnresolvedCardImageUrlProperty:" + property +
                                     " in cardImageUrl " + cardImageUrl +
                                     " is not a cardProperty, so it will be replaced with an empty string");
            }
        }

        private static string NormalizeJsonLineBreaks(string value)
        {
            return string.IsNullOrEmpty(value) ? string.Empty : JsonLineBreakRegex.Replace(value, "\n");
        }

        private void PopulateEmptyCardProperty(Dictionary<string, PropertyDefValuePair> cardProperties,
            PropertyDef property, string key)
        {
            cardProperties[key] = new PropertyDefValuePair { Def = property, Value = string.Empty };
            foreach (var childProperty in property.Properties)
                PopulateEmptyCardProperty(cardProperties, childProperty,
                    key + PropertyDef.ObjectDelimiter + childProperty.Name);
        }

        private void PopulateCardSets(Dictionary<string, string> cardSets, JToken cardJToken, string defaultSetCode)
        {
            if (cardSets == null || cardJToken == null || string.IsNullOrEmpty(defaultSetCode))
            {
                Debug.LogError($"PopulateCardSets::MissingInput:{cardSets}:{defaultSetCode}:{cardJToken}");
                return;
            }

            var dataIdentifier = CardSetIdentifier;
            if (dataIdentifier.Contains('.'))
            {
                var childProcessorJToken = cardJToken;
                var parentNames = CardSetIdentifier.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < parentNames.Length - 1; i++)
                    (childProcessorJToken as JObject)?.TryGetValue(parentNames[i], out childProcessorJToken);
                cardJToken = childProcessorJToken;
                dataIdentifier = parentNames[^1];
            }

            if (CardSetsInList)
            {
                var setJTokens = new List<JToken>();
                try
                {
                    setJTokens = (cardJToken?[dataIdentifier] as JArray)?.ToList() ?? new List<JToken>();
                }
                catch
                {
                    Debug.LogWarning($"PopulateCardSets::BadCardSetIdentifier for {cardJToken}");
                }

                foreach (var setJToken in setJTokens)
                {
                    if (CardSetIsObject)
                    {
                        var setProperties = new Dictionary<string, PropertyDefValuePair>();
                        var setJObject = setJToken as JObject;

                        var setCodeDef = new PropertyDef(SetCodeIdentifier, PropertyType.String);
                        PopulateCardProperty(setProperties, setJObject, setCodeDef, setCodeDef.Name);
                        var setNameDef = new PropertyDef(SetNameIdentifier, PropertyType.String);
                        PopulateCardProperty(setProperties, setJObject, setNameDef, setNameDef.Name);

                        string setCode;
                        if (setProperties.TryGetValue(SetCodeIdentifier, out var setCodeEntry))
                            setCode = setCodeEntry.Value;
                        else
                            setCode = setJObject?.Value<string>(SetCodeIdentifier) ?? defaultSetCode;

                        string setName;
                        if (setProperties.TryGetValue(SetNameIdentifier, out var setNameEntry))
                            setName = setNameEntry.Value;
                        else
                            setName = setJObject?.Value<string>(SetNameIdentifier) ?? setCode;

                        cardSets[setCode] = setName;
                    }
                    else if (CardSetsInListIsCsv)
                    {
                        var code = setJToken.Value<string>() ?? defaultSetCode;
                        cardSets[code] = code;
                    }
                    else
                    {
                        string code;
                        string name;
                        if (setJToken.HasValues)
                        {
                            code = setJToken.Value<string>(dataIdentifier) ?? defaultSetCode;
                            name = setJToken.Value<string>(CardSetNameIdentifier) ?? code;
                        }
                        else
                        {
                            code = setJToken.ToString();
                            name = code;
                        }

                        cardSets[code] = name;
                    }
                }
            }
            else if (CardSetsInListIsCsv)
            {
                var codesCsv = cardJToken?.Value<string>(dataIdentifier) ?? defaultSetCode;
                var namesCsv = cardJToken?.Value<string>(CardSetNameIdentifier) ?? codesCsv;
                var codes = codesCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                var names = namesCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < codes.Length; i++)
                {
                    var code = codes[i];
                    var name = i < names.Length ? names[i] : code;
                    cardSets[code] = name;
                }
            }
            else if (CardSetIsObject)
            {
                JObject setJObject = null;
                try
                {
                    setJObject = cardJToken?[dataIdentifier] as JObject;
                }
                catch
                {
                    Debug.LogWarning($"PopulateCardSets::BadCardSetIdentifier for {cardJToken}");
                }

                var setCode = setJObject?.Value<string>(SetCodeIdentifier) ?? defaultSetCode;
                var setName = setJObject?.Value<string>(SetNameIdentifier) ?? setCode;
                cardSets[setCode] = setName;
            }
            else
            {
                var code = cardJToken?.Value<string>(dataIdentifier) ?? defaultSetCode;
                var name = cardJToken?.Value<string>(CardSetNameIdentifier) ?? code;
                cardSets[code] = name;
            }
        }

        private void LoadSetFromJToken(JToken setJToken, string defaultSetCode)
        {
            if (setJToken == null)
            {
                Debug.LogError("LoadSetFromJToken::NullSetJToken");
                return;
            }

            var setCode = setJToken.Value<string>(SetCodeIdentifier);
            if (string.IsNullOrEmpty(setCode))
            {
                Debug.LogError("LoadSetFromJToken::EmptySetCode");
                return;
            }

            var setName = setJToken.Value<string>(SetNameIdentifier) ?? setCode;
            var setCardsUrl = setJToken.Value<string>(SetCardsUrlIdentifier) ?? string.Empty;

            LoadedSets[setCode] = new Set(setCode, setName, setCardsUrl);

            var cards = setJToken.Value<JArray>(SetCardsIdentifier);
            if (cards == null)
                return;

            foreach (var jToken in cards)
                LoadCardFromJToken(jToken, setCode);
        }

        public void Add(UnityCard card, bool writeAllCardsJson = true)
        {
            var isReprint = CardNameIsUnique && CardNames.Contains(card.Name);
            if (!isReprint)
                CardNames.Add(card.Name);
            LoadedCards[card.Id] = card;

            if (!Sets.ContainsKey(card.SetCode))
                LoadedSets[card.SetCode] = new Set(card.SetCode, card.SetCode);

            if (writeAllCardsJson)
            {
                WriteAllCardsJson();
                NotifyContentChanged();
            }
            else
                ContentGeneration++;
        }

        public void WriteAllCardsJson()
        {
            var settings = new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                ReferenceLoopHandling = ReferenceLoopHandling.Serialize
            };
            var cards = JArray.FromObject(Cards.Values.ToList(), JsonSerializer.Create(settings));
            foreach (var cardToken in cards.OfType<JObject>())
            {
                if (cardToken.Value<bool?>("isBackFaceCard") ?? false)
                    continue;

                var hasBacksDefinition = cardToken["backs"] != null;
                var backs = cardToken["backs"] as JArray;
                var hasUsableBacks = backs?.Any(token => !string.IsNullOrEmpty(token.Value<string>())) ?? false;
                var backFaceId = cardToken.Value<string>("backFaceId") ?? string.Empty;

                if (!hasUsableBacks && !string.IsNullOrEmpty(backFaceId) && !hasBacksDefinition)
                    cardToken["backs"] = new JArray(backFaceId);
                else if (!hasUsableBacks)
                    cardToken.Remove("backs");

                cardToken.Remove("backFaceId");
            }

            File.WriteAllText(CardsFilePath, cards.ToString(Formatting.None));
        }

        public void Remove(Card card, bool writeAllCardsJson = true)
        {
            if (card?.Id != null)
                Remove(card.Id, writeAllCardsJson);
        }

        private void Remove(string cardId, bool writeAllCardsJson = true)
        {
            LoadedCards.Remove(cardId);
            if (writeAllCardsJson)
            {
                WriteAllCardsJson();
                NotifyContentChanged();
            }
            else
                ContentGeneration++;
        }

        [SuppressMessage("ReSharper", "ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator")]
        public IEnumerable<UnityCard> FilterCards(CardSearchFilters filters)
        {
            if (filters == null)
            {
                Debug.LogError("FilterCards::NullFilters");
                yield break;
            }

            foreach (var card in Cards.Values)
            {
                if (!string.IsNullOrEmpty(filters.Name) && !filters.Name.ToLowerInvariant().Split(
                        new[] { CardSearchFilters.Delimiter },
                        StringSplitOptions.RemoveEmptyEntries).All(card.Name.ToLowerInvariant().Contains))
                    continue;
                if (!string.IsNullOrEmpty(filters.Id) && !card.Id.ToLowerInvariant().Contains(filters.Id.ToLowerInvariant()))
                    continue;
                if (!string.IsNullOrEmpty(filters.SetCode) &&
                    !card.SetCode.ToLowerInvariant().Contains(filters.SetCode.ToLowerInvariant()))
                    continue;
                var propsMatch =
                    filters.StringProperties.All(filter => card.GetPropertyValueString(filter.Key)
                        .ToLowerInvariant().Contains(filter.Value.ToLowerInvariant()))
                    && filters.IntMinProperties.All(filter => card.GetPropertyValueInt(filter.Key) >= filter.Value)
                    && filters.IntMaxProperties.All(filter => card.GetPropertyValueInt(filter.Key) <= filter.Value)
                    && filters.BoolProperties.All(filter => card.GetPropertyValueBool(filter.Key) == filter.Value);
                foreach (var filter in filters.EnumProperties)
                {
                    var enumDef = Enums.FirstOrDefault(def => def.Property.Equals(filter.Key));
                    if (enumDef == null)
                    {
                        propsMatch = false;
                        continue;
                    }

                    if ((card.GetPropertyValueEnum(filter.Key) & filter.Value) != 0)
                        continue;
                    var propertyDef = CardProperties.FirstOrDefault(prop => prop.Name.Equals(filter.Key));
                    if (propertyDef != null)
                        propsMatch = propsMatch && (filter.Value == (1 << enumDef.Values.Count)) && propertyDef
                            .DisplayEmpty
                            .Equals(card.GetPropertyValueString(filter.Key));
                }

                if (propsMatch)
                    yield return card;
            }
        }

        public void ClearError()
        {
            Error = string.Empty;
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
