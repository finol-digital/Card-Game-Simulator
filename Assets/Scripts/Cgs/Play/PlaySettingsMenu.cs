/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.Localization;
using Cgs.Menu;
using JetBrains.Annotations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.UI;

namespace Cgs.Play
{
    public class PlaySettingsMenu : Modal
    {
        public const string NoAutoupdateErrorMessage = "This game has not configured a valid autoupdate url!";
        public const string NoRulesErrorMessage = "Rules Url does not exist for this game!";

        [SerializeField] Toggle autoStackCardsToggle;
        [SerializeField] Toggle doubleClickToViewStacksToggle;
        [SerializeField] Dropdown stackViewerOverlapDropdown;
        [SerializeField] Dropdown pieceSizeDropdown;
        [SerializeField] Toggle doubleClickToRollDiceToggle;
        [SerializeField] Toggle shakeToRollDiceToggle;
        [SerializeField] InputField dieFaceCountInputField;
        [SerializeField] Toggle showActionsMenuToggle;
        [SerializeField] Toggle alwaysLoadStartDecksToggle;
        [SerializeField] Toggle alwaysLoadLastSessionToggle;
        [SerializeField] Transform launchNativeButton;
        [SerializeField] Transform viewRulesButton;
        [SerializeField] ScrollRect scrollRect;

        public override bool IsBlocked => !IsFocused || dieFaceCountInputField.isFocused
                                                     || EventSystem.current.currentSelectedGameObject ==
                                                     dieFaceCountInputField.gameObject;

        protected void OnEnable()
        {
            InputSystem.actions.FindAction(Tags.SubMenuMenu).performed += InputMenu;
            InputSystem.actions.FindAction(Tags.PlayGameSettings).performed += InputCancel;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed += InputCancel;
        }

        // Poll for Vector2 inputs
        protected void Update()
        {
            if (IsBlocked)
                return;

            if (MoveAction?.WasPressedThisFrame() ?? false)
            {
                if (EventSystem.current.currentSelectedGameObject == null)
                    EventSystem.current.SetSelectedGameObject(autoStackCardsToggle.gameObject);
            }
            else if (PageAction?.WasPressedThisFrame() ?? false)
                ScrollPage(PageAction.ReadValue<Vector2>().y < 0);
        }

        public override void Show()
        {
            base.Show();
            autoStackCardsToggle.isOn = PlaySettings.AutoStackCards;
            doubleClickToViewStacksToggle.isOn = PlaySettings.DoubleClickToViewStacks;
            stackViewerOverlapDropdown.value = PlaySettings.StackViewerOverlap;
            pieceSizeDropdown.SetValueWithoutNotify((int)PlaySettings.PieceSize);
            doubleClickToRollDiceToggle.isOn = PlaySettings.DoubleClickToRollDice;
            shakeToRollDiceToggle.isOn = PlaySettings.ShakeToRollDice;
            dieFaceCountInputField.text = PlaySettings.DieFaceCount.ToString();
            showActionsMenuToggle.isOn = PlaySettings.ShowActionsMenu;
            // The remembered start-deck choice belongs to the game being played, and only games with start decks ask
            var game = CardGameManager.Current;
            alwaysLoadStartDecksToggle.gameObject.SetActive(game.GameStartDecks.Count > 0);
            alwaysLoadStartDecksToggle.SetIsOnWithoutNotify(PlaySettings.GetAlwaysLoadStartDecks(game.Id));
            alwaysLoadLastSessionToggle.SetIsOnWithoutNotify(PlaySettings.GetAlwaysLoadLastSession(game.Id));
#if CGS_SINGLEGAME && CGS_SINGLEPLAYER
            launchNativeButton.gameObject.SetActive(true);
            viewRulesButton.gameObject.SetActive(false);
#else
            launchNativeButton.gameObject.SetActive(false);
            viewRulesButton.gameObject.SetActive(true);
#endif
        }

        private void InputMenu(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

#if CGS_SINGLEGAME && CGS_SINGLEPLAYER
            LaunchNative();
#else
            ViewRules();
#endif
        }

        [UsedImplicitly]
        public void LaunchNative()
        {
            if (CardGameManager.Current.AutoUpdateUrl != null &&
                CardGameManager.Current.AutoUpdateUrl.IsWellFormedOriginalString())
                Application.OpenURL(Tags.NativeUri +
                                    UnityWebRequest.EscapeURL(CardGameManager.Current.AutoUpdateUrl.OriginalString));
            else
                CardGameManager.Instance.Messenger.Show(new UiMessage("play.no.autoupdate", NoAutoupdateErrorMessage));
        }

        [UsedImplicitly]
        public void ViewRules()
        {
            var rules = GameContent.GameContentPresentation.RulesUri(CardGameManager.Current);
            if (rules != null && rules.IsWellFormedOriginalString())
                Application.OpenURL(rules.OriginalString);
            else
                CardGameManager.Instance.Messenger.Show(new UiMessage("play.no.rules", NoRulesErrorMessage));
        }

        [UsedImplicitly]
        public void SetAutoStackCards(bool autoStackCards)
        {
            PlaySettings.AutoStackCards = autoStackCards;
        }

        [UsedImplicitly]
        public void SetDoubleClickToViewStacks(bool doubleClickToViewStacks)
        {
            PlaySettings.DoubleClickToViewStacks = doubleClickToViewStacks;
        }

        [UsedImplicitly]
        public void SetStackViewerOverlap(int stackViewerOverlap)
        {
            PlaySettings.StackViewerOverlap = stackViewerOverlap;
        }

        [UsedImplicitly]
        public void SetPieceSize(int size)
        {
            PlaySettings.PieceSize = PieceDisplayPolicy.Normalize(size);
        }

        [UsedImplicitly]
        public void SetShowActionsMenu(bool showActionsMenu)
        {
            PlaySettings.ShowActionsMenu = showActionsMenu;
        }

        [UsedImplicitly]
        public void SetDoubleClickToRollDice(bool doubleClickToRollDice)
        {
            PlaySettings.DoubleClickToRollDice = doubleClickToRollDice;
        }

        [UsedImplicitly]
        public void SetShakeToRollDice(bool shakeToRollDice)
        {
            PlaySettings.ShakeToRollDice = shakeToRollDice;
        }

        [UsedImplicitly]
        public void SetAlwaysLoadStartDecks(bool alwaysLoad)
        {
            PlaySettings.SetAlwaysLoadStartDecks(CardGameManager.Current.Id, alwaysLoad);
        }

        [UsedImplicitly]
        public void SetAlwaysLoadLastSession(bool alwaysLoad)
        {
            PlaySettings.SetAlwaysLoadLastSession(CardGameManager.Current.Id, alwaysLoad);
        }

        [UsedImplicitly]
        public void SetDieFaceCount(string dieFaceCount)
        {
            if (int.TryParse(dieFaceCount, out var intValue))
                PlaySettings.DieFaceCount = intValue;
        }

        private void ScrollPage(bool scrollDown)
        {
            scrollRect.verticalNormalizedPosition =
                Mathf.Clamp01(scrollRect.verticalNormalizedPosition + (scrollDown ? -0.1f : 0.1f));
        }

        private void InputCancel(InputAction.CallbackContext callbackContext)
        {
            if (IsBlocked)
                return;

            Hide();
        }

        protected void OnDisable()
        {
            InputSystem.actions.FindAction(Tags.SubMenuMenu).performed -= InputMenu;
            InputSystem.actions.FindAction(Tags.PlayGameSettings).performed -= InputCancel;
            InputSystem.actions.FindAction(Tags.PlayerCancel).performed -= InputCancel;
        }
    }
}
