/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using SFB;
using SimpleFileBrowser;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Menu
{
    public class CardGameEditorMenu : Modal
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        private Action _releaseBrowserBacksFolder;
#endif

        public const string DownloadBannerImage = "Download Banner Image";
        public const string DownloadBannerImagePrompt = "Enter banner image url...";
        public const string DownloadCardBackImage = "Download Card Back Image";
        public const string DownloadCardBackImagePrompt = "Enter card back image url...";
        public const string DownloadPlayMatImage = "Download PlayMat Image";
        public const string DownloadPlayMatImagePrompt = "Enter playmat image url...";
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        public const string ImportImage = "Import Image";
#else
        public const string SelectBannerImageFilePrompt = "Select Banner Image File";
        public const string SelectCardBackImageFilePrompt = "Select Card Back Image File";
        public const string SelectPlayMatImageFilePrompt = "Select PlayMat Image File";
#endif
        public const string ImportImageWarningMessage = "No image file selected for import!";
        public const string SelectFolderPrompt = "Select Folder";
        public const string ImportFolderWarningMessage = "No folder found for import! ";
        public const string ImportBackFailedWarningMessage = "Failed to find back: ";
        public const string CreationWarningMessage = "Failed to create the custom card game! ";
        public const string CreationCleanupErrorMessage = "Failed to both create and cleanup during creation! ";

        [SerializeField] GameObject downloadMenuPrefab;
        [SerializeField] List<InputField> inputFields;
        [SerializeField] Image bannerImage;
        [SerializeField] Image cardBackImage;
        [SerializeField] Image playMatImage;
        [SerializeField] Text backsFolderText;
        [SerializeField] Button saveButton;

        public GamesManagementMenu ParentMenu { get; set; }

        public override bool IsBlocked => base.IsBlocked || inputFields.Any(inputField => inputField.isFocused);

        private DownloadMenu Downloader =>
            _downloader ??= Instantiate(downloadMenuPrefab).GetOrAddComponent<DownloadMenu>();

        private DownloadMenu _downloader;

        [UsedImplicitly]
        public string GameName
        {
            get => _gameName;
            set
            {
                _gameName = value != null ? value.Replace("@", "") : string.Empty;
                if (!_gameName.Equals(inputFields[0].text))
                    inputFields[0].text = _gameName;
                ValidateCreateButton();
            }
        }

        private string _gameName = string.Empty;

        private UnityCardGame _game = new(null);

        [UsedImplicitly]
        public string Width
        {
            get => _width.ToString(CultureInfo.CurrentCulture);
            set
            {
                if (TryParseDimension(value, out var width))
                    _width = width;
                else
                    Debug.LogWarning("Attempted to set invalid card width: " + value);
            }
        }

        private float _width = 2.5f;

        [UsedImplicitly]
        public string Height
        {
            get => _height.ToString(CultureInfo.CurrentCulture);
            set
            {
                if (TryParseDimension(value, out var height))
                    _height = height;
                else
                    Debug.LogWarning("Attempted to set invalid card height: " + value);
            }
        }

        private float _height = 3.5f;

        private static bool TryParseDimension(string value, out float dimension)
        {
            // The editor supplies invariant defaults and saved sizes, while users enter local decimals.
            return (float.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out dimension) ||
                    float.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out dimension)) &&
                   dimension is > 0 and < 10;
        }

        [UsedImplicitly] public int BannerImageFileType { get; set; }

        [UsedImplicitly] public int CardBackImageFileType { get; set; }

        [UsedImplicitly] public int PlayMatImageFileType { get; set; }

        [UsedImplicitly] public string Copyright { get; set; }

        [UsedImplicitly] public string RulesUrl { get; set; }

        [UsedImplicitly] public string CardProperty { get; set; } = "description";

        [UsedImplicitly]
        public string BacksFolderPath
        {
            get => _backsFolderPath;
            set
            {
                if (!FileBrowserHelpers.DirectoryExists(value))
                {
                    Debug.LogWarning(ImportFolderWarningMessage + value);
                    CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.folder.missing", ImportFolderWarningMessage + value, ("detail", value)));
                    return;
                }

                _backsFolderPath = value;
#if UNITY_WEBGL && !UNITY_EDITOR
                LocalizedUiText.SetLiteral(backsFolderText, FileBrowserHelpers.GetFilename(value));
#else
                Cgs.Localization.LocalizedUiText.SetLiteral(backsFolderText, _backsFolderPath);
#endif
            }
        }

        private string _backsFolderPath = string.Empty;

        private bool _isEdit;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
            InputSystem.actions.FindAction(Tags.DecksPivot).performed += InputDownloadWeb;
            InputSystem.actions.FindAction(Tags.CardsFilter).performed += InputImportFile;
            InputSystem.actions.FindAction(Tags.DecksNew).performed += InputDownloadWebBack;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed += InputImportFileBack;
            InputSystem.actions.FindAction(Tags.PlayGameSub).performed += InputDownloadWebPlayMat;
            InputSystem.actions.FindAction(Tags.PlayGameAdd).performed += InputImportFilePlayMat;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
        }

        public void ShowNew()
        {
            Show();
            GameName = string.Empty;
            Width = "2.5";
            Height = "3.5";
            bannerImage.sprite = Resources.Load<Sprite>("Banner");
            BannerImageFileType = 0;
            cardBackImage.sprite = Resources.Load<Sprite>("CardBack");
            CardBackImageFileType = 0;
            playMatImage.sprite = Resources.Load<Sprite>("PlayMat");
            PlayMatImageFileType = 0;
            Copyright = string.Empty;
            RulesUrl = string.Empty;
            CardProperty = "description";
            ShowValuesInInputFields();
            _game = new UnityCardGame(CardGameManager.Instance);
            _isEdit = false;
        }

        // The fields only report what the user types, so they must be told the game's own values
        private void ShowValuesInInputFields()
        {
            // Same order as the serialized inputFields, after the name, which keeps itself up to date
            var values = new[] { Width, Height, Copyright, RulesUrl, CardProperty };
            for (var i = 0; i < values.Length; i++)
                inputFields[i + 1].text = values[i] ?? string.Empty;
        }

        public void ShowCurrent()
        {
            try
            {
                foreach (var report in Cgs.GameContent.GameContentPresentation.Diagnostics(CardGameManager.Current))
                {
                    foreach (var diagnostic in report.Diagnostics)
                        Debug.LogWarning($"Game-content localization [{report.Locale}] {diagnostic.Path}: {diagnostic.Message}");
                    if (report.Coverage != null)
                        Debug.Log($"Game-content localization [{report.Locale}]: {report.Coverage.Total - report.Coverage.Missing.Count}/{report.Coverage.Total} targets translated, {report.Coverage.Unknown.Count} unknown targets.");
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning("Game-content diagnostics unavailable: " + error.Message);
            }

            Show();
            GameName = CardGameManager.Current.Name;
            Width = CardGameManager.Current.CardSize.X.ToString(CultureInfo.InvariantCulture);
            Height = CardGameManager.Current.CardSize.Y.ToString(CultureInfo.InvariantCulture);
            bannerImage.sprite = CardGameManager.Current.BannerImageSprite;
            BannerImageFileType = CardGameManager.Current.BannerImageFileType.EndsWith("png") ? 0 : 1;
            cardBackImage.sprite = CardGameManager.Current.CardBackImageSprite;
            CardBackImageFileType = CardGameManager.Current.CardBackImageFileType.EndsWith("png") ? 0 : 1;
            playMatImage.sprite = CardGameManager.Current.PlayMatImageSprite;
            PlayMatImageFileType = CardGameManager.Current.PlayMatImageFilePath.EndsWith("png") ? 0 : 1;
            Copyright = CardGameManager.Current.Copyright;
            RulesUrl = CardGameManager.Current.RulesUrl?.ToString();
            CardProperty = CardGameManager.Current.CardPrimaryProperty;
            ShowValuesInInputFields();
            _game = new UnityCardGame(CardGameManager.Instance, GameName)
            {
                AutoUpdate = CardGameManager.Current.AutoUpdate,
                AutoUpdateUrl = CardGameManager.Current.AutoUpdateUrl,
                Localization = CardGameManager.Current.Localization,
                LocalizationSpecified = CardGameManager.Current.LocalizationSpecified,
                CardSize = CardGameManager.Current.CardSize,
                CardImageFileType = CardGameManager.Current.CardImageFileType,
                CardImageFileTypeIdentifier = CardGameManager.Current.CardImageFileTypeIdentifier,
                CardImageProperty = CardGameManager.Current.CardImageProperty,
                CardImageUrl = CardGameManager.Current.CardImageUrl,
                CardImageUrlOverrides = CardGameManager.Current.CardImageUrlOverrides,
                CardRotationDefault = CardGameManager.Current.CardRotationDefault,
                CardRotationIdentifier = CardGameManager.Current.CardRotationIdentifier,
                BannerImageFileType = CardGameManager.Current.BannerImageFileType,
                BannerImageUrl = CardGameManager.Current.BannerImageUrl,
                CardBackImageFileType = CardGameManager.Current.CardBackImageFileType,
                CardBackImageUrl = CardGameManager.Current.CardBackImageUrl,
                CardSetIdentifier = CardGameManager.Current.CardSetIdentifier,
                PlayMatImageFileType = CardGameManager.Current.PlayMatImageFileType,
                PlayMatImageUrl = CardGameManager.Current.PlayMatImageUrl,
                Copyright = CardGameManager.Current.Copyright,
                RulesUrl = CardGameManager.Current.RulesUrl,
                CardPrimaryProperty = CardGameManager.Current.CardPrimaryProperty,
                CardProperties = CardGameManager.Current.CardProperties
            };
            _isEdit = true;
        }

        #region Input

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            Hide();
        }

        private void InputDownloadWeb(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            DownloadBannerImageFromWeb();
        }

        private void InputImportFile(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ImportBannerImageFromFile();
        }

        private void InputDownloadWebBack(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            DownloadCardBackImageFromWeb();
        }

        private void InputImportFileBack(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ImportCardBackImageFromFile();
        }

        private void InputDownloadWebPlayMat(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            DownloadPlayMatImageFromWeb();
        }

        private void InputImportFilePlayMat(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            ImportPlayMatImageFromFile();
        }

        private void InputSubmit(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (saveButton.interactable)
                StartCreation();
        }

        #endregion

        #region Banner

        [UsedImplicitly]
        public void DownloadBannerImageFromWeb()
        {
            Downloader.Show(new UiMessage("images.download.banner", DownloadBannerImage),
                new UiMessage("images.download.banner.url", DownloadBannerImagePrompt), DownloadBannerImageFromWeb);
        }

        private IEnumerator DownloadBannerImageFromWeb(string url)
        {
            _game.BannerImageUrl = new Uri(url);
            yield return UpdateBannerImage();
        }

        [UsedImplicitly]
        public void ImportBannerImageFromFile()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            BrowserFileBrowser.OpenImage(new UiMessage("files.select.banner", SelectBannerImageFilePrompt),
                path => { if (this != null && isActiveAndEnabled) ImportBannerImageFromFile(path); });
#elif (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            MobileImagePicker.Pick(new UiMessage("images.import", ImportImage), ImportBannerImageFromFile);
#elif ENABLE_WINMD_SUPPORT
            ImportBannerImageFromFile(UwpFileBrowser.OpenFilePanel());
#elif UNITY_STANDALONE_LINUX
            var paths =
 StandaloneFileBrowser.OpenFilePanel(CgsLocalization.Text(new UiMessage("files.select.banner", SelectBannerImageFilePrompt)), string.Empty, string.Empty, false);
            if (paths.Length > 0)
                ImportBannerImageFromFile(paths[0]);
            else
                Debug.LogWarning(ImportImageWarningMessage);
#else
            StandaloneFileBrowser.OpenFilePanelAsync(CgsLocalization.Text(new UiMessage("files.select.banner", SelectBannerImageFilePrompt)), string.Empty, string.Empty, false,
                paths => { ImportBannerImageFromFile(paths?.Length > 0 ? paths[0] : string.Empty); });
#endif
        }
#if ENABLE_WINMD_SUPPORT
        private async void ImportBannerImageFromFile(string uri)
#else
        private void ImportBannerImageFromFile(string uri)
#endif
        {
            if (string.IsNullOrEmpty(uri))
            {
                Debug.LogWarning(ImportImageWarningMessage);
                return;
            }
#if ENABLE_WINMD_SUPPORT
            _game.BannerImageUrl = new Uri(await UnityFileMethods.CacheFileAsync(uri));
#elif UNITY_ANDROID || UNITY_IOS
            _game.BannerImageUrl = new Uri(UnityFileMethods.CacheFile(uri, "Banner.png"));
#else
            _game.BannerImageUrl = new Uri(UnityFileMethods.CacheFile(uri));
#endif
            StartCoroutine(UpdateBannerImage());
        }

        private IEnumerator UpdateBannerImage()
        {
            // NOTE: Memory Leak Potential
            Sprite newSprite = null;
            yield return UnityFileMethods.RunOutputCoroutine<Sprite>(
                UnityFileMethods.CreateAndOutputSpriteFromImageFile(_game.BannerImageUrl?.AbsoluteUri)
                , output => newSprite = output);
            if (newSprite != null)
                bannerImage.sprite = newSprite;
            else
                Debug.LogWarning(ImportImageWarningMessage);
        }

        #endregion

        #region CardBack

        [UsedImplicitly]
        public void DownloadCardBackImageFromWeb()
        {
            Downloader.Show(new UiMessage("images.download.back", DownloadCardBackImage),
                new UiMessage("images.download.back.url", DownloadCardBackImagePrompt), DownloadCardBackImageFromWeb);
        }

        private IEnumerator DownloadCardBackImageFromWeb(string url)
        {
            _game.CardBackImageUrl = new Uri(url);
            yield return UpdateCardBackImage();
        }

        [UsedImplicitly]
        public void ImportCardBackImageFromFile()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            BrowserFileBrowser.OpenImage(new UiMessage("files.select.back", SelectCardBackImageFilePrompt),
                path => { if (this != null && isActiveAndEnabled) ImportCardBackImageFromFile(path); });
#elif (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            MobileImagePicker.Pick(new UiMessage("images.import", ImportImage), ImportCardBackImageFromFile);
#elif ENABLE_WINMD_SUPPORT
            ImportCardBackImageFromFile(UwpFileBrowser.OpenFilePanel());
#elif UNITY_STANDALONE_LINUX
            var paths =
 StandaloneFileBrowser.OpenFilePanel(CgsLocalization.Text(new UiMessage("files.select.back", SelectCardBackImageFilePrompt)), string.Empty, string.Empty, false);
            if (paths.Length > 0)
                ImportCardBackImageFromFile(paths[0]);
            else
                Debug.LogWarning(ImportImageWarningMessage);
#else
            StandaloneFileBrowser.OpenFilePanelAsync(CgsLocalization.Text(new UiMessage("files.select.back", SelectCardBackImageFilePrompt)), string.Empty, string.Empty, false,
                paths => { ImportCardBackImageFromFile(paths?.Length > 0 ? paths[0] : string.Empty); });
#endif
        }
#if ENABLE_WINMD_SUPPORT
        private async void ImportCardBackImageFromFile(string uri)
#else
        private void ImportCardBackImageFromFile(string uri)
#endif
        {
            if (string.IsNullOrEmpty(uri))
            {
                Debug.LogWarning(ImportImageWarningMessage);
                return;
            }
#if ENABLE_WINMD_SUPPORT
            _game.CardBackImageUrl = new Uri(await UnityFileMethods.CacheFileAsync(uri));
#elif UNITY_ANDROID || UNITY_IOS
            _game.CardBackImageUrl = new Uri(UnityFileMethods.CacheFile(uri, "CardBack.png"));
#else
            _game.CardBackImageUrl = new Uri(UnityFileMethods.CacheFile(uri));
#endif
            StartCoroutine(UpdateCardBackImage());
        }

        private IEnumerator UpdateCardBackImage()
        {
            // NOTE: Memory Leak Potential
            Sprite newSprite = null;
            yield return UnityFileMethods.RunOutputCoroutine<Sprite>(
                UnityFileMethods.CreateAndOutputSpriteFromImageFile(_game.CardBackImageUrl?.AbsoluteUri)
                , output => newSprite = output);
            if (newSprite != null)
                cardBackImage.sprite = newSprite;
            else
                Debug.LogWarning(ImportImageWarningMessage);
        }

        #endregion

        #region PlayMat

        [UsedImplicitly]
        public void DownloadPlayMatImageFromWeb()
        {
            Downloader.Show(new UiMessage("images.download.playmat", DownloadPlayMatImage),
                new UiMessage("images.download.playmat.url", DownloadPlayMatImagePrompt), DownloadPlayMatImageFromWeb);
        }

        private IEnumerator DownloadPlayMatImageFromWeb(string url)
        {
            _game.PlayMatImageUrl = new Uri(url);
            yield return UpdatePlayMatImage();
        }

        [UsedImplicitly]
        public void ImportPlayMatImageFromFile()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            BrowserFileBrowser.OpenImage(new UiMessage("files.select.playmat", SelectPlayMatImageFilePrompt),
                path => { if (this != null && isActiveAndEnabled) ImportPlayMatImageFromFile(path); });
#elif (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            MobileImagePicker.Pick(new UiMessage("images.import", ImportImage), ImportPlayMatImageFromFile);
#elif ENABLE_WINMD_SUPPORT
            ImportPlayMatImageFromFile(UwpFileBrowser.OpenFilePanel());
#elif UNITY_STANDALONE_LINUX
            var paths =
 StandaloneFileBrowser.OpenFilePanel(CgsLocalization.Text(new UiMessage("files.select.playmat", SelectPlayMatImageFilePrompt)), string.Empty, string.Empty, false);
            if (paths.Length > 0)
                ImportPlayMatImageFromFile(paths[0]);
            else
                Debug.LogWarning(ImportImageWarningMessage);
#else
            StandaloneFileBrowser.OpenFilePanelAsync(CgsLocalization.Text(new UiMessage("files.select.playmat", SelectPlayMatImageFilePrompt)), string.Empty, string.Empty, false,
                paths => { ImportPlayMatImageFromFile(paths?.Length > 0 ? paths[0] : string.Empty); });
#endif
        }
#if ENABLE_WINMD_SUPPORT
        private async void ImportPlayMatImageFromFile(string uri)
#else
        private void ImportPlayMatImageFromFile(string uri)
#endif
        {
            if (string.IsNullOrEmpty(uri))
            {
                Debug.LogWarning(ImportImageWarningMessage);
                return;
            }
#if ENABLE_WINMD_SUPPORT
            _game.PlayMatImageUrl = new Uri(await UnityFileMethods.CacheFileAsync(uri));
#elif UNITY_ANDROID || UNITY_IOS
            _game.PlayMatImageUrl = new Uri(UnityFileMethods.CacheFile(uri, "PlayMat.png"));
#else
            _game.PlayMatImageUrl = new Uri(UnityFileMethods.CacheFile(uri));
#endif
            StartCoroutine(UpdatePlayMatImage());
        }

        private IEnumerator UpdatePlayMatImage()
        {
            // NOTE: Memory Leak Potential
            Sprite newSprite = null;
            yield return UnityFileMethods.RunOutputCoroutine<Sprite>(
                UnityFileMethods.CreateAndOutputSpriteFromImageFile(_game.PlayMatImageUrl?.AbsoluteUri)
                , output => newSprite = output);
            if (newSprite != null)
                playMatImage.sprite = newSprite;
            else
                Debug.LogWarning(ImportImageWarningMessage);
        }

        #endregion

        private void ValidateCreateButton()
        {
            saveButton.interactable = !string.IsNullOrEmpty(GameName);
        }

        [UsedImplicitly]
        public void StartCreation()
        {
            StartCoroutine(CreateGame());
        }

        private static List<PropertyDef> Of(string property)
        {
            var propertyDefs = new List<PropertyDef>();
            var textInfo = CultureInfo.CurrentCulture.TextInfo;
            var display = textInfo.ToTitleCase(property);
            var propertyDef = new PropertyDef(property, PropertyType.String, display);
            propertyDefs.Add(propertyDef);
            return propertyDefs;
        }

        // Card images and their urls can depend on any existing property, so editing a game must not drop them
        internal static List<PropertyDef> AddProperty(List<PropertyDef> existing, string property)
        {
            var propertyDefs = existing != null ? new List<PropertyDef>(existing) : new List<PropertyDef>();
            if (!string.IsNullOrWhiteSpace(property) && !propertyDefs.Exists(def => def.Name == property))
                propertyDefs.AddRange(Of(property));
            return propertyDefs;
        }

        private IEnumerator CreateGame()
        {
            ValidateCreateButton();
            if (!saveButton.interactable)
                yield break;

            var gameName = GameName.Trim().Replace("@", "");

            var unityCardGame = _game;
            if (_isEdit)
            {
                unityCardGame.Name = gameName;
                unityCardGame.CardSize = new Float2(_width, _height);
                unityCardGame.BannerImageFileType = BannerImageFileType == 0 ? "png" : "jpg";
                unityCardGame.CardBackImageFileType = CardBackImageFileType == 0 ? "png" : "jpg";
                unityCardGame.PlayMatImageFileType = PlayMatImageFileType == 0 ? "png" : "jpg";
                unityCardGame.Copyright = string.IsNullOrWhiteSpace(Copyright) ? "" : Copyright;
                unityCardGame.RulesUrl =
                    Uri.IsWellFormedUriString(RulesUrl, UriKind.Absolute) ? new Uri(RulesUrl) : null;
                unityCardGame.CardPrimaryProperty = string.IsNullOrWhiteSpace(CardProperty) ? "" : CardProperty;
                unityCardGame.CardProperties = AddProperty(unityCardGame.CardProperties, CardProperty);
            }
            else
            {
                unityCardGame = new UnityCardGame(CardGameManager.Instance, gameName)
                {
                    AutoUpdate = -1, CardSize = new Float2(_width, _height),
                    BannerImageFileType = BannerImageFileType == 0 ? "png" : "jpg",
                    BannerImageUrl = _game.BannerImageUrl,
                    CardBackImageFileType = CardBackImageFileType == 0 ? "png" : "jpg",
                    CardBackImageUrl = _game.CardBackImageUrl,
                    CardSetIdentifier = "setCode",
                    PlayMatImageFileType = PlayMatImageFileType == 0 ? "png" : "jpg",
                    PlayMatImageUrl = _game.PlayMatImageUrl,
                    Copyright = string.IsNullOrWhiteSpace(Copyright) ? "" : Copyright,
                    RulesUrl = Uri.IsWellFormedUriString(RulesUrl, UriKind.Absolute) ? new Uri(RulesUrl) : null,
                    CardPrimaryProperty = string.IsNullOrWhiteSpace(CardProperty) ? "" : CardProperty,
                    CardProperties = string.IsNullOrWhiteSpace(CardProperty)
                        ? new List<PropertyDef>()
                        : Of(CardProperty)
                };
            }

            if (!Directory.Exists(unityCardGame.GameDirectoryPath))
                Directory.CreateDirectory(unityCardGame.GameDirectoryPath);
            var defaultContractResolver = new DefaultContractResolver
                { NamingStrategy = new CamelCaseNamingStrategy() };
            var jsonSerializerSettings = new JsonSerializerSettings
            {
                ContractResolver = defaultContractResolver,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore
            };
            File.WriteAllText(unityCardGame.GameFilePath,
                JsonConvert.SerializeObject(unityCardGame, jsonSerializerSettings));

            if (!string.IsNullOrEmpty(BacksFolderPath) && FileBrowserHelpers.DirectoryExists(BacksFolderPath))
                CopyBacksFolder(unityCardGame);

            yield return CardGameManager.Instance.UpdateCardGame(unityCardGame);

            if (!string.IsNullOrEmpty(unityCardGame.Error))
            {
                Debug.LogWarning(CreationWarningMessage + unityCardGame.Error);
                try
                {
                    Directory.Delete(unityCardGame.GameDirectoryPath, true);
                }
                catch (Exception ex)
                {
                    Debug.LogError(CreationCleanupErrorMessage + ex.Message);
                }
            }
            else
            {
                CardGameManager.Instance.AllCardGames[unityCardGame.Id] = unityCardGame;
                CardGameManager.Instance.Select(unityCardGame.Id);
                Hide();
                ParentMenu?.Hide();
            }
        }

        [UsedImplicitly]
        public void SelectBacksFolder()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            BrowserFileBrowser.OpenFolder(new UiMessage("files.select.folder", SelectFolderPrompt), (path, release) =>
            {
                if (this == null || !isActiveAndEnabled)
                {
                    release();
                    return;
                }
                _releaseBrowserBacksFolder?.Invoke();
                _releaseBrowserBacksFolder = release;
                BacksFolderPath = path;
            });
#else
            FolderPicker.Pick(nameof(CardGameEditorMenu), new UiMessage("files.select.folder", SelectFolderPrompt),
                path =>
                {
                    // A closed menu rejects the folder, so the picker keeps the menu's earlier copy.
                    if (!this || !isActiveAndEnabled)
                        return false;
                    BacksFolderPath = path;
                    return true;
                });
#endif
        }

        private void CopyBacksFolder(UnityCardGame game)
        {
            var backsToImport = FileBrowserHelpers.GetEntriesInDirectory(BacksFolderPath, true)
                .Where(fileSystemEntry => !fileSystemEntry.IsDirectory &&
                                          !string.IsNullOrEmpty(fileSystemEntry.Extension) &&
                                          fileSystemEntry.Extension.EndsWith(game
                                              .CardBackImageFileType))
                .ToList();
            for (var i = 0; i < backsToImport.Count; i++)
            {
                try
                {
                    if (!Directory.Exists(game.BacksDirectoryPath))
                        Directory.CreateDirectory(game.BacksDirectoryPath);
                    FileBrowserHelpers.CopyFile(backsToImport[i].Path,
                        Path.Join(game.BacksDirectoryPath, backsToImport[i].Name));
                }
                catch
                {
                    Debug.LogWarning(ImportBackFailedWarningMessage + backsToImport[i].Name);
                    CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.back.missing", ImportBackFailedWarningMessage + backsToImport[i].Name, ("detail", backsToImport[i].Name)));
                }
            }
        }

        protected void OnDisable()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            _releaseBrowserBacksFolder?.Invoke();
            _releaseBrowserBacksFolder = null;
            _backsFolderPath = string.Empty;
            LocalizedUiText.SetLiteral(backsFolderText, string.Empty);
#endif
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
            InputSystem.actions.FindAction(Tags.DecksPivot).performed -= InputDownloadWeb;
            InputSystem.actions.FindAction(Tags.CardsFilter).performed -= InputImportFile;
            InputSystem.actions.FindAction(Tags.DecksNew).performed -= InputDownloadWebBack;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed -= InputImportFileBack;
            InputSystem.actions.FindAction(Tags.PlayGameSub).performed -= InputDownloadWebPlayMat;
            InputSystem.actions.FindAction(Tags.PlayGameAdd).performed -= InputImportFilePlayMat;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
        }
    }
}
