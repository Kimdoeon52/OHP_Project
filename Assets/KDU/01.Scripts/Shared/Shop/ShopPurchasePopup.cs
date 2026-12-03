using UnityEngine;
using UnityEngine.UI;
using TMPro;
using PrototypeRT;

// 구매 확인 팝업 — 아이템 정보·가격 표시 후 구매/취소
public class ShopPurchasePopup : MonoBehaviour
{
    public bool IsOpen => panel != null && panel.activeSelf;

    [Header("패널")]
    [SerializeField] private GameObject panel;

    [Header("상품 표시")]
    [SerializeField] private Image iconImage;
    [SerializeField] private TMP_Text infoText;
    [SerializeField] private TMP_Text priceText;
    [SerializeField] private TMP_Text messageText;

    [Header("버튼")]
    [SerializeField] private Button buyButton;
    [SerializeField] private Button cancelButton;

    [Header("카드 스타일 (확인창과 같은 모양)")]
    [Tooltip("켜면 시작 시 게임 종료 확인창과 같은 카드형 UI를 코드로 만들어 기존 패널 대신 사용합니다. 끄면 기존 프리팹 패널을 그대로 씁니다.")]
    [SerializeField] private bool useCardStyle = true;

    [Tooltip("카드/버튼 판 스프라이트(PPanel). 비우면 씬에서 PPanel_0을 쓰는 Image를 찾아 사용합니다.")]
    [SerializeField] private Sprite cardSprite;

    // 카드 스타일에서만 사용: 아이템 이름을 아이콘 옆 제목으로 따로 보여준다.
    private TMP_Text _titleText;
    private TMP_Text _buyLabel;
    private TMP_Text _cancelLabel;
    private RectTransform _card;
    private Coroutine _openRoutine;

    private const float CardWidth = 600f;
    private const float CardHeight = 540f;
    private const float ButtonWidth = 230f;
    private const float ButtonHeight = 78f;
    private const float ButtonGap = 36f;

    private ShopStall _stall;
    private InventoryController _inventory;
    private GridPlayer _player;

    // 현재 표시 중인 안내 메시지 (언어 변경 시 다시 번역)
    private string _messageKey;
    private string _messageFallback;

    private void OnEnable()
    {
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged += Refresh;
    }

    private void OnDisable()
    {
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged -= Refresh;
    }

    private void Awake()
    {
        if (useCardStyle)
            BuildCard();

        if (buyButton != null)
            buyButton.onClick.AddListener(OnBuy);
        if (cancelButton != null)
            cancelButton.onClick.AddListener(Close);
        if (panel != null)
            panel.SetActive(false);
    }

    // 진열대 상품으로 팝업 열기
    public void Open(ShopStall stall)
    {
        if (stall == null || stall.ItemSO == null)
            return;

        _stall = stall;
        ItemBase so = stall.ItemSO;

        if (iconImage != null)
        {
            iconImage.sprite = so.Icon;
            iconImage.enabled = so.Icon != null;
        }

        ShowMessage(null, null);
        Refresh();

        if (panel != null)
        {
            panel.transform.SetAsLastSibling();
            panel.SetActive(true);
        }

        if (_card != null)
        {
            if (_openRoutine != null)
                StopCoroutine(_openRoutine);
            _openRoutine = StartCoroutine(OpenCardRoutine());
        }
    }

    // 상품 정보·가격·메시지를 현재 언어로 다시 표시
    private void Refresh()
    {
        if (_buyLabel != null)
            _buyLabel.text = LocalizationManager.GetOrDefault("msg_구매", "구매");
        if (_cancelLabel != null)
            _cancelLabel.text = LocalizationManager.GetOrDefault("bt_취소", "취소");

        if (_stall == null || _stall.ItemSO == null)
            return;

        // SO 대신 감정완료 인스턴스 툴팁 사용 (미감정 표시 방지, 이름은 툴팁에 포함)
        string tooltip = _stall.BuildInstance().GetToolTipStats();
        if (_titleText != null)
        {
            // 카드 스타일: 첫 줄(이름)은 아이콘 옆 제목, 점선 구분 줄은 빼고 나머지는 본문.
            // 툴팁의 밝은 리치텍스트 색(노랑 등)은 베이지 카드에서 안 보여 진한 색으로 바꾼다.
            SplitTooltip(PixelUiKit.AdaptRichColorsForLightCard(tooltip), out string title, out string body);
            SetText(_titleText, title);
            SetText(infoText, body);
        }
        else
        {
            SetText(infoText, tooltip);
        }
        SetText(priceText, $"{_stall.Price} {LocalizationManager.GetOrDefault("msg_골드", "Gold")}");
        SetText(messageText, string.IsNullOrEmpty(_messageKey) ? "" : LocalizationManager.GetOrDefault(_messageKey, _messageFallback));
    }

    // 안내 메시지 표시 (key 없으면 비움)
    private void ShowMessage(string key, string fallback)
    {
        _messageKey = key;
        _messageFallback = fallback;
        SetText(messageText, string.IsNullOrEmpty(key) ? "" : LocalizationManager.GetOrDefault(key, fallback));
    }

    // 진열대 칸을 벗어나면 팝업 자동 닫기 — 세이프룸 이탈 후 잔존 방지.
    private void Update()
    {
        if (!IsOpen || _stall == null)
            return;

        if (_player == null)
            _player = FindFirstObjectByType<GridPlayer>();
        if (_player == null)
            return;

        if (_player.IsDead || _player.GridPosition != _stall.GridPosition)
            Close();
    }

    public void Close()
    {
        _stall = null;
        if (panel != null)
            panel.SetActive(false);
    }

    // 구매: 인벤 추가 성공 후 골드 차감 (가득 시 골드 보존)
    private void OnBuy()
    {
        if (_stall == null)
            return;

        Wallet wallet = Wallet.Instance;
        if (wallet == null)
        {
            ShowMessage("msg_지갑없음", "No Wallet");
            return;
        }

        if (wallet.Balance < _stall.Price)
        {
            ShowMessage("msg_골드부족", "Not Enough Gold");
            return;
        }

        if (_inventory == null)
            _inventory = FindFirstObjectByType<InventoryController>();
        if (_inventory == null)
        {
            ShowMessage("msg_인벤토리없음", "No Inventory");
            return;
        }

        ItemInstance inst = _stall.BuildInstance();
        if (inst == null || !_inventory.TryAddItem(inst))
        {
            ShowMessage("msg_인벤토리가득", "Inventory Full");
            return;
        }

        wallet.TrySpend(_stall.Price);
        GameEvents.OnItemPurchased?.Invoke(_stall.ItemSO);
        _stall.MarkSold();
        Close();
    }

    // ───────────────────────────── 카드 스타일 UI ─────────────────────────────

    /// <summary>
    /// 게임 종료 확인창(ConfirmDialog)과 같은 카드형 구매창을 만들고, 기존 패널 참조를 새 UI로 바꿔 끼운다.
    /// 구매/취소/메시지 로직은 그대로 이 필드들을 쓰므로 동작은 바뀌지 않는다.
    ///
    /// 배치(카드 600x540): 아이콘 칸 + 이름 / 구분선 / 설명·스탯 / 가격 / 안내 메시지 / 취소·구매 버튼
    /// </summary>
    private void BuildCard()
    {
        Transform rootCanvas = PixelUiKit.FindRootCanvas(panel != null ? panel.transform : transform);
        if (rootCanvas == null)
            return;

        Sprite sprite = cardSprite != null ? cardSprite : PixelUiKit.FindPanelSpriteInScene();
        Sprite sliced = PixelUiKit.MakeSlicedSprite(sprite);
        TMP_FontAsset font = infoText != null ? infoText.font : TMP_Settings.defaultFontAsset;
        Color cardColor = PixelUiKit.CardColor;
        Color textColor = PixelUiKit.TextColor;

        // 기존 프리팹 패널은 더 이상 쓰지 않으므로 꺼 둔다.
        if (panel != null)
            panel.SetActive(false);

        RectTransform root = PixelUiKit.CreateDimRoot("[ShopPurchaseCard]", rootCanvas);
        root.gameObject.AddComponent<CanvasGroup>();

        _card = PixelUiKit.CreateRect("Card", root);
        PixelUiKit.Place(_card, Vector2.zero, new Vector2(CardWidth, CardHeight));
        PixelUiKit.AddPanelImage(_card.gameObject, sliced, cardColor).raycastTarget = true;

        float top = CardHeight * 0.5f;

        // 아이콘 칸(살짝 어두운 판) + 아이콘
        RectTransform slot = PixelUiKit.CreateRect("IconSlot", _card);
        PixelUiKit.Place(slot, new Vector2(-CardWidth * 0.5f + 38f + 48f, top - 38f - 48f), new Vector2(96f, 96f));
        PixelUiKit.AddPanelImage(slot.gameObject, sliced, PixelUiKit.SecondaryButtonTint(cardColor)).raycastTarget = false;

        RectTransform iconRect = PixelUiKit.CreateRect("Icon", slot);
        PixelUiKit.Place(iconRect, Vector2.zero, new Vector2(68f, 68f));
        Image icon = iconRect.gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        // 이름(아이콘 오른쪽, 왼쪽 정렬)
        TextMeshProUGUI title = PixelUiKit.CreateText("Title", _card, font, 36f, textColor);
        PixelUiKit.Place(title.rectTransform, new Vector2(52f, top - 86f), new Vector2(CardWidth - 200f, 84f));
        title.alignment = TextAlignmentOptions.Left;
        title.enableAutoSizing = true;
        title.fontSizeMin = 24f;
        title.fontSizeMax = 36f;

        PixelUiKit.CreateDivider(_card, new Vector2(0f, top - 150f), CardWidth - 72f, textColor);

        // 설명·스탯 본문(가운데 정렬, 길면 자동으로 글자 크기 축소)
        TextMeshProUGUI body = PixelUiKit.CreateText("Info", _card, font, 28f, textColor);
        PixelUiKit.Place(body.rectTransform, new Vector2(0f, 19f), new Vector2(CardWidth - 80f, 178f));
        body.alignment = TextAlignmentOptions.Center;
        body.enableAutoSizing = true;
        body.fontSizeMin = 18f;
        body.fontSizeMax = 28f;
        body.lineSpacing = 8f;

        // 가격
        TextMeshProUGUI price = PixelUiKit.CreateText("Price", _card, font, 34f, PixelUiKit.GoldTextColor);
        PixelUiKit.Place(price.rectTransform, new Vector2(0f, -96f), new Vector2(CardWidth - 80f, 44f));

        // 안내 메시지(골드 부족 등)
        TextMeshProUGUI message = PixelUiKit.CreateText("Message", _card, font, 26f, PixelUiKit.WarningTextColor);
        PixelUiKit.Place(message.rectTransform, new Vector2(0f, -132f), new Vector2(CardWidth - 80f, 36f));

        // 버튼: 왼쪽 취소(보조), 오른쪽 구매(진하게)
        float buttonY = -top + 28f + ButtonHeight * 0.5f;
        float offsetX = (ButtonWidth + ButtonGap) * 0.5f;

        Button cancel = PixelUiKit.CreateButton("CancelButton", _card, sliced, PixelUiKit.SecondaryButtonTint(cardColor),
            font, 30f, textColor, out TextMeshProUGUI cancelLabel);
        PixelUiKit.Place((RectTransform)cancel.transform, new Vector2(-offsetX, buttonY), new Vector2(ButtonWidth, ButtonHeight));

        Button buy = PixelUiKit.CreateButton("BuyButton", _card, sliced, PixelUiKit.PrimaryButtonTint,
            font, 30f, PixelUiKit.PrimaryTextColor, out TextMeshProUGUI buyLabel);
        PixelUiKit.Place((RectTransform)buy.transform, new Vector2(offsetX, buttonY), new Vector2(ButtonWidth, ButtonHeight));

        // 기존 로직이 쓰는 참조를 새 UI로 교체
        panel = root.gameObject;
        iconImage = icon;
        infoText = body;
        priceText = price;
        messageText = message;
        buyButton = buy;
        cancelButton = cancel;
        _titleText = title;
        _buyLabel = buyLabel;
        _cancelLabel = cancelLabel;

        Refresh();
    }

    // 툴팁 첫 줄 "[이름] +1"은 제목으로, "-----" 구분 줄은 버리고, 나머지는 본문으로 나눈다.
    private static void SplitTooltip(string tooltip, out string title, out string body)
    {
        title = string.Empty;
        body = string.Empty;
        if (string.IsNullOrEmpty(tooltip))
            return;

        string[] lines = tooltip.Replace("\r", "").Split('\n');
        title = lines[0].Trim();
        int open = title.IndexOf('[');
        int close = title.IndexOf(']');
        if (open == 0 && close > open)
            title = title.Substring(1, close - 1) + title.Substring(close + 1);

        var sb = new System.Text.StringBuilder();
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Trim().Trim('-').Length == 0 && line.Contains("-"))
                continue;

            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append(line);
        }

        body = sb.ToString().Trim('\n');
    }

    // 확인창과 같은 열기 연출: 0.12초 동안 살짝 커지며 나타난다.
    private System.Collections.IEnumerator OpenCardRoutine()
    {
        CanvasGroup group = panel != null ? panel.GetComponent<CanvasGroup>() : null;
        const float duration = 0.12f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = 1f - (1f - t) * (1f - t);
            if (group != null)
                group.alpha = eased;
            _card.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, eased);
            yield return null;
        }

        if (group != null)
            group.alpha = 1f;
        _card.localScale = Vector3.one;
        _openRoutine = null;
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text != null)
            text.text = value;
    }
}
