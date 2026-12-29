/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Globalization;
using Cgs.CardGameView.Viewer;
using Cgs.Cards;
using Cgs.Localization;
using Cgs.Menu;
using Cgs.Play;
using Cgs.Play.Drawer;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityExtensionMethods;

namespace Cgs.UI
{
    public class ToolTip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] GameObject tooltipPrefab;
        [SerializeField] string tooltip = "";
        [SerializeField] string localizationKey;
        [SerializeField] bool avoidOverlap;
        [SerializeField] bool isBelow;
        [SerializeField] bool isLeft;
        [SerializeField, Min(80)] float maxSideWidth = 300;
        [SerializeField] string inputActionId;
        [SerializeField] Transform parentTransform;
        [SerializeField] RectTransform singleLineBounds;
        [SerializeField] bool hideWithoutSelectedCard;

        private GameObject ToolTipGameObject => _toolTipGameObject ??= Instantiate(tooltipPrefab,
            parentTransform == null ? transform : parentTransform);

        private GameObject _toolTipGameObject;

        private CanvasGroup ToolTipCanvasGroup =>
            _toolTipCanvasGroup ??= ToolTipGameObject.GetOrAddComponent<CanvasGroup>();

        private CanvasGroup _toolTipCanvasGroup;

        private Text ToolTipText => _toolTipText ??= ToolTipGameObject.GetComponentInChildren<Text>();

        private Text _toolTipText;

        private bool _isOver;
        private bool _isCardViewerSizeControl;
        private bool _requiresSelectedCard;
        private Scoreboard _scoreboard;
        private readonly Vector3[] _boundsCorners = new Vector3[4];
        private string _previousContent;
        private string _localizedTooltip;
        private LocalizedMessageBinding _localization;
        private float _previousWidth = -1;
        private Font _previousFont;
        private int _previousFontSize;
        private FontStyle _previousFontStyle;

        private string TooltipTextContent
        {
            get
            {
                if (hideWithoutSelectedCard && !CardViewer.HasSelectedCard)
                    return string.Empty;

                var inputActionBinding = InputActionBinding;
                if (EventSystem.current == null
                    || (EventSystem.current.currentSelectedGameObject != gameObject && !_isOver))
                    return inputActionBinding;
                var hasBinding = !string.IsNullOrEmpty(inputActionBinding);
                var description = _localizedTooltip ?? tooltip;
                if (hasBinding)
                {
                    if (singleLineBounds != null)
                        return $"{inputActionBinding} — {description}";
                    return isBelow ? $"{inputActionBinding}\n{description}" : $"{description}\n{inputActionBinding}";
                }
                return description;
            }
        }

        private bool IsShortcutBlocked()
        {
            if (inputActionId is Tags.SettingsToolTips or Tags.SettingsPreviewMouseOver
                or Tags.SettingsHideReprints or Tags.SettingsDeveloperMode)
                return false;

            if (_scoreboard != null)
                return _scoreboard.IsBlocked;

            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected != null && (selected.TryGetComponent<InputField>(out var field) && field.isFocused ||
                                     selected.TryGetComponent<TMP_InputField>(out var tmpField) && tmpField.isFocused))
                return true;

            var modal = CardGameManager.CurrentModal;
            if (modal != null)
                return !transform.IsChildOf(modal.transform) ||
                       modal.TryGetComponent<PlaySettingsMenu>(out var settings) && settings.IsBlocked;

            if (_requiresSelectedCard)
            {
                var viewer = CardViewer.Existing;
                return viewer == null || viewer.SelectedCardModel == null;
            }

            var playableFocused = PlayableViewer.HasShortcutFocus;
            if (playableFocused && transform.IsChildOf(PlayableViewer.Existing.transform))
                return PlayableViewer.Existing.IsBlocked;

            if (CardViewer.HasShortcutFocus)
            {
                if (inputActionId is Tags.CardsPagePrevious or Tags.CardsPageNext or Tags.ViewerSelectPrevious
                    or Tags.ViewerSelectNext or Tags.ViewerZoom || _isCardViewerSizeControl)
                    return false;
                return !transform.IsChildOf(CardViewer.Existing.transform);
            }
            return playableFocused;
        }

        private string InputActionBinding
        {
            get
            {
                if (string.IsNullOrEmpty(inputActionId) || IsShortcutBlocked())
                    return string.Empty;

                var inputAction = InputSystem.actions.FindAction(inputActionId);
                if (inputAction == null)
                {
                    Debug.LogError($"ToolTip: {gameObject.name} has Input Action '{inputActionId}' not found.");
                    return string.Empty;
                }

                var inputBinding = InputBinding.MaskByGroup(ActiveInputDevice.BindingGroup);
                return ActiveInputDevice.FormatBinding(inputAction.GetBindingDisplayString(inputBinding))
                    .Replace("| `", "").Replace("| Backspace", "")
                    .Replace("Keypad ", "").Replace("Numpad ", "").Replace("Num ", "");
            }
        }

        protected void Awake()
        {
            if (inputActionId is Tags.PlayGameAdd or Tags.PlayGameSub)
                _scoreboard = GetComponentInParent<Scoreboard>();
            _requiresSelectedCard = inputActionId == Tags.CardsEdit && GetComponentInParent<CardEditorManager>() != null ||
                                    inputActionId == Tags.PlayerDelete && GetComponentInParent<CardDeletionManager>() != null;
            _isCardViewerSizeControl = inputActionId is Tags.ViewerMore or Tags.ViewerLess &&
                                       GetComponentInParent<CardDrawer>() == null &&
                                       GetComponentInParent<PlayableViewer>() == null;
            ToolTipCanvasGroup.interactable = false;
            ToolTipCanvasGroup.blocksRaycasts = false;
            ToolTipCanvasGroup.alpha = 0; // Initially invisible
            if (singleLineBounds != null)
            {
                ToolTipGameObject.GetComponent<UnityEngine.UI.VerticalLayoutGroup>().enabled = false;
                ToolTipGameObject.GetComponent<UnityEngine.UI.ContentSizeFitter>().enabled = false;
                ToolTipText.GetComponent<UnityEngine.UI.ContentSizeFitter>().enabled = false;
                ToolTipText.horizontalOverflow = HorizontalWrapMode.Overflow;
                ToolTipText.verticalOverflow = VerticalWrapMode.Truncate;
                ToolTipText.resizeTextForBestFit = false;
                var label = ToolTipText.rectTransform;
                label.anchorMin = Vector2.zero;
                label.anchorMax = Vector2.one;
                label.offsetMin = new Vector2(8, 5);
                label.offsetMax = new Vector2(-8, -5);
            }
        }

        protected void OnEnable()
        {
            if (!string.IsNullOrEmpty(localizationKey))
                _localization = new LocalizedMessageBinding(new UiMessage(localizationKey, tooltip),
                    value => _localizedTooltip = value);
        }

        protected void OnDisable()
        {
            _localization?.Dispose();
            _localization = null;
            _localizedTooltip = null;
            _isOver = false;
        }

        protected void Start()
        {
            var rectTransform = (RectTransform)ToolTipGameObject.transform;
            if (isLeft)
            {
                rectTransform.anchorMin = rectTransform.anchorMax = new Vector2(0, 1);
                rectTransform.pivot = Vector2.one;
                rectTransform.sizeDelta = new Vector2(maxSideWidth, rectTransform.sizeDelta.y);
                rectTransform.anchoredPosition = new Vector2(-8, 0);
                return;
            }
            if (!isBelow)
                return;
            rectTransform.anchorMin = new Vector2(0, 0);
            rectTransform.anchorMax = new Vector2(1, 0);
            rectTransform.pivot = new Vector2(0.5f, 0f);
            rectTransform.offsetMin = Vector2.zero;
            rectTransform.offsetMax = Vector2.zero;
        }

        protected void Update()
        {
            if (!Settings.ButtonTooltipsEnabled)
            {
                ToolTipCanvasGroup.alpha = 0;
                return;
            }

            var tooltipText = TooltipTextContent;
            if (string.IsNullOrEmpty(tooltipText))
            {
                ToolTipCanvasGroup.alpha = 0;
                return;
            }

            ToolTipCanvasGroup.alpha = 1;
            if (singleLineBounds == null)
                ToolTipText.text = tooltipText;
            else
                UpdateSingleLine(tooltipText);

            if (isLeft)
            {
                var sideRect = (RectTransform)ToolTipGameObject.transform;
                sideRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    Mathf.Clamp(ToolTipText.preferredWidth + 16, 80, maxSideWidth));
                return;
            }

            var offsetDirection = isBelow ? Vector2.down : Vector2.up;
            var offsetAmount = avoidOverlap ? 1.0f : 0.5f;
            var rectTransform = (RectTransform)ToolTipGameObject.transform;
            // Non-overlapping tips are already anchored to the parent's edge; adding its
            // position again would shift the tip back across buttons placed by a layout.
            var parentOffset = avoidOverlap ? Vector2.zero : ((RectTransform)rectTransform.parent).anchoredPosition;
            rectTransform.anchoredPosition = offsetDirection * (offsetAmount * rectTransform.sizeDelta.y) + parentOffset;
            var positionX = 0f;
            if (singleLineBounds != null)
            {
                var parent = (RectTransform)rectTransform.parent;
                var center = parent.InverseTransformPoint(singleLineBounds.TransformPoint(singleLineBounds.rect.center));
                positionX = center.x - parent.rect.center.x;
            }
            rectTransform.anchoredPosition = new Vector2(positionX, rectTransform.anchoredPosition.y);
        }

        private void UpdateSingleLine(string content)
        {
            var rectTransform = (RectTransform)ToolTipGameObject.transform;
            singleLineBounds.GetWorldCorners(_boundsCorners);
            var parent = rectTransform.parent;
            var availableWidth = Mathf.Max(0, parent.InverseTransformPoint(_boundsCorners[2]).x
                                             - parent.InverseTransformPoint(_boundsCorners[0]).x - 24);
            if (content == _previousContent && Mathf.Approximately(availableWidth, _previousWidth)
                && ToolTipText.font == _previousFont && ToolTipText.fontSize == _previousFontSize
                && ToolTipText.fontStyle == _previousFontStyle)
                return;

            _previousContent = content;
            _previousWidth = availableWidth;
            _previousFont = ToolTipText.font;
            _previousFontSize = ToolTipText.fontSize;
            _previousFontStyle = ToolTipText.fontStyle;
            content = content.Replace('\r', ' ').Replace('\n', ' ');
            var settings = ToolTipText.GetGenerationSettings(Vector2.zero);
            var generator = ToolTipText.cachedTextGeneratorForLayout;
            var pixelsPerUnit = ToolTipText.pixelsPerUnit;
            var width = Mathf.Min(availableWidth, Mathf.Ceil(generator.GetPreferredWidth(content, settings) / pixelsPerUnit) + 16);
            var height = Mathf.Ceil(generator.GetPreferredHeight("Ag", settings) / pixelsPerUnit) + 10;
            rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            var textWidth = Mathf.Max(0, width - 16);
            if (generator.GetPreferredWidth(content, settings) / pixelsPerUnit > textWidth)
            {
                // Search text elements so truncation preserves surrogate pairs and combining characters.
                var elements = StringInfo.ParseCombiningCharacters(content);
                var low = 0;
                var high = elements.Length;
                while (low < high)
                {
                    var middle = (low + high + 1) / 2;
                    var end = middle < elements.Length ? elements[middle] : content.Length;
                    var candidate = content.Substring(0, end) + "…";
                    if (generator.GetPreferredWidth(candidate, settings) / pixelsPerUnit <= textWidth)
                        low = middle;
                    else
                        high = middle - 1;
                }
                var length = low < elements.Length ? elements[low] : content.Length;
                content = generator.GetPreferredWidth("…", settings) / pixelsPerUnit <= textWidth
                    ? content.Substring(0, length) + "…"
                    : string.Empty;
            }
            ToolTipText.text = content;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isOver = true;
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isOver = false;
        }
    }
}
