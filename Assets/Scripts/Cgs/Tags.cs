/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

namespace Cgs
{
    public static class Tags
    {
        public const string CardGameManager = "CardGameManager";
        public const string CardViewer = "CardViewer";
        public const string PlayableViewer = "PlayableViewer";

        public const int MainMenuSceneIndex = 0;
        public const int PlayModeSceneIndex = 1;
        public const int DeckEditorSceneIndex = 2;
        public const int CardsExplorerSceneIndex = 3;
        public const int SettingsSceneIndex = 4;

        public const string PlayerMove = "Player/Move";
        public const string PlayerPage = "Player/Page";

        public const string PlayerCancel = "Player/Cancel";
        public const string PlayerDelete = "Player/Delete";
        public const string PlayerSubmit = "Player/Submit";

        public const string CardMove = "Card/Move";
        public const string CardRotate = "Card/Rotate";
        public const string CardTap = "Card/Tap";
        public const string CardFlip = "Card/Flip";

        public const string ViewerZoom = "Viewer/Zoom";
        public const string ViewerSelectPrevious = "Viewer/SelectPrevious";
        public const string ViewerSelectNext = "Viewer/SelectNext";
        public const string ViewerLess = "Viewer/Less";
        public const string ViewerMore = "Viewer/More";

        public const string CardsGamesManagementMenu = "Cards/GamesManagementMenu";
        public const string CardsNew = "Cards/New";
        public const string CardsEdit = "Cards/Edit";
        public const string CardsSort = "Cards/Sort";
        public const string CardsFilter = "Cards/Filter";
        public const string CardsPagePrevious = "Cards/PagePrevious";
        public const string CardsPageNext = "Cards/PageNext";

        public const string DecksPivot = "Decks/Pivot";
        public const string DecksNew = "Decks/New";
        public const string DecksLoad = "Decks/Load";
        public const string DecksSave = "Decks/Save";

        public const string PlayGameHelp = "PlayGame/Help";
        public const string PlayGameMenu = "PlayGame/Menu";
        public const string PlayGameSettings = "PlayGame/Settings";
        public const string PlayGameDie = "PlayGame/Die";
        public const string PlayGameCounter = "PlayGame/Counter";
        public const string PlayGameToggleZoomRotation = "PlayGame/ToggleZoomRotation";
        public const string PlayGameSub = "PlayGame/Sub";
        public const string PlayGameAdd = "PlayGame/Add";
        public const string PlayGameAction0 = "PlayGame/Action0";
        public const string PlayGameAction1 = "PlayGame/Action1";

        public const string MainMenuGamesManagementMenu = "MainMenu/GamesManagementMenu";
        public const string MainMenuSettings = "MainMenu/Settings";
        public const string MainMenuExploreCards = "MainMenu/ExploreCards";
        public const string MainMenuEditDeck = "MainMenu/EditDeck";
        public const string MainMenuJoinGame = "MainMenu/JoinGame";
        public const string MainMenuStartGame = "MainMenu/StartGame";

        public const string SubMenuMenu = "SubMenu/Menu";
        public const string SubMenuNo = "SubMenu/No";
        public const string SubMenuAlways = "SubMenu/Always";
        public const string SubMenuHost = "SubMenu/Host";
        public const string SubMenuLoadSession = "SubMenu/LoadSession";
        public const string SubMenuCopyShare = "SubMenu/CopyShare";
        public const string SubMenuPaste = "SubMenu/Paste";
        public const string SubMenuFocusPrevious = "SubMenu/FocusPrevious";
        public const string SubMenuFocusNext = "SubMenu/FocusNext";
        public const string SubMenuShift = "SubMenu/Shift";

        public const string SettingsToolTips = "Settings/ToolTips";
        public const string SettingsPreviewMouseOver = "Settings/PreviewMouseOver";
        public const string SettingsHideReprints = "Settings/HideReprints";
        public const string SettingsDeveloperMode = "Settings/DeveloperMode";

        public const string StandardPlayingCardsDirectoryName = "Standard Playing Cards@www.cardgamesimulator.com";

        public const string CgsWebsite = "https://www.cardgamesimulator.com/";
        public const string DominoesUrl = "https://www.cardgamesimulator.com/games/Dominoes/cgs.json";
        public const string MahjongUrl = "https://www.cardgamesimulator.com/games/Mahjong/cgs.json";
        public const string StandardPlayingCardsUrl = "https://www.cardgamesimulator.com/games/Standard/cgs.json";
        public const string CgsGamesBrowseUrl = "https://cgs.games/browse";
        public const string CgsGamesBrowseApiUrl = "https://cgs.games/api/browse";
        public const string NativeUri = "cardgamesim://main?url=";

        public static char FilterFocusInput(char charToValidate)
        {
            if (charToValidate == '`')
                charToValidate = '\0';
            return charToValidate;
        }
    }
}
