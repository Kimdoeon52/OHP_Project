using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static PrototypeRT.PixelUiKit;

namespace PrototypeRT
{
    /// <summary>
    /// 게임 종료 / 메인 화면 이동처럼 "정말 할까요?"를 묻는 공용 확인 카드입니다.
    ///
    /// 구성: 화면 전체를 어둡게 덮는 배경 + 가운데 카드 1장(제목 / 구분선 / 본문 / 취소·확인 버튼).
    /// 기존 확인 패널(styleTemplate)의 판 스프라이트·색·폰트를 그대로 가져와 현재 UI와 어울리게 만들고,
    /// 픽셀 판 스프라이트는 9-slice로 잘라 크기가 바뀌어도 테두리 두께가 일정하게 유지됩니다.
    ///
    /// UI는 처음 열 때 코드로 만들어지므로 씬에 미리 배치할 필요가 없습니다.
    /// 창이 열려 있는지는 이 컴포넌트의 GameObject 활성 상태로 판단합니다(SetActive(false)로 닫아도 됩니다).
    /// </summary>
    public class ConfirmDialog : MonoBehaviour
    {
        // ───── 레이아웃 (Canvas 단위, 1920x1080 기준) ─────
        private const float CardWidth = 640f;
        private const float CardHeight = 330f;
        private const float ButtonWidth = 250f;
        private const float ButtonHeight = 78f;
        private const float ButtonGap = 36f;
        private const float TitleFontSize = 40f;
        private const float MessageFontSize = 32f;
        private const float SubMessageFontSize = 24f;
        private const float ButtonFontSize = 30f;


        private const float OpenAnimSeconds = 0.12f;


        [Tooltip("켜면 이 창이 직접 Esc로 취소합니다. UIManager처럼 다른 곳에서 Esc를 처리하면 꺼 둡니다.")]
        [SerializeField] private bool handleEscape;

        [Tooltip("켜면 Enter 키로 확인 버튼을 누릅니다.")]
        [SerializeField] private bool enterConfirms = true;

        private RectTransform _card;
        private CanvasGroup _group;
        private TextMeshProUGUI _title;
        private TextMeshProUGUI _message;
        private TextMeshProUGUI _subMessage;
        private Button _confirmButton;
        private Button _cancelButton;
        private TextMeshProUGUI _confirmLabel;
        private TextMeshProUGUI _cancelLabel;

        private Action _onConfirm;
        private Action _onCancel;
        private Coroutine _openRoutine;

        public bool IsOpen => gameObject.activeSelf;

        public bool HandleEscape
        {
            get => handleEscape;
            set => handleEscape = value;
        }

        /// <summary>
        /// anyUnderCanvas가 속한 최상위 Canvas 맨 위에 확인창을 만듭니다.
        /// styleTemplate(기존 확인 패널)이 있으면 그 판 스프라이트/색/폰트를 사용합니다.
        /// </summary>
        public static ConfirmDialog Create(Transform anyUnderCanvas, GameObject styleTemplate)
        {
            Canvas canvas = anyUnderCanvas != null ? anyUnderCanvas.GetComponentInParent<Canvas>(true) : null;
            if (canvas == null)
            {
                Debug.LogWarning("ConfirmDialog: 확인창을 올릴 Canvas를 찾지 못했습니다.");
                return null;
            }

            Transform root = canvas.rootCanvas != null ? canvas.rootCanvas.transform : canvas.transform;

            GameObject go = new GameObject("[ConfirmDialog]", typeof(RectTransform));
            go.layer = root.gameObject.layer;
            go.transform.SetParent(root, false);
            ConfirmDialog dialog = go.AddComponent<ConfirmDialog>();
            dialog.Build(styleTemplate);
            go.SetActive(false);
            return dialog;
        }

        /// <summary>확인창을 엽니다. 확인/취소 버튼을 누르면 창이 닫힌 뒤 해당 콜백이 호출됩니다.</summary>
        public void Show(string title, string message, string confirmLabel, string cancelLabel,
            Action onConfirm, Action onCancel = null, string subMessage = null)
        {
            _onConfirm = onConfirm;
            _onCancel = onCancel;

            _title.text = title ?? string.Empty;
            _title.gameObject.SetActive(!string.IsNullOrEmpty(title));
            _message.text = message ?? string.Empty;
            _subMessage.text = subMessage ?? string.Empty;
            _subMessage.gameObject.SetActive(!string.IsNullOrEmpty(subMessage));
            _confirmLabel.text = confirmLabel ?? "OK";
            _cancelLabel.text = cancelLabel ?? "Cancel";

            transform.SetAsLastSibling();
            gameObject.SetActive(true);

            if (_openRoutine != null)
                StopCoroutine(_openRoutine);
            _openRoutine = StartCoroutine(OpenRoutine());
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
                gameObject.SetActive(false);
        }

        public void Confirm()
        {
            Action callback = _onConfirm;
            ClearCallbacks();
            Hide();
            callback?.Invoke();
        }

        public void Cancel()
        {
            Action callback = _onCancel;
            ClearCallbacks();
            Hide();
            callback?.Invoke();
        }

        private void ClearCallbacks()
        {
            _onConfirm = null;
            _onCancel = null;
        }

        private void Update()
        {
            if (KeyBindingManager.InputCaptureActive || KeyBindingManager.WasInputCapturedThisFrame())
                return;

            if (enterConfirms && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
            {
                Confirm();
                return;
            }

            if (handleEscape && Input.GetKeyDown(KeyCode.Escape))
                Cancel();
        }

        private void OnDisable()
        {
            if (_openRoutine != null)
            {
                StopCoroutine(_openRoutine);
                _openRoutine = null;
            }
        }

        // 살짝 커지며 나타나는 열기 연출. 일시정지 중에도 동작하도록 unscaled 시간 사용.
        private IEnumerator OpenRoutine()
        {
            float elapsed = 0f;
            while (elapsed < OpenAnimSeconds)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / OpenAnimSeconds);
                float eased = 1f - (1f - t) * (1f - t);
                _group.alpha = eased;
                _card.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, eased);
                yield return null;
            }

            _group.alpha = 1f;
            _card.localScale = Vector3.one;
            _openRoutine = null;
        }

        // ───────────────────────────── UI 생성 ─────────────────────────────

        private void Build(GameObject styleTemplate)
        {
            ReadStyle(styleTemplate, out Sprite panelSprite, out Color cardColor, out TMP_FontAsset font, out Color textColor);
            Sprite sliced = MakeSlicedSprite(panelSprite);

            // 화면 전체 어둡게 + 뒤 UI 클릭 차단
            RectTransform rootRect = (RectTransform)transform;
            Stretch(rootRect);
            Image dim = gameObject.AddComponent<Image>();
            dim.color = DimColor;
            dim.raycastTarget = true;
            _group = gameObject.AddComponent<CanvasGroup>();

            // 카드
            _card = CreateRect("Card", transform);
            _card.sizeDelta = new Vector2(CardWidth, CardHeight);
            Image cardImage = AddPanelImage(_card.gameObject, sliced, cardColor);
            cardImage.raycastTarget = true;

            // 제목
            _title = CreateText("Title", _card, font, TitleFontSize, textColor);
            Place(_title.rectTransform, new Vector2(0f, 112f), new Vector2(CardWidth - 80f, 56f));

            // 구분선
            RectTransform divider = CreateRect("Divider", _card);
            Place(divider, new Vector2(0f, 76f), new Vector2(CardWidth - 96f, 4f));
            Image dividerImage = divider.gameObject.AddComponent<Image>();
            dividerImage.color = new Color(textColor.r, textColor.g, textColor.b, 0.35f);
            dividerImage.raycastTarget = false;

            // 본문
            _message = CreateText("Message", _card, font, MessageFontSize, textColor);
            Place(_message.rectTransform, new Vector2(0f, 18f), new Vector2(CardWidth - 80f, 90f));

            // 보조 설명(선택)
            _subMessage = CreateText("SubMessage", _card, font, SubMessageFontSize,
                new Color(textColor.r, textColor.g, textColor.b, 0.7f));
            Place(_subMessage.rectTransform, new Vector2(0f, -36f), new Vector2(CardWidth - 80f, 36f));

            // 버튼: 왼쪽 취소(기본 판), 오른쪽 확인(진하게 반전)
            float buttonY = -CardHeight * 0.5f + 28f + ButtonHeight * 0.5f;
            float offsetX = (ButtonWidth + ButtonGap) * 0.5f;

            // 취소 버튼은 카드보다 살짝 어둡게 해 판 위에서 구분되게 한다.
            Color cancelTint = SecondaryButtonTint(cardColor);
            _cancelButton = CreateButton("CancelButton", _card, sliced, cancelTint, font, ButtonFontSize, textColor, out _cancelLabel);
            Place((RectTransform)_cancelButton.transform, new Vector2(-offsetX, buttonY), new Vector2(ButtonWidth, ButtonHeight));
            _cancelButton.onClick.AddListener(Cancel);

            _confirmButton = CreateButton("ConfirmButton", _card, sliced, PrimaryButtonTint, font, ButtonFontSize, PrimaryTextColor, out _confirmLabel);
            Place((RectTransform)_confirmButton.transform, new Vector2(offsetX, buttonY), new Vector2(ButtonWidth, ButtonHeight));
            _confirmButton.onClick.AddListener(Confirm);
        }

        private static void ReadStyle(GameObject template, out Sprite sprite, out Color cardColor, out TMP_FontAsset font, out Color textColor)
        {
            sprite = null;
            cardColor = PixelUiKit.CardColor;
            font = null;
            textColor = PixelUiKit.TextColor;

            if (template == null)
            {
                font = TMP_Settings.defaultFontAsset;
                return;
            }

            Image panelImage = template.GetComponent<Image>();
            if (panelImage != null)
            {
                sprite = panelImage.sprite;
                cardColor = panelImage.color;
            }

            // 본문 텍스트(버튼 라벨이 아닌 것)의 폰트/색을 우선 사용한다.
            TMP_Text chosen = null;
            foreach (TMP_Text text in template.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text.GetComponentInParent<Button>(true) == null)
                {
                    chosen = text;
                    break;
                }

                if (chosen == null)
                    chosen = text;
            }

            if (chosen != null)
            {
                font = chosen.font;
                textColor = chosen.color;
            }

            if (font == null)
                font = TMP_Settings.defaultFontAsset;
        }

    }
}
