/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using System;
using System.IO;
using Cgs.Menu;
using FinolDigital.Cgs.Json;
using FinolDigital.Cgs.Json.Unity;
using JetBrains.Annotations;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;
#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections;
using UnityEngine.Networking;
#endif

namespace Cgs.Decks
{
    public delegate void OnDeckSavedDelegate(Deck savedDeck);

    public class DeckSaveMenu : Modal
    {
        public const string DeckCopiedMessage = "The text for this deck has been copied to the clipboard.";
        public const string OverWriteDeckPrompt = "A deck with that name already exists. Overwrite?";
        public const string DeckSaveErrorMessage = "There was an error saving the deck to file: ";
        public const string DeckPrintErrorMessage = "There was an error printing the deck as pdf: ";
        public const string DeckPrintOpenErrorMessage = "Unable to open the deck pdf! ";
        public const string DeckPrintOpenPathErrorMessage = "Please check: ";

        [SerializeField] InputField nameInputField;
        [SerializeField] TMP_Text textOutputArea;

        private UnityDeck _currentDeck;
        private OnNameChangeDelegate _nameChangeCallback;
        private OnDeckSavedDelegate _deckSaveCallback;
        private bool _doesAutoOverwrite;

        public override bool IsBlocked => base.IsBlocked || nameInputField.isFocused;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed += InputFocus;
            InputSystem.actions.FindAction(Tags.SubMenuPaste).performed += InputPaste;
            InputSystem.actions.FindAction(Tags.SubMenuCopyShare).performed += InputCopyShare;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed += InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        public void Show(UnityDeck deckToShow, OnNameChangeDelegate nameChangeCallback = null,
            OnDeckSavedDelegate deckSaveCallback = null, bool overwrite = false)
        {
            Show();
            _currentDeck = deckToShow ?? new UnityDeck(CardGameManager.Current);
            _nameChangeCallback = nameChangeCallback;
            _deckSaveCallback = deckSaveCallback;
            _doesAutoOverwrite = overwrite;
            nameInputField.text = _currentDeck.Name;
            textOutputArea.text = _currentDeck.ToString();
        }

        private void InputFocus(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            nameInputField.ActivateInputField();
        }

        [UsedImplicitly]
        public void ChangeName(string newName)
        {
            if (_currentDeck == null)
                return;
            if (newName != _currentDeck.Name)
                _currentDeck.ClearAuthoredName();
            if (_nameChangeCallback != null)
                newName = _nameChangeCallback(newName);
            if (!string.IsNullOrEmpty(newName))
                nameInputField.text = newName;
            var deck = new UnityDeck(CardGameManager.Current, newName, CardGameManager.Current.DeckFileType);
            foreach (var card in _currentDeck.Cards)
                deck.Add((UnityCard)card);
            textOutputArea.text = deck.ToString();
        }

        private void InputPaste(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (EventSystem.current.currentSelectedGameObject == null)
                PrintPdf();
        }

        [UsedImplicitly]
        public void PrintPdf()
        {
            _currentDeck.Name = nameInputField.text;
            var deck = _currentDeck;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!_isPrinting)
                StartCoroutine(PrintBrowserPdf(deck));
#else
            Uri pdfUri = null;
            try
            {
                pdfUri = deck.PrintPdf();
            }
            catch (Exception e)
            {
                ShowPrintError(e);
            }

            OpenPrintedPdf(pdfUri);
#endif
        }

        private static void ShowPrintError(Exception e)
        {
            Debug.LogError(DeckPrintErrorMessage + e.Message + e.StackTrace);
            CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.deck.print",
                DeckPrintErrorMessage + e.Message, ("detail", e.Message)));
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        private bool _isPrinting;

        // Web builds free memory only between frames, so print one new card image per frame.
        private System.Collections.IEnumerator PrintBrowserPdf(UnityDeck deck)
        {
            _isPrinting = true;
            Uri pdfUri = null;
            var export = deck.PrintJpegPdfAcrossFrames(uri => pdfUri = uri);
            while (true)
            {
                try
                {
                    if (!export.MoveNext())
                        break;
                }
                catch (Exception e)
                {
                    _isPrinting = false;
                    ShowPrintError(e);
                    OpenPrintedPdf(null);
                    yield break;
                }

                yield return export.Current;
            }

            _isPrinting = false;
            OpenPrintedPdf(pdfUri);
        }

#endif

        private void OpenPrintedPdf(Uri pdfUri)
        {
            if (pdfUri == null || !pdfUri.IsAbsoluteUri)
            {
                Debug.LogError(DeckPrintOpenErrorMessage);
                CardGameManager.Instance.Messenger.Show(new UiMessage("errors.pdf.open", DeckPrintOpenErrorMessage));
                return;
            }

#if ENABLE_WINMD_SUPPORT
            UnityEngine.WSA.Application.InvokeOnUIThread(async () => {
                try
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(pdfUri.LocalPath);
                    if (file != null)
                    {
                        // Launch the retrieved file
                        var success = await Windows.System.Launcher.LaunchFileAsync(file);
                        if (!success)
                        {
                            Debug.LogError(DeckPrintOpenPathErrorMessage + pdfUri.LocalPath);
                            CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.check.path", DeckPrintOpenPathErrorMessage + pdfUri.LocalPath, ("detail", pdfUri.LocalPath)));
                        }
                    }
                    else
                    {
                        Debug.LogError(DeckPrintOpenPathErrorMessage + pdfUri.LocalPath);
                        CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.check.path", DeckPrintOpenPathErrorMessage + pdfUri.LocalPath, ("detail", pdfUri.LocalPath)));
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError(e.Message + e.StackTrace);
                    CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.check.path", DeckPrintOpenPathErrorMessage + pdfUri.LocalPath, ("detail", pdfUri.LocalPath)));
                }
            }, false);
#elif UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                BrowserFileBrowser.Download(pdfUri.LocalPath);
            }
            catch (IOException e)
            {
                Debug.LogError(DeckPrintOpenPathErrorMessage + e.Message);
                CardGameManager.Instance.Messenger.Show(UiMessage.With("errors.check.path",
                    DeckPrintOpenPathErrorMessage + e.Message, ("detail", e.Message)));
            }
#elif UNITY_ANDROID && !UNITY_EDITOR
            StartCoroutine(OpenPdf(pdfUri));
#elif UNITY_IOS && !UNITY_EDITOR
            TextSharing.ShareFile(pdfUri.LocalPath, CardGameManager.Instance.Messenger.ShowSharingStatus, "application/pdf");
#else
            Application.OpenURL(pdfUri.AbsoluteUri);
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        public IEnumerator OpenPdf(Uri uri)
        {
            using var uwr = new UnityWebRequest(uri, UnityWebRequest.kHttpVerbGET);
            var path = Path.Combine( Application.temporaryCachePath, "temp.pdf" );
            uwr.downloadHandler = new DownloadHandlerFile( path );
            yield return uwr.SendWebRequest();
            if (uwr.result != UnityWebRequest.Result.Success)
            {
                CardGameManager.Instance.Messenger.ShowSharingStatus(TextSharing.FileReadErrorMessage);
                yield break;
            }

            TextSharing.ShareFile(path, CardGameManager.Instance.Messenger.ShowSharingStatus, "application/pdf");
        }
#endif

        private void InputCopyShare(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            if (EventSystem.current.currentSelectedGameObject == null)
                Share();
        }

        [UsedImplicitly]
        public void Share()
        {
            var shareText = textOutputArea.text;
            TextSharing.CopyOrShare(shareText, CardGameManager.Instance.Messenger.ShowSharingStatus, DeckCopiedMessage);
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

            if (EventSystem.current.currentSelectedGameObject == null)
                AttemptSaveAndHide();
        }

        [UsedImplicitly]
        public void AttemptSaveAndHide()
        {
            var filePathFinder = new UnityDeck(CardGameManager.Current, nameInputField.text,
                CardGameManager.Current.DeckFileType);
            if (!_doesAutoOverwrite && File.Exists(filePathFinder.FilePath))
                CardGameManager.Instance.Messenger.Prompt(new UiMessage("decks.overwrite", OverWriteDeckPrompt), SaveToFile);
            else
                SaveToFile();

            Hide();
        }

        [UsedImplicitly]
        public void SaveToFile()
        {
            _currentDeck.Name = nameInputField.text;
            SaveToFile(_currentDeck, _deckSaveCallback);
        }

        private static void SaveToFile(UnityDeck deck, OnDeckSavedDelegate deckSaveCallback = null)
        {
            try
            {
                if (!Directory.Exists(CardGameManager.Current.DecksDirectoryPath))
                    Directory.CreateDirectory(CardGameManager.Current.DecksDirectoryPath);
                deck.ClearAuthoredName();
                AuthoredDeckFiles.WriteUserFile(CardGameManager.Current, deck.FilePath, deck.ToString());
            }
            catch (Exception e)
            {
                Debug.LogError(DeckSaveErrorMessage + e.Message);
            }

            deckSaveCallback?.Invoke(deck);
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            CancelAndHide();
        }

        [UsedImplicitly]
        public void CancelAndHide()
        {
            _nameChangeCallback?.Invoke(_currentDeck.Name);
            Hide();
        }

        protected void OnDisable()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // Closing the menu stops its coroutines, including a print in progress
            _isPrinting = false;
#endif
            InputSystem.actions.FindAction(Tags.SubMenuFocusNext).performed -= InputFocus;
            InputSystem.actions.FindAction(Tags.SubMenuPaste).performed -= InputPaste;
            InputSystem.actions.FindAction(Tags.SubMenuCopyShare).performed -= InputCopyShare;
            InputSystem.actions.FindAction(Tags.PlayerSubmit).performed -= InputSubmit;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
