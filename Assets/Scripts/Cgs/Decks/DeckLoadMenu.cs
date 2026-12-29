/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using Cgs.GameContent;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cgs.Menu;
using Cgs.UI;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.Decks
{
    public delegate void OnDeckLoadedDelegate(UnityDeck loadedDeck);

    [RequireComponent(typeof(Modal))]
    public class DeckLoadMenu : SelectionPanel
    {
        public const string Untitled = "Untitled";

        private const string MissingCardsMessage =
            "Deck \"{0}\" is incomplete. Loaded cards: {1}. Missing cards: {2}.\n\n" +
            "These card names or IDs could not be found in this game:\n{3}\n\n" +
            "Check the deck list or update the game data before playing.";

        public const string DecInstructions =
            "//On each line, enter:\n//<Quantity> <Card Name>\n//For example:\n4 Super Awesome Card\n3 Less Awesome Card I Still Like\n1 Card That Is Situational";

        public const string HsdInstructions = "#Paste the deck string/code here";

        public const string LorInstructions = "#Paste the deck string/code here";

        public const string SvdInstructions = "#Paste the deck string/code here";

        public const string TxtInstructions =
            "### Instructions\n#On each line, enter:\n#<Quantity> <Card Name>\n#For example:\n4 Super Awesome Card\n3 Less Awesome Card I Still Like\n1 Card That Is Situational";

        public const string YdkInstructions = "#On each line, enter <Card Id>\n#Copy/Paste recommended";

        public const string DeletePrompt = "Are you sure you would like to delete this deck?";
        public const string ClearPrompt = "Clear the deck text?";
        public const string DeckDeleteErrorMessage = "There was an error while attempting to delete the deck: ";
        public const string DeckLoadErrorMessage = "There was an error while loading the deck: ";
        public const string DeckSaveErrorMessage = "There was an error saving the deck to file: ";

        [SerializeField] Button deleteFileButton;
        [SerializeField] Button editFileButton;
        [SerializeField] Button shareFileButton;
        [SerializeField] Button loadFromFileButton;

        [SerializeField] RectTransform newDeckPanel;
        [SerializeField] InputField nameInputField;
        [SerializeField] TMP_Text instructionsText;
        [SerializeField] TMP_InputField textInputField;

        private OnDeckLoadedDelegate _loadCallback;

        private string _selectedFilePath;

        private int _pasteRequest;

        private void InvalidatePaste(string _) => _pasteRequest++;

        private readonly SortedList<string, string> _deckFiles = new(StringComparer.CurrentCulture);

        private Modal Menu => _menu ??= gameObject.GetOrAddComponent<Modal>();

        private Modal _menu;

        private bool IsBlocked => Menu.IsBlocked || nameInputField.isFocused || textInputField.isFocused;

        private InputAction _moveAction;
        private InputAction _pageAction;
        private InputAction _shiftAction;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.DecksNew).performed += InputDecksNew;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed += InputDecksLoad;
            InputSystem.actions.FindAction(Tags.SubMenuCopyShare).performed += InputCopyShare;
            InputSystem.actions.FindAction(Tags.SubMenuFocusPrevious).performed += InputFocusName;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed += InputFocusText;
            InputSystem.actions.FindAction(Tags.SubMenuPaste).performed += InputPaste;
            InputSystem.actions.FindAction(Tags.PlayerDelete).performed += InputDelete;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
            textInputField.onValueChanged.AddListener(InvalidatePaste);
        }

        protected void Start()
        {
            _moveAction = InputSystem.actions.FindAction(Tags.PlayerMove);
            _pageAction = InputSystem.actions.FindAction(Tags.PlayerPage);
            _shiftAction = InputSystem.actions.FindAction(Tags.SubMenuShift);
        }

        // Poll for Vector2 inputs
        protected void Update()
        {
            if (IsBlocked || newDeckPanel.gameObject.activeSelf)
                return;

            var pageVertical = _pageAction?.ReadValue<Vector2>().y ?? 0;
            if (Mathf.Abs(pageVertical) > 0)
            {
                var delta = pageVertical * Time.deltaTime;
                ScrollRect.verticalNormalizedPosition = Mathf.Clamp01(ScrollRect.verticalNormalizedPosition + delta);
            }

            if (!(_moveAction?.WasPressedThisFrame() ?? false))
                return;
            var moveVertical = _moveAction.ReadValue<Vector2>().y;
            switch (moveVertical)
            {
                case > 0:
                    SelectPrevious();
                    break;
                case < 0:
                    SelectNext();
                    break;
            }
        }

        public void Show(OnDeckLoadedDelegate loadCallback = null, string originalName = null,
            string originalText = null)
        {
            Menu.Show();
            _loadCallback = loadCallback;
            _selectedFilePath = string.Empty;

            BuildDeckFileSelectionOptions();

            nameInputField.text = originalName ?? Deck.DefaultName;
            textInputField.text = originalText ?? string.Empty;
            _pasteRequest++;
            switch (CardGameManager.Current.DeckFileType)
            {
                case DeckFileType.Dec:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.dec", DecInstructions));
                    break;
                case DeckFileType.Hsd:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.code", HsdInstructions));
                    break;
                case DeckFileType.Lor:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.code", LorInstructions));
                    break;
                case DeckFileType.Svd:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.code", SvdInstructions));
                    break;
                case DeckFileType.Ydk:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.ydk", YdkInstructions));
                    break;
                case DeckFileType.Txt:
                default:
                    LocalizedUiText.Set(instructionsText, new UiMessage("decks.instructions.txt", TxtInstructions));
                    break;
            }

            HideNewDeckPanel();
        }

        /// <summary>
        /// The decks this menu offers for <paramref name="game"/>: the player's saved decks and the game's built-in decks,
        /// which are stored outside the decks directory.
        /// </summary>
        internal static IEnumerable<string> GetDeckFilePaths(UnityCardGame game)
        {
            var filePaths = Directory.Exists(game.DecksDirectoryPath)
                ? Directory.GetFiles(game.DecksDirectoryPath)
                : Array.Empty<string>();
            return BuiltInGameContent.DeckChoices(game,
                filePaths.Where(path => GetFileTypeFromPath(path) == game.DeckFileType));
        }

        private void BuildDeckFileSelectionOptions()
        {
            _deckFiles.Clear();
            var game = CardGameManager.Current;
            foreach (var filePath in GetDeckFilePaths(game))
                _deckFiles[filePath] = GetNameFromPath(filePath);

            if (!_deckFiles.ContainsKey(_selectedFilePath))
                _selectedFilePath = string.Empty;
            Rebuild(_deckFiles, SelectFile, _selectedFilePath, bindLabel: (label, path, deckName) =>
                GameContentText.Set(label, game, display =>
                {
                    var authored = AuthoredDeckFiles.AuthoredName(game, path);
                    return display.DeckName(authored ?? deckName, authored != null);
                }));

            editFileButton.interactable = !string.IsNullOrEmpty(_selectedFilePath);
            shareFileButton.interactable = !string.IsNullOrEmpty(_selectedFilePath);
            deleteFileButton.interactable = !string.IsNullOrEmpty(_selectedFilePath) && !BuiltInGameContent.IsManagedDeck(game, _selectedFilePath);
            loadFromFileButton.interactable = !string.IsNullOrEmpty(_selectedFilePath);
        }

        [UsedImplicitly]
        public void SelectFile(Toggle toggle, string deckFilePath)
        {
            if (string.IsNullOrEmpty(deckFilePath))
            {
                _selectedFilePath = string.Empty;
                editFileButton.interactable = false;
                shareFileButton.interactable = false;
                deleteFileButton.interactable = false;
                loadFromFileButton.interactable = false;
                return;
            }

            if (toggle != null && toggle.isOn)
            {
                _selectedFilePath = deckFilePath;
                editFileButton.interactable = true;
                shareFileButton.interactable = true;
                deleteFileButton.interactable = !BuiltInGameContent.IsManagedDeck(CardGameManager.Current, deckFilePath);
                loadFromFileButton.interactable = true;
            }
            else if (toggle != null && !toggle.group.AnyTogglesOn() && _selectedFilePath.Equals(deckFilePath))
                LoadFromFileAndHide();
        }

        private static string GetNameFromPath(string filePath)
        {
            var startNameIndex = filePath.LastIndexOf(Path.DirectorySeparatorChar) + 1;
            var endNameIndex = filePath.LastIndexOf('.');
            return filePath.Substring(startNameIndex, endNameIndex > 0 ? endNameIndex - startNameIndex : 0);
        }

        private static DeckFileType GetFileTypeFromPath(string filePath)
        {
            var deckFileType = DeckFileType.Txt;
            var extension = filePath[(filePath.LastIndexOf('.') + 1)..];
            if (extension.Equals(nameof(DeckFileType.Dec), StringComparison.OrdinalIgnoreCase))
                deckFileType = DeckFileType.Dec;
            else if (extension.Equals(nameof(DeckFileType.Hsd), StringComparison.OrdinalIgnoreCase))
                deckFileType = DeckFileType.Hsd;
            else if (extension.Equals(nameof(DeckFileType.Lor), StringComparison.OrdinalIgnoreCase))
                deckFileType = DeckFileType.Lor;
            else if (extension.Equals(nameof(DeckFileType.Ydk), StringComparison.OrdinalIgnoreCase))
                deckFileType = DeckFileType.Ydk;
            else if (extension.Equals(nameof(DeckFileType.Svd), StringComparison.OrdinalIgnoreCase))
                deckFileType = DeckFileType.Svd;
            return deckFileType;
        }

        private void InputDelete(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!newDeckPanel.gameObject.activeSelf && deleteFileButton.gameObject.activeSelf)
                PromptForDeleteFile();
            else if (newDeckPanel.gameObject.activeSelf && EventSystem.current.currentSelectedGameObject == null)
                PromptForClear();
        }

        [UsedImplicitly]
        public void PromptForDeleteFile()
        {
            CardGameManager.Instance.Messenger.Prompt(new UiMessage("decks.delete", DeletePrompt), DeleteFile);
        }

        [UsedImplicitly]
        public void DeleteFile()
        {
            if (BuiltInGameContent.IsManagedDeck(CardGameManager.Current, _selectedFilePath))
                return;
            try
            {
                AuthoredDeckFiles.Revoke(CardGameManager.Current, _selectedFilePath);
                File.Delete(_selectedFilePath);
            }
            catch (Exception e)
            {
                Debug.LogError(DeckDeleteErrorMessage + e);
            }

            _selectedFilePath = string.Empty;
            BuildDeckFileSelectionOptions();
        }

        private void InputDecksLoad(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!newDeckPanel.gameObject.activeSelf && loadFromFileButton.gameObject.activeSelf)
                Edit();
        }

        [UsedImplicitly]
        public void Edit()
        {
            if (string.IsNullOrEmpty(_selectedFilePath) || !File.Exists(_selectedFilePath))
            {
                Debug.LogError("Edit missing _selectedFilePath!");
                return;
            }

            newDeckPanel.gameObject.SetActive(true);
            _pasteRequest++;

            try
            {
                nameInputField.text = GetNameFromPath(_selectedFilePath);
                textInputField.text = File.ReadAllText(_selectedFilePath);
            }
            catch
            {
                Debug.LogWarning("Edit had _selectedFilePath but failed to load it");
            }
        }

        private void InputCopyShare(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!newDeckPanel.gameObject.activeSelf && shareFileButton.gameObject.activeSelf)
                Share();
        }

        [UsedImplicitly]
        public void Share()
        {
            try
            {
                var shareText = File.ReadAllText(_selectedFilePath);
                TextSharing.CopyOrShare(shareText, CardGameManager.Instance.Messenger.ShowSharingStatus,
                    DeckSaveMenu.DeckCopiedMessage);
            }
            catch (Exception e)
            {
                Debug.LogError(DeckLoadErrorMessage + e);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.deck.load", DeckLoadErrorMessage + e.Message, ("detail", e.Message)));
            }
        }

        [UsedImplicitly]
        public void LoadFromFileAndHide()
        {
            try
            {
                var newDeck = UnityDeck.LoadFile(CardGameManager.Current, _selectedFilePath, _deckFiles[_selectedFilePath]);
                ShowMissingCardsWarning(newDeck);
                _loadCallback?.Invoke(newDeck);
                Hide();
            }
            catch (Exception e)
            {
                Debug.LogError(DeckLoadErrorMessage + e);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.deck.load", DeckLoadErrorMessage + e.Message, ("detail", e.Message)));
            }
        }

        public static void ShowMissingCardsWarning(UnityDeck deck)
        {
            var missing = deck.MissingCards;
            if (missing.Count == 0)
                return;

            var missingCount = missing.Values.Sum();
            var missingCards = string.Join("\n", missing.Select(card => $"{card.Value} × {card.Key}"));
            var loadedCount = deck.Cards.Count;
            var message = string.Format(MissingCardsMessage, deck.Name, loadedCount, missingCount, missingCards);
            CardGameManager.Instance.Messenger.Show(GameContentMessage.Create(CardGameManager.Current, display =>
                UiMessage.With("decks.load.missing", message,
                    ("deckName", display.DeckName(deck.Name, deck.AuthoredName != null)), ("loadedCount", loadedCount),
                    ("missingCount", missingCount), ("cards", missingCards))));
        }

        private void InputDecksNew(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (!newDeckPanel.gameObject.activeSelf)
                ShowNewDeckPanel();
        }

        [UsedImplicitly]
        public void ShowNewDeckPanel()
        {
            newDeckPanel.gameObject.SetActive(true);
            nameInputField.text = Untitled;
            textInputField.text = string.Empty;
            _pasteRequest++;
        }

        private void InputFocusName(InputAction.CallbackContext callbackContext)
        {
            if (Menu.IsBlocked)
                return;

            if (newDeckPanel.gameObject.activeSelf)
                nameInputField.ActivateInputField();
        }

        [UsedImplicitly]
        public void ValidateDeckName(string deckName)
        {
            nameInputField.text = UnityFileMethods.GetSafeFileName(deckName);
        }

        private void InputFocusText(InputAction.CallbackContext callbackContext)
        {
            if (Menu.IsBlocked || _shiftAction?.ReadValue<float>() > 0.9f)
                return;

            if (newDeckPanel.gameObject.activeSelf)
                textInputField.ActivateInputField();
        }

        [UsedImplicitly]
        public void PromptForClear()
        {
            CardGameManager.Instance.Messenger.Prompt(new UiMessage("decks.clear", ClearPrompt), Clear);
        }

        private void Clear()
        {
            textInputField.text = string.Empty;
            _pasteRequest++;
        }

        private void InputPaste(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (newDeckPanel.gameObject.activeSelf && EventSystem.current.currentSelectedGameObject == null)
                PasteClipboardIntoText();
        }

        [UsedImplicitly]
        public void PasteClipboardIntoText()
        {
            // Browsers read the clipboard asynchronously; any edit, clear, or new deck meanwhile cancels this paste.
            var request = ++_pasteRequest;
            TextSharing.Paste(text =>
            {
                if (!this || !isActiveAndEnabled || request != _pasteRequest)
                    return;
                textInputField.text = text;
            }, error =>
            {
                if (!this || !isActiveAndEnabled || request != _pasteRequest)
                    return;
                CardGameManager.Instance.Messenger.ShowSharingStatus(error);
            });
        }

        [UsedImplicitly]
        public void EnableSubmit()
        {
            if (!EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(null);
        }

        private void InputSubmit(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            switch (newDeckPanel.gameObject.activeSelf)
            {
                case true when EventSystem.current.currentSelectedGameObject == null:
                    DoSaveDontOverwrite();
                    break;
                case false when loadFromFileButton.interactable:
                    LoadFromFileAndHide();
                    break;
            }
        }

        [UsedImplicitly]
        public void DoSaveDontOverwrite()
        {
            var filePathFinder = new UnityDeck(CardGameManager.Current, nameInputField.text,
                CardGameManager.Current.DeckFileType);
            if (File.Exists(filePathFinder.FilePath))
                CardGameManager.Instance.StartCoroutine(WaitToPromptOverwrite());
            else
                DoSave();
        }

        private IEnumerator WaitToPromptOverwrite()
        {
            yield return null;
            CardGameManager.Instance.Messenger.Ask(new UiMessage("decks.overwrite", DeckSaveMenu.OverWriteDeckPrompt), null, DoSave);
        }

        private void DoSave()
        {
            var filePathFinder = new UnityDeck(CardGameManager.Current, nameInputField.text,
                CardGameManager.Current.DeckFileType);
            try
            {
                if (!Directory.Exists(CardGameManager.Current.DecksDirectoryPath))
                    Directory.CreateDirectory(CardGameManager.Current.DecksDirectoryPath);
                AuthoredDeckFiles.WriteUserFile(CardGameManager.Current, filePathFinder.FilePath, textInputField.text);
                _selectedFilePath = filePathFinder.FilePath;

                HideNewDeckPanel();
                BuildDeckFileSelectionOptions();
                foreach (var path in _deckFiles.Keys)
                    Debug.Log(path);

                LoadFromFileAndHide();
            }
            catch (Exception e)
            {
                Debug.LogError(DeckSaveErrorMessage + e);
            }
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (newDeckPanel.gameObject.activeSelf)
                HideNewDeckPanel();
            else
                Hide();
        }

        [UsedImplicitly]
        public void HideNewDeckPanel()
        {
            newDeckPanel.gameObject.SetActive(false);
            // A paste still pending from this editing session must not reach a later one
            _pasteRequest++;
        }

        [UsedImplicitly]
        public void Hide()
        {
            Menu.Hide();
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.DecksNew).performed -= InputDecksNew;
            InputSystem.actions.FindAction(Tags.DecksLoad).performed -= InputDecksLoad;
            InputSystem.actions.FindAction(Tags.SubMenuCopyShare).performed -= InputCopyShare;
            InputSystem.actions.FindAction(Tags.SubMenuFocusPrevious).performed -= InputFocusName;
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed -= InputFocusText;
            InputSystem.actions.FindAction(Tags.SubMenuPaste).performed -= InputPaste;
            InputSystem.actions.FindAction(Tags.PlayerDelete).performed -= InputDelete;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
            textInputField.onValueChanged.RemoveListener(InvalidatePaste);
            // Closing the menu ends the editing session, so cancel any pending paste
            _pasteRequest++;
        }
    }
}
