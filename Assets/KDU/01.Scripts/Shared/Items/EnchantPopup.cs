using UnityEngine;
using UnityEngine.UI;
using TMPro;
using PrototypeRT;

// 마법 부여 팝업 — 무기/방어구 선택 후 장착 장비에 랜덤 마법 부여
public class EnchantPopup : MonoBehaviour
{
    public bool IsOpen => panel != null && panel.activeSelf;

    [Header("패널")]
    [SerializeField] private GameObject panel;

    [Header("표시")]
    [SerializeField] private TMP_Text messageText;

    [Header("버튼")]
    [SerializeField] private Button weaponButton;
    [SerializeField] private Button armorButton;
    [SerializeField] private Button cancelButton;

    [Header("카드 스타일 (확인창·상점과 같은 모양)")]
    [Tooltip("켜면 처음 열 때 게임 종료 확인창·상점 구매창과 같은 카드형 UI를 코드로 만들어 기존 패널 대신 사용합니다. 끄면 기존 패널을 그대로 씁니다.")]
    [SerializeField] private bool useCardStyle = true;

    [Tooltip("카드/버튼 판 스프라이트(PPanel). 비우면 씬에서 PPanel_0을 쓰는 Image를 찾아 사용합니다.")]
    [SerializeField] private Sprite cardSprite;

    private EnchantAltar _altar;
    private NYHEquipmentController _equipment;

    // 카드 스타일 상태
    private bool _cardBuilt;
    private ChoiceTile _weaponTile;
    private ChoiceTile _armorTile;
    private TMP_Text _titleText;
    private TMP_Text _guideText;
    private TMP_Text _cancelLabel;

    private const float CardWidth = 640f;
    private const float CardHeight = 540f;
    private const float TileWidth = 240f;
    private const float TileHeight = 210f;
    private const float TileGap = 30f;

    // 무기/방어구 선택 칸 하나(버튼 + 장비 아이콘 + 이름 + 현재 장착 장비)
    private sealed class ChoiceTile
    {
        public Button button;
        public Image icon;
        public TMP_Text label;
        public TMP_Text equipped;
        public Sprite emptySprite;
    }

    private void Awake()
    {
        // 카드 스타일은 기존 패널(이 오브젝트)을 켜지 않으므로 이 Awake는 기존 방식일 때만 의미가 있다.
        if (weaponButton != null)
            weaponButton.onClick.AddListener(OnWeapon);
        if (armorButton != null)
            armorButton.onClick.AddListener(OnArmor);
        if (cancelButton != null)
            cancelButton.onClick.AddListener(Close);

        // 패널이 이 스크립트의 GameObject 자신이면 여기서 끄지 않는다.
        // (자기 자신이 비활성이면 Awake가 첫 Open 때 실행돼, 방금 연 패널을 도로 닫는 재진입 버그 발생)
        // 자기 자신일 때는 에디터에서 비활성으로 시작시키고, 숨김은 Close()만 담당.
        if (panel != null && panel != gameObject)
            panel.SetActive(false);

        // 열릴 때 팍 나타나지 않고 부드럽게 나타나게 한다(확인창과 같은 연출).
        if (!_cardBuilt)
            UIPopIn.Attach(panel);
    }

    public void Open(EnchantAltar altar)
    {
        if (altar == null)
            return;

        // 이 컴포넌트는 기존 패널(처음엔 비활성) 위에 있어 Awake에 기대지 않고, 처음 열 때 카드를 만든다.
        if (useCardStyle && !_cardBuilt)
            BuildCard();

        _altar = altar;
        SetText(messageText, "");

        if (_cardBuilt)
            RefreshCard();

        if (panel != null)
        {
            if (_cardBuilt)
                panel.transform.SetAsLastSibling();
            panel.SetActive(true);
        }
    }

    public void Close()
    {
        _altar = null;
        if (panel != null)
            panel.SetActive(false);
    }

    private void OnWeapon()
    {
        ApplyMagic(EquipmentSlot.Weapon, _altar != null ? _altar.RolledWeaponMagic : null, "장착 무기 없음");
    }

    private void OnArmor()
    {
        ApplyMagic(EquipmentSlot.Armor, _altar != null ? _altar.RolledArmorMagic : null, "장착 방어구 없음");
    }

    // 장착 슬롯 장비에 마법 부여 (덮어쓰기 허용)
    private void ApplyMagic(EquipmentSlot slot, MagicData magic, string emptyMessage)
    {
        if (_altar == null)
            return;

        if (magic == null)
        {
            SetText(messageText, "부여할 마법 없음");
            return;
        }

        if (!ResolveEquipment())
        {
            SetText(messageText, "장비 시스템 없음");
            return;
        }

        if (!_equipment.TryGetEquipped(slot, out NYHEquipmentItemInstance item)
            || item.SourceInstance is not EquipmentInstance inst)
        {
            SetText(messageText, emptyMessage);
            return;
        }

        inst.magic = magic;

        // 장착 UI/스탯 재계산 (해제·재장착 없이 내부 값만 변경)
        if (_equipment.TryGetEquippedInventoryItem(slot, 0, out InventoryItem view))
            _equipment.NotifyEquippedInventoryItemStateChanged(view);

        _altar.MarkUsed();
        Close();
    }

    private bool ResolveEquipment()
    {
        if (_equipment == null)
            _equipment = FindFirstObjectByType<NYHEquipmentController>();
        return _equipment != null;
    }

    private static void SetText(TMP_Text text, string value)
    {
        if (text != null)
            text.text = value;
    }

    // ───────────────────────────── 카드 스타일 UI ─────────────────────────────

    /// <summary>
    /// 게임 종료 확인창·상점 구매창과 같은 카드형 마법 부여 창을 만든다.
    /// 배치(카드 640x540): 제목 / 구분선 / 안내 / [무기 칸] [방어구 칸] / 안내 메시지 / 취소 버튼
    /// 각 칸에는 지금 장착한 장비의 아이콘과 이름을 보여주고, 장착한 장비가 없으면 칸을 비활성화한다.
    /// 부여 로직(ApplyMagic)과 제단 연동은 기존 그대로 쓴다.
    /// </summary>
    private void BuildCard()
    {
        Transform rootCanvas = PixelUiKit.FindRootCanvas(transform);
        if (rootCanvas == null)
            return;

        Sprite sprite = cardSprite != null ? cardSprite : PixelUiKit.FindPanelSpriteInScene();
        Sprite sliced = PixelUiKit.MakeSlicedSprite(sprite);
        TMP_FontAsset font = FindLegacyFont();
        Color cardColor = PixelUiKit.CardColor;
        Color textColor = PixelUiKit.TextColor;
        Color mutedColor = new Color(textColor.r, textColor.g, textColor.b, 0.7f);
        Color slotTint = PixelUiKit.SecondaryButtonTint(cardColor);

        Sprite weaponEmpty = weaponButton != null && weaponButton.image != null ? weaponButton.image.sprite : null;
        Sprite armorEmpty = armorButton != null && armorButton.image != null ? armorButton.image.sprite : null;

        GameObject legacyPanel = panel;

        RectTransform root = PixelUiKit.CreateDimRoot("[EnchantCard]", rootCanvas);
        RectTransform card = PixelUiKit.CreateRect("Card", root);
        PixelUiKit.Place(card, Vector2.zero, new Vector2(CardWidth, CardHeight));
        PixelUiKit.AddPanelImage(card.gameObject, sliced, cardColor).raycastTarget = true;

        float top = CardHeight * 0.5f;

        _titleText = PixelUiKit.CreateText("Title", card, font, 40f, textColor);
        PixelUiKit.Place(_titleText.rectTransform, new Vector2(0f, top - 46f), new Vector2(CardWidth - 80f, 56f));

        PixelUiKit.CreateDivider(card, new Vector2(0f, top - 82f), CardWidth - 96f, textColor);

        _guideText = PixelUiKit.CreateText("Guide", card, font, 24f, mutedColor);
        PixelUiKit.Place(_guideText.rectTransform, new Vector2(0f, top - 116f), new Vector2(CardWidth - 80f, 36f));

        // 선택 칸 2개
        float tileY = 20f;
        float tileX = (TileWidth + TileGap) * 0.5f;
        _weaponTile = CreateTile("WeaponTile", card, new Vector2(-tileX, tileY), sliced, slotTint, font, textColor, mutedColor, weaponEmpty);
        _armorTile = CreateTile("ArmorTile", card, new Vector2(tileX, tileY), sliced, slotTint, font, textColor, mutedColor, armorEmpty);
        _weaponTile.button.onClick.AddListener(OnWeapon);
        _armorTile.button.onClick.AddListener(OnArmor);

        // 안내 메시지(장착 없음 등)
        TextMeshProUGUI message = PixelUiKit.CreateText("Message", card, font, 24f, PixelUiKit.WarningTextColor);
        PixelUiKit.Place(message.rectTransform, new Vector2(0f, -118f), new Vector2(CardWidth - 80f, 32f));

        // 취소
        Button cancel = PixelUiKit.CreateButton("CancelButton", card, sliced, slotTint, font, 30f, textColor, out TextMeshProUGUI cancelLabel);
        PixelUiKit.Place((RectTransform)cancel.transform, new Vector2(0f, -top + 28f + 35f), new Vector2(230f, 70f));
        cancel.onClick.AddListener(Close);
        _cancelLabel = cancelLabel;

        // 배경은 페이드, 카드는 살짝 커지며 나타나게(확인창과 같은 연출)
        UIPopIn.Attach(root.gameObject, true, 0.95f, card);
        root.gameObject.SetActive(false);

        // 기존 패널은 쓰지 않으므로 꺼두고, 로직이 쓰는 참조를 새 UI로 바꾼다.
        if (legacyPanel != null && legacyPanel != gameObject)
            legacyPanel.SetActive(false);

        panel = root.gameObject;
        messageText = message;
        _cardBuilt = true;
    }

    private ChoiceTile CreateTile(string name, Transform parent, Vector2 position, Sprite sliced, Color tint,
        TMP_FontAsset font, Color textColor, Color mutedColor, Sprite emptySprite)
    {
        // 칸 전체가 버튼. 라벨은 CreateButton이 만든 것을 위치만 바꿔 쓴다.
        Button button = PixelUiKit.CreateButton(name, parent, sliced, tint, font, 30f, textColor, out TextMeshProUGUI label);
        PixelUiKit.Place((RectTransform)button.transform, position, new Vector2(TileWidth, TileHeight));
        PixelUiKit.Place(label.rectTransform, new Vector2(0f, -28f), new Vector2(TileWidth - 20f, 40f));

        ColorBlock colors = button.colors;
        colors.disabledColor = new Color(0.82f, 0.82f, 0.82f, 0.7f);
        button.colors = colors;

        // 아이콘 칸(카드보다 한 단계 더 어둡게) + 아이콘
        RectTransform slot = PixelUiKit.CreateRect("IconSlot", button.transform);
        PixelUiKit.Place(slot, new Vector2(0f, 42f), new Vector2(92f, 92f));
        PixelUiKit.AddPanelImage(slot.gameObject, sliced, PixelUiKit.SecondaryButtonTint(tint)).raycastTarget = false;

        RectTransform iconRect = PixelUiKit.CreateRect("Icon", slot);
        PixelUiKit.Place(iconRect, Vector2.zero, new Vector2(66f, 66f));
        Image icon = iconRect.gameObject.AddComponent<Image>();
        icon.preserveAspect = true;
        icon.raycastTarget = false;

        TextMeshProUGUI equipped = PixelUiKit.CreateText("Equipped", button.transform, font, 20f, mutedColor);
        PixelUiKit.Place(equipped.rectTransform, new Vector2(0f, -66f), new Vector2(TileWidth - 24f, 30f));
        equipped.enableAutoSizing = true;
        equipped.fontSizeMin = 14f;
        equipped.fontSizeMax = 20f;

        return new ChoiceTile { button = button, icon = icon, label = label, equipped = equipped, emptySprite = emptySprite };
    }

    // 열 때마다 현재 언어 문구와 장착 장비를 다시 표시한다.
    private void RefreshCard()
    {
        SetText(_titleText, LocalizationManager.GetOrDefault("msg_마법부여", "마법 부여"));
        SetText(_guideText, LocalizationManager.GetOrDefault("dlg_마법부여_안내", "마법을 부여할 장비를 고르세요"));
        SetText(_cancelLabel, LocalizationManager.GetOrDefault("bt_취소", "취소"));

        RefreshTile(_weaponTile, EquipmentSlot.Weapon, LocalizationManager.GetOrDefault("dlg_무기", "무기"));
        RefreshTile(_armorTile, EquipmentSlot.Armor, LocalizationManager.GetOrDefault("dlg_방어구", "방어구"));
    }

    private void RefreshTile(ChoiceTile tile, EquipmentSlot slot, string label)
    {
        if (tile == null)
            return;

        tile.label.text = label;

        EquipmentInstance inst = null;
        if (ResolveEquipment() && _equipment.TryGetEquipped(slot, out NYHEquipmentItemInstance item))
            inst = item.SourceInstance as EquipmentInstance;

        bool hasItem = inst != null && inst.data != null;
        tile.button.interactable = hasItem;

        Sprite iconSprite = hasItem && inst.data.Icon != null ? inst.data.Icon : tile.emptySprite;
        tile.icon.sprite = iconSprite;
        tile.icon.enabled = iconSprite != null;
        tile.icon.color = hasItem ? Color.white : new Color(1f, 1f, 1f, 0.5f);

        if (!hasItem)
        {
            tile.equipped.text = LocalizationManager.GetOrDefault("dlg_장착없음", "장착 없음");
            return;
        }

        // 강화 수치는 감정된 장비만 보여준다(인벤토리 툴팁과 같은 규칙).
        string itemName = inst.data.LocalizedName;
        if (inst.isAnalyzed && inst.enhanceLevel > 0)
            itemName += $" +{inst.enhanceLevel}";
        tile.equipped.text = itemName;
    }

    // 기존 패널에 쓰인 폰트를 그대로 쓴다(없으면 TMP 기본 폰트).
    private TMP_FontAsset FindLegacyFont()
    {
        if (messageText != null && messageText.font != null)
            return messageText.font;

        GameObject legacy = panel != null ? panel : gameObject;
        TMP_Text any = legacy.GetComponentInChildren<TMP_Text>(true);
        return any != null && any.font != null ? any.font : TMP_Settings.defaultFontAsset;
    }
}
