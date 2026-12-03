using System.Collections.Generic;
using PrototypeRT;
using UnityEngine;

/// <summary>
/// 게임 중 Ctrl+Shift+Q로 여는 통합 디버그 창입니다(에디터·빌드 모두 동작).
/// 기존 DebugPlayer의 단축키 기능을 클릭형 창 하나로 모았습니다.
///
/// 탭 구성
///  - 플레이어 : 체력/무적/레벨/경험치/골드/포션/열쇠
///  - 스탯     : 스탯별 증감, 값 직접 설정
///  - 아이템   : ItemDatabase 전체 목록 검색, 아이템 번호(ID) 입력으로 생성, 장비 즉시 장착
///  - 층/진행  : 다음 층, 원하는 층으로 이동, 시간 조절, 게임 속도, 시야, 적 처치
///  - 상태이상 : 원하는 상태이상을 플레이어에게 적용
///
/// 에디터와 Development Build에서는 씬에 배치하지 않아도 자동으로 생성됩니다.
/// 창 위에 마우스가 있거나 입력칸에 타이핑 중일 때는 플레이어 이동/공격/단축키 입력을 막습니다.
/// </summary>
public class DebugConsoleWindow : MonoBehaviour
{
    private const string InputBlockSource = "DebugConsoleWindow";
    private const int WindowId = 0x0DEB06;
    private const float BaseWidth = 600f;
    private const float BaseHeight = 680f;

    [Header("열기/닫기")]
    [Tooltip("디버그 창을 여닫는 키입니다. Ctrl + Shift와 함께 눌러야 열립니다(기본 Ctrl+Shift+Q).")]
    [SerializeField] private KeyCode toggleKey = KeyCode.Q;
    [Tooltip("화면 우상단에 작은 [DEBUG] 버튼을 표시해 클릭으로도 열 수 있게 합니다. 빌드에서 일반 플레이어가 누르지 않도록 기본은 꺼둡니다.")]
    [SerializeField] private bool showCornerButton = false;

    [Header("표시")]
    [Tooltip("창 크기 배율입니다. 1080p 기준 해상도 배율에 곱해집니다.")]
    [SerializeField, Range(0.6f, 2f)] private float uiScale = 1f;

    private static readonly string[] TabNames = { "플레이어", "스탯", "아이템", "층/진행", "상태이상" };
    private static readonly string[] ItemTypeFilterNames = { "전체", "장비", "포션", "스크롤", "기타", "유물" };

    private static readonly NYHStatType[] EditableStats =
    {
        NYHStatType.Health, NYHStatType.Strength, NYHStatType.MoveSpeed, NYHStatType.AttackSpeed,
        NYHStatType.Accuracy, NYHStatType.Defense, NYHStatType.Evasion, NYHStatType.Hunger
    };

    private bool _visible;
    private int _tab;
    private Rect _windowRect = new Rect(40f, 40f, BaseWidth, BaseHeight);
    private Vector2 _scroll;
    private Vector2 _itemScroll;
    private string _lastMessage = "Ctrl+Shift+Q로 창을 여닫을 수 있습니다.";
    private bool _blockingInput;
    private bool _clickKillMode;

    // 입력칸 문자열
    private string _amountText = "10";
    private string _expText = "50";
    private string _levelText = "5";
    private string _goldText = "1000";
    private string _itemIdText = "";
    private string _itemCountText = "1";
    private string _itemSearch = "";
    private int _itemTypeFilter;
    private string _depthText = "5";
    private string _timeText = "60";
    private int _statusIndex;
    private string _statusDurationText = "5";
    private string _statusPowerText = "1";
    private readonly Dictionary<NYHStatType, string> _statInputs = new();

    // 캐시된 참조
    private GridPlayer _player;
    private GridPlayerHealth _health;
    private PlayerLevelSystem _level;
    private StatusController _status;
    private InventoryController _inventory;
    private GroundItemController _ground;
    private NYHEquipmentController _equipment;
    private FloorTransitionController _floor;
    private PlayerStatsView _statsView;
    private float _nextResolveTime;

    private List<ItemBase> _sortedItems;
    private GUIStyle _richLabel;
    private GUIStyle _headerLabel;

    // 에디터와 빌드 모두에서 자동 생성한다. 숨겨진 단축키(Ctrl+Shift+Q)로만 열 수 있다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (FindAnyObjectByType<DebugConsoleWindow>() != null)
            return;

        var go = new GameObject("[DebugConsoleWindow]");
        DontDestroyOnLoad(go);
        go.AddComponent<DebugConsoleWindow>();
    }

    private static bool IsToggleComboDown(KeyCode key)
    {
        if (key == KeyCode.None || !Input.GetKeyDown(key))
            return false;

        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        return ctrl && shift;
    }

    private void OnDisable()
    {
        KeyBindingManager.SetUiInputBlock(InputBlockSource, false);
    }

    // ───────────────────────────── 입력 / 갱신 ─────────────────────────────

    private void Update()
    {
        if (IsToggleComboDown(toggleKey))
            SetVisible(!_visible);

        if (_visible && _clickKillMode && Input.GetMouseButtonDown(0) && !IsMouseOverWindow())
            KillMonsterAtMouse();

        UpdateInputBlock();
    }

    private void SetVisible(bool visible)
    {
        _visible = visible;
        if (!visible)
        {
            GUIUtility.keyboardControl = 0;
            _clickKillMode = false;
        }
        else
        {
            ResolveReferences(true);
        }
        UpdateInputBlock();
    }

    private void UpdateInputBlock()
    {
        bool block = _visible && (IsMouseOverWindow() || GUIUtility.keyboardControl != 0 || _clickKillMode);
        if (block == _blockingInput)
            return;

        _blockingInput = block;
        KeyBindingManager.SetUiInputBlock(InputBlockSource, block);
    }

    private float Scale => Mathf.Max(0.5f, Screen.height / 1080f) * uiScale;

    private bool IsMouseOverWindow()
    {
        if (!_visible)
            return false;

        Vector3 m = Input.mousePosition;
        Vector2 guiPos = new Vector2(m.x, Screen.height - m.y) / Scale;
        return _windowRect.Contains(guiPos);
    }

    private void ResolveReferences(bool force = false)
    {
        if (!force && Time.unscaledTime < _nextResolveTime)
            return;
        _nextResolveTime = Time.unscaledTime + 1f;

        if (_player == null) _player = FindAnyObjectByType<GridPlayer>();
        if (_health == null) _health = GridPlayerHealth.Instance != null ? GridPlayerHealth.Instance : FindAnyObjectByType<GridPlayerHealth>();
        if (_level == null) _level = PlayerLevelSystem.Instance != null ? PlayerLevelSystem.Instance : FindAnyObjectByType<PlayerLevelSystem>();
        if (_status == null && _player != null) _status = _player.GetComponent<StatusController>();
        if (_inventory == null) _inventory = FindAnyObjectByType<InventoryController>();
        if (_ground == null) _ground = FindAnyObjectByType<GroundItemController>();
        if (_equipment == null) _equipment = FindAnyObjectByType<NYHEquipmentController>();
        if (_floor == null) _floor = FindAnyObjectByType<FloorTransitionController>();
        if (_statsView == null) _statsView = FindStatsView();
    }

    private static PlayerStatsView FindStatsView()
    {
        PlayerStatsView active = FindAnyObjectByType<PlayerStatsView>();
        if (active != null) return active;

        foreach (PlayerStatsView view in Resources.FindObjectsOfTypeAll<PlayerStatsView>())
        {
            if (view != null && view.gameObject.scene.IsValid())
                return view;
        }
        return null;
    }

    private void RefreshStatsUI()
    {
        if (_statsView != null)
            _statsView.Refresh();
    }

    private void Log(string message)
    {
        _lastMessage = message;
        Debug.Log($"[DebugConsole] {message}");
    }

    // ───────────────────────────── GUI ─────────────────────────────

    private void OnGUI()
    {
        EnsureStyles();
        Matrix4x4 prevMatrix = GUI.matrix;
        float scale = Scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        if (showCornerButton)
        {
            float screenW = Screen.width / scale;
            if (GUI.Button(new Rect(screenW - 78f, 6f, 72f, 24f), _visible ? "DEBUG ▲" : "DEBUG ▼"))
                SetVisible(!_visible);
        }

        if (_visible)
        {
            ResolveReferences();
            _windowRect = GUILayout.Window(WindowId, _windowRect, DrawWindow, "디버그 콘솔  (Ctrl+Shift+Q)");
            ClampWindowToScreen(scale);
        }

        GUI.matrix = prevMatrix;
    }

    private void EnsureStyles()
    {
        if (_richLabel != null)
            return;

        _richLabel = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
        _headerLabel = new GUIStyle(GUI.skin.label) { richText = true, fontStyle = FontStyle.Bold, fontSize = 14 };
    }

    private void ClampWindowToScreen(float scale)
    {
        float w = Screen.width / scale;
        float h = Screen.height / scale;
        _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, w - 120f));
        _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, h - 40f));
    }

    private void DrawWindow(int id)
    {
        GUILayout.BeginHorizontal();
        int newTab = GUILayout.Toolbar(_tab, TabNames, GUILayout.Height(26f));
        if (newTab != _tab)
        {
            _tab = newTab;
            _scroll = Vector2.zero;
            GUIUtility.keyboardControl = 0;
        }
        if (GUILayout.Button("A-", GUILayout.Width(30f))) uiScale = Mathf.Max(0.6f, uiScale - 0.1f);
        if (GUILayout.Button("A+", GUILayout.Width(30f))) uiScale = Mathf.Min(2f, uiScale + 0.1f);
        if (GUILayout.Button("X", GUILayout.Width(26f))) SetVisible(false);
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);

        _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(BaseHeight - 110f));
        switch (_tab)
        {
            case 0: DrawPlayerTab(); break;
            case 1: DrawStatsTab(); break;
            case 2: DrawItemTab(); break;
            case 3: DrawFloorTab(); break;
            case 4: DrawStatusTab(); break;
        }
        GUILayout.EndScrollView();

        GUILayout.Box(_lastMessage, GUILayout.ExpandWidth(true));

        // 빈 곳 클릭 시 입력칸 포커스 해제 → 다시 플레이어 조작 가능
        if (Event.current.type == EventType.MouseDown && GUIUtility.hotControl == 0)
            GUIUtility.keyboardControl = 0;

        GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
    }

    private void Header(string text)
    {
        GUILayout.Space(6f);
        GUILayout.Label($"<color=#ffd166>{text}</color>", _headerLabel);
    }

    private static string IntField(string value, float width = 70f)
    {
        return GUILayout.TextField(value, 9, GUILayout.Width(width));
    }

    private static int ParseInt(string text, int fallback)
    {
        return int.TryParse(text, out int v) ? v : fallback;
    }

    private static float ParseFloat(string text, float fallback)
    {
        return float.TryParse(text, out float v) ? v : fallback;
    }

    // ───────────────────────────── 플레이어 탭 ─────────────────────────────

    private void DrawPlayerTab()
    {
        if (_health == null)
        {
            GUILayout.Label("플레이어를 찾을 수 없습니다. (인게임 씬에서 사용하세요)");
            return;
        }

        Header("체력");
        GUILayout.Label($"HP <b>{_health.CurrentHp} / {_health.MaxHp}</b>   포션 {_health.PotionCount}개", _richLabel);

        GridPlayerHealth.DebugInvincible = GUILayout.Toggle(GridPlayerHealth.DebugInvincible, " 무적 모드 (받는 피해 무시)");

        GUILayout.BeginHorizontal();
        GUILayout.Label("수치", GUILayout.Width(40f));
        _amountText = IntField(_amountText);
        int amount = Mathf.Max(1, ParseInt(_amountText, 10));
        if (GUILayout.Button($"피해 {amount}")) { _health.TakeDamage(amount); Log($"플레이어 피해 {amount} → HP {_health.CurrentHp}/{_health.MaxHp}"); RefreshStatsUI(); }
        if (GUILayout.Button($"회복 {amount}")) { _health.Heal(amount); Log($"회복 {amount} → HP {_health.CurrentHp}/{_health.MaxHp}"); RefreshStatsUI(); }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("풀회복")) { _health.Heal(_health.MaxHp); Log("체력 전부 회복"); RefreshStatsUI(); }
        if (GUILayout.Button("즉사 (사망 테스트)"))
        {
            bool prev = GridPlayerHealth.DebugInvincible;
            GridPlayerHealth.DebugInvincible = false;
            _health.TakeDamage(_health.MaxHp + 999999);
            GridPlayerHealth.DebugInvincible = prev;
            Log("플레이어 사망 테스트");
        }
        if (GUILayout.Button("포션 +1")) { _health.AddPotion(1); Log($"포션 추가 → {_health.PotionCount}개"); }
        GUILayout.EndHorizontal();

        Header("레벨 / 경험치");
        if (_level != null)
        {
            GUILayout.Label($"Lv <b>{_level.Level}</b> / {_level.MaxLevel}   EXP {_level.ExpDisplayText}", _richLabel);

            GUILayout.BeginHorizontal();
            _expText = IntField(_expText);
            if (GUILayout.Button("경험치 추가")) { int e = Mathf.Max(1, ParseInt(_expText, 50)); _level.AddExp(e); Log($"경험치 +{e} → Lv {_level.Level}"); RefreshStatsUI(); }
            if (GUILayout.Button("즉시 레벨업 (보상 적용)"))
            {
                if (_level.IsMaxLevel) Log("이미 최대 레벨입니다.");
                else { _level.AddExp(Mathf.Max(1, _level.RequiredExp - _level.CurrentExp)); Log($"레벨업 → Lv {_level.Level}"); RefreshStatsUI(); }
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            _levelText = IntField(_levelText);
            if (GUILayout.Button("레벨 직접 설정 (스탯 보상 없음)"))
            {
                _level.SetLevelExp(ParseInt(_levelText, _level.Level), 0);
                Log($"레벨 설정 → Lv {_level.Level}");
                RefreshStatsUI();
            }
            GUILayout.EndHorizontal();
        }
        else GUILayout.Label("PlayerLevelSystem 없음");

        Header("골드");
        if (Wallet.Instance != null)
        {
            GUILayout.Label($"보유 골드 <b>{Wallet.Instance.Balance}G</b>", _richLabel);
            GUILayout.BeginHorizontal();
            _goldText = IntField(_goldText);
            int gold = ParseInt(_goldText, 1000);
            if (GUILayout.Button("추가")) { Wallet.Instance.SetBalance(Wallet.Instance.Balance + gold); Log($"골드 +{gold} → {Wallet.Instance.Balance}G"); }
            if (GUILayout.Button("설정")) { Wallet.Instance.SetBalance(gold); Log($"골드 설정 → {Wallet.Instance.Balance}G"); }
            if (GUILayout.Button("0으로")) { Wallet.Instance.SetBalance(0); Log("골드 0"); }
            GUILayout.EndHorizontal();
        }
        else GUILayout.Label("Wallet 없음");

        Header("열쇠");
        if (KeyInventory.Instance != null)
        {
            GUILayout.BeginHorizontal();
            foreach (KeyType key in System.Enum.GetValues(typeof(KeyType)))
            {
                if (GUILayout.Button($"{KeyName(key)} +1 ({KeyInventory.Instance.GetCount(key)})"))
                {
                    KeyInventory.Instance.Grant(key, 1);
                    Log($"{KeyName(key)} 열쇠 지급");
                }
            }
            GUILayout.EndHorizontal();
        }
        else GUILayout.Label("KeyInventory 없음");
    }

    private static string KeyName(KeyType key) => key switch
    {
        KeyType.SpecialRoom => "스페셜방 열쇠",
        KeyType.RingChest => "반지상자 열쇠",
        _ => key.ToString()
    };

    // ───────────────────────────── 스탯 탭 ─────────────────────────────

    private void DrawStatsTab()
    {
        NYHPlayerStats stats = NYHPlayerStats.Instance;
        if (stats == null)
        {
            GUILayout.Label("NYHPlayerStats를 찾을 수 없습니다.");
            return;
        }

        Header("베이스 스탯 (장비/상태이상 보정 전 값)");
        foreach (NYHStatType type in EditableStats)
        {
            int current = GetStat(stats, type);
            if (!_statInputs.ContainsKey(type))
                _statInputs[type] = current.ToString();

            GUILayout.BeginHorizontal();
            GUILayout.Label($"{StatName(type)}", GUILayout.Width(90f));
            GUILayout.Label($"<b>{current}</b>", _richLabel, GUILayout.Width(45f));
            if (GUILayout.Button("-10", GUILayout.Width(38f))) ChangeStat(stats, type, -10);
            if (GUILayout.Button("-1", GUILayout.Width(32f))) ChangeStat(stats, type, -1);
            if (GUILayout.Button("+1", GUILayout.Width(32f))) ChangeStat(stats, type, 1);
            if (GUILayout.Button("+10", GUILayout.Width(38f))) ChangeStat(stats, type, 10);
            GUILayout.Space(8f);
            _statInputs[type] = IntField(_statInputs[type], 55f);
            if (GUILayout.Button("설정", GUILayout.Width(44f)))
                ChangeStat(stats, type, ParseInt(_statInputs[type], current) - current);
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("전투 스탯 일괄 +1")) BulkCombatStats(stats, 1);
        if (GUILayout.Button("전투 스탯 일괄 -1")) BulkCombatStats(stats, -1);
        if (GUILayout.Button("명중률 0 (Miss 테스트)")) ChangeStat(stats, NYHStatType.Accuracy, -stats.Accuracy);
        GUILayout.EndHorizontal();

        GUILayout.Label("<size=11><color=#aaaaaa>※ 최대 체력(Health) 증가 시 증가분만큼 현재 체력도 회복됩니다. 명중/회피 0~100, 배고픔 0~10 범위로 제한됩니다.</color></size>", _richLabel);
    }

    private void ChangeStat(NYHPlayerStats stats, NYHStatType type, int delta)
    {
        if (delta == 0) return;
        int before = GetStat(stats, type);
        stats.AddStat(type, delta);
        int after = GetStat(stats, type);
        _statInputs[type] = after.ToString();
        Log($"{StatName(type)} {before} → {after}");
        RefreshStatsUI();
    }

    private void BulkCombatStats(NYHPlayerStats stats, int delta)
    {
        stats.AddStat(NYHStatType.Strength, delta);
        stats.AddStat(NYHStatType.MoveSpeed, delta);
        stats.AddStat(NYHStatType.AttackSpeed, delta);
        stats.AddStat(NYHStatType.Accuracy, delta);
        stats.AddStat(NYHStatType.Evasion, delta);
        foreach (NYHStatType t in EditableStats) _statInputs[t] = GetStat(stats, t).ToString();
        Log($"힘/이속/공속/명중/회피 {(delta > 0 ? "+" : "")}{delta}");
        RefreshStatsUI();
    }

    private static int GetStat(NYHPlayerStats s, NYHStatType type) => type switch
    {
        NYHStatType.Health => s.MaxHealth,
        NYHStatType.Strength => s.Strength,
        NYHStatType.MoveSpeed => s.MoveSpeed,
        NYHStatType.AttackSpeed => s.AttackSpeed,
        NYHStatType.Accuracy => s.Accuracy,
        NYHStatType.Defense => s.Defense,
        NYHStatType.Evasion => s.Evasion,
        NYHStatType.Hunger => s.Hungry,
        _ => 0
    };

    private static string StatName(NYHStatType type) => type switch
    {
        NYHStatType.Health => "최대 체력",
        NYHStatType.Strength => "힘",
        NYHStatType.MoveSpeed => "이동 속도",
        NYHStatType.AttackSpeed => "공격 속도",
        NYHStatType.Accuracy => "명중률",
        NYHStatType.Defense => "방어력",
        NYHStatType.Evasion => "회피",
        NYHStatType.Hunger => "배고픔",
        _ => type.ToString()
    };

    // ───────────────────────────── 아이템 탭 ─────────────────────────────

    private void DrawItemTab()
    {
        ItemDatabase db = ItemDatabase.Instance;
        if (db == null)
        {
            GUILayout.Label("Resources/ItemDatabase 를 찾을 수 없습니다.");
            return;
        }

        if (_sortedItems == null)
        {
            _sortedItems = new List<ItemBase>();
            foreach (ItemBase it in db.Items)
                if (it != null) _sortedItems.Add(it);
            _sortedItems.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        Header("아이템 번호로 생성");
        GUILayout.BeginHorizontal();
        GUILayout.Label("ID", GUILayout.Width(22f));
        GUI.SetNextControlName("DebugItemId");
        _itemIdText = IntField(_itemIdText, 80f);
        GUILayout.Label("개수", GUILayout.Width(32f));
        _itemCountText = IntField(_itemCountText, 45f);

        ItemBase preview = int.TryParse(_itemIdText, out int previewId) ? db.GetItem(previewId) : null;
        bool enterPressed = Event.current.type == EventType.KeyDown
                            && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter)
                            && GUI.GetNameOfFocusedControl() == "DebugItemId";
        if (GUILayout.Button("생성", GUILayout.Width(60f)) || enterPressed)
        {
            if (preview != null) GiveItem(preview, ParseInt(_itemCountText, 1));
            else Log($"ID {_itemIdText} 아이템이 없습니다.");
            if (enterPressed) Event.current.Use();
        }
        if (preview != null && preview.Slot != EquipmentSlot.None && GUILayout.Button("장착", GUILayout.Width(50f)))
            EquipItem(preview);
        GUILayout.EndHorizontal();
        GUILayout.Label(preview != null
            ? $"→ <color=#8ecae6>{ItemLabel(preview)}</color>"
            : "<color=#888888>→ 아래 목록에서 번호를 확인하거나 바로 [추가] 버튼을 누르세요.</color>", _richLabel);

        Header($"아이템 목록 ({_sortedItems.Count}개)");
        GUILayout.BeginHorizontal();
        GUILayout.Label("검색", GUILayout.Width(32f));
        _itemSearch = GUILayout.TextField(_itemSearch, 40, GUILayout.Width(180f));
        if (GUILayout.Button("지우기", GUILayout.Width(56f))) { _itemSearch = ""; GUIUtility.keyboardControl = 0; }
        GUILayout.EndHorizontal();
        _itemTypeFilter = GUILayout.Toolbar(_itemTypeFilter, ItemTypeFilterNames);

        int count = Mathf.Max(1, ParseInt(_itemCountText, 1));
        string search = _itemSearch.Trim();

        _itemScroll = GUILayout.BeginScrollView(_itemScroll, GUILayout.Height(330f));
        int shown = 0;
        foreach (ItemBase item in _sortedItems)
        {
            if (!PassesFilter(item, search)) continue;
            shown++;

            GUILayout.BeginHorizontal();
            GUILayout.Label(ItemLabel(item), _richLabel);
            if (GUILayout.Button(count > 1 ? $"추가 x{count}" : "추가", GUILayout.Width(70f)))
                GiveItem(item, count);
            if (item.Slot != EquipmentSlot.None)
            {
                if (GUILayout.Button("장착", GUILayout.Width(48f))) EquipItem(item);
            }
            else GUILayout.Space(52f);
            GUILayout.EndHorizontal();
        }
        if (shown == 0) GUILayout.Label("검색 결과가 없습니다.");
        GUILayout.EndScrollView();

        if (GUILayout.Button("목록 새로고침")) _sortedItems = null;
    }

    private bool PassesFilter(ItemBase item, string search)
    {
        if (_itemTypeFilter > 0 && (int)item.ItemType != _itemTypeFilter - 1)
            return false;
        if (string.IsNullOrEmpty(search))
            return true;

        if (item.Id.ToString().Contains(search)) return true;
        if (!string.IsNullOrEmpty(item.Name) && item.Name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
        string localized = item.LocalizedName;
        if (!string.IsNullOrEmpty(localized) && localized.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return item.name.IndexOf(search, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ItemLabel(ItemBase item)
    {
        string name = item.LocalizedName;
        if (string.IsNullOrEmpty(name)) name = item.name;
        string slot = item.Slot != EquipmentSlot.None ? $"/{item.Slot}" : "";
        return $"<b>[{item.Id}]</b> {name} <color=#999999>({item.ItemType}{slot})</color>";
    }

    private void GiveItem(ItemBase item, int count)
    {
        ResolveReferences(true);
        count = Mathf.Clamp(count, 1, 99);

        int added = 0, dropped = 0;
        for (int i = 0; i < count; i++)
        {
            ItemInstance instance = item.CreateInstance();
            if (_inventory != null && _inventory.TryAddItem(instance))
                added++;
            else if (_ground != null && _ground.DropItem(instance, 1))
                dropped++;
        }

        string name = string.IsNullOrEmpty(item.LocalizedName) ? item.name : item.LocalizedName;
        if (added + dropped == 0)
            Log($"[{item.Id}] {name} 생성 실패 (인벤토리/바닥 모두 실패)");
        else
            Log($"[{item.Id}] {name} 인벤토리 {added}개" + (dropped > 0 ? $", 공간 부족으로 발밑에 {dropped}개" : ""));
        RefreshStatsUI();
    }

    private void EquipItem(ItemBase item)
    {
        ResolveReferences(true);
        if (_equipment == null) { Log("NYHEquipmentController 없음"); return; }

        bool ok = _equipment.TryEquip(item);
        Log($"[{item.Id}] {item.LocalizedName} 장착 {(ok ? "성공" : "실패 (힘 부족/슬롯 문제 등)")}");
        RefreshStatsUI();
    }

    // ───────────────────────────── 층 / 진행 탭 ─────────────────────────────

    private void DrawFloorTab()
    {
        RunState run = RunState.Instance;
        int finalDepth = _floor != null ? _floor.FinalDepth : 15;

        Header("층 이동");
        if (run == null || _floor == null)
        {
            GUILayout.Label("RunState / FloorTransitionController 없음 (인게임 씬에서 사용하세요)");
        }
        else
        {
            bool busy = _floor.IsTransitioning;
            GUILayout.Label($"현재 <b>{run.CurrentDepth}층</b> / {finalDepth}층" + (busy ? "  <color=#ff9f1c>(전환 중...)</color>" : ""), _richLabel);

            GUI.enabled = !busy;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("다음 층으로 (출구 통과와 동일, 저장됨)"))
            {
                GameEvents.OnLevelComplete?.Invoke();
                Log(run.CurrentDepth >= finalDepth ? "최종층 클리어 처리" : "다음 층으로 이동");
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("목표 층", GUILayout.Width(50f));
            _depthText = IntField(_depthText, 50f);
            if (GUILayout.Button("이동 (저장 안 함)")) JumpToDepth(ParseInt(_depthText, run.CurrentDepth));
            GUILayout.EndHorizontal();

            // 1~finalDepth 빠른 버튼 (★ 보스층, $ 상점층)
            MapGenerator map = MapGenerator.Instance;
            const int perRow = 5;
            for (int d = 1; d <= finalDepth; d++)
            {
                if ((d - 1) % perRow == 0) GUILayout.BeginHorizontal();
                string mark = map != null && map.IsBossDepth(d) ? "★" : (map != null && map.IsShopDepth(d) ? "$" : "");
                string label = d == run.CurrentDepth ? $"[{d}층{mark}]" : $"{d}층{mark}";
                if (GUILayout.Button(label)) JumpToDepth(d);
                if (d % perRow == 0 || d == finalDepth) GUILayout.EndHorizontal();
            }
            GUI.enabled = true;
            GUILayout.Label("<size=11><color=#aaaaaa>★ 보스층  $ 상점층 — 층 이동 시 맵/적/타이머가 해당 층 기준으로 새로 생성됩니다.</color></size>", _richLabel);
        }

        Header("시간 (타이머)");
        TimeSystem time = TimeSystem.Instance;
        if (time != null)
        {
            string remain = float.IsInfinity(time.TimeRemaining) ? "∞" : $"{time.TimeRemaining:0.0}초";
            GUILayout.Label($"남은 시간 <b>{remain}</b>  {(time.IsRunning ? "진행 중" : "<color=#ff9f1c>정지</color>")}", _richLabel);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+10초")) { time.AddTime(10f); Log("시간 +10초"); }
            if (GUILayout.Button("+30초")) { time.AddTime(30f); Log("시간 +30초"); }
            if (GUILayout.Button("+60초")) { time.AddTime(60f); Log("시간 +60초"); }
            if (GUILayout.Button("무한")) { time.SetInfinite(); Log("시간 무한"); }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            _timeText = IntField(_timeText, 60f);
            if (GUILayout.Button("초로 설정")) { float t = Mathf.Max(0f, ParseFloat(_timeText, 60f)); time.SetTime(t); Log($"시간 {t}초로 설정"); }
            if (GUILayout.Button(time.IsRunning ? "타이머 정지" : "타이머 재개"))
            {
                if (time.IsRunning) time.StopTimer(); else time.StartTimer();
                Log(time.IsRunning ? "타이머 재개" : "타이머 정지");
            }
            if (GUILayout.Button("1초 남기기")) { time.SetTime(1f); Log("시간 1초 (시간초과 테스트)"); }
            GUILayout.EndHorizontal();
        }
        else GUILayout.Label("TimeSystem 없음");

        Header("게임 속도");
        GUILayout.BeginHorizontal();
        GUILayout.Label($"x{Time.timeScale:0.##}", GUILayout.Width(50f));
        foreach (float s in new[] { 0.25f, 0.5f, 1f, 2f, 4f })
        {
            if (GUILayout.Button($"x{s}")) { Time.timeScale = s; Log($"게임 속도 x{s}"); }
        }
        GUILayout.EndHorizontal();

        Header("시야 / 전투");
        if (VisionSystem.Instance != null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"시야 보정 {VisionSystem.Instance.VisionRadiusDelta:+0;-0;0}", GUILayout.Width(110f));
            if (GUILayout.Button("-1")) ChangeVision(-1);
            if (GUILayout.Button("+1")) ChangeVision(1);
            if (GUILayout.Button("+10 (맵 밝히기)")) ChangeVision(10);
            if (GUILayout.Button("초기화")) ChangeVision(-VisionSystem.Instance.VisionRadiusDelta);
            GUILayout.EndHorizontal();
        }

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("맵의 모든 적 처치")) KillAllEnemies();
        bool newKill = GUILayout.Toggle(_clickKillMode, " 클릭한 칸의 몬스터 처치 모드");
        if (newKill != _clickKillMode)
        {
            _clickKillMode = newKill;
            Log(newKill ? "처치 모드 ON — 맵의 몬스터를 좌클릭하세요 (플레이어 조작 잠금)" : "처치 모드 OFF");
        }
        GUILayout.EndHorizontal();
    }

    private void JumpToDepth(int depth)
    {
        if (_floor == null) { Log("FloorTransitionController 없음"); return; }

        if (_floor.DebugJumpToDepth(depth))
            Log($"{Mathf.Clamp(depth, 1, _floor.FinalDepth)}층으로 이동");
        else
            Log("층 전환 중이라 이동할 수 없습니다.");
    }

    private void ChangeVision(int delta)
    {
        VisionSystem vision = VisionSystem.Instance;
        if (vision == null) return;

        vision.VisionRadiusDelta += delta;
        if (_player != null) vision.UpdateVision(_player.GridPosition);
        Log($"시야 보정 {vision.VisionRadiusDelta}");
    }

    private void KillAllEnemies()
    {
        int killed = 0;
        foreach (EnemyBase enemy in FindObjectsByType<EnemyBase>(FindObjectsSortMode.None))
        {
            if (enemy == null || enemy.IsDead) continue;
            enemy.TakeDamage(999999);
            killed++;
        }
        Log($"적 {killed}마리 처치");
    }

    private void KillMonsterAtMouse()
    {
        if (Camera.main == null || GridSystem.Instance == null || TurnManager.Instance == null)
        {
            Log("Camera/GridSystem/TurnManager 없음");
            return;
        }

        Vector3 world = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        Vector2Int cell = GridSystem.Instance.WorldToGrid(world);
        IGridEntity entity = TurnManager.Instance.GetEntityAt(cell);

        if (entity is IDamageable target && !ReferenceEquals(entity, _player))
        {
            target.TakeDamage(999999);
            Log($"{cell} 몬스터 처치 ({(entity as Object)?.name})");
        }
        else
        {
            Log($"{cell} 에 몬스터가 없습니다.");
        }
    }

    // ───────────────────────────── 상태이상 탭 ─────────────────────────────

    private void DrawStatusTab()
    {
        if (_player == null)
        {
            GUILayout.Label("플레이어를 찾을 수 없습니다.");
            return;
        }

        string[] names = System.Enum.GetNames(typeof(StatusType));
        Header("적용할 상태이상 선택");
        _statusIndex = GUILayout.SelectionGrid(Mathf.Clamp(_statusIndex, 0, names.Length - 1), names, 4);

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("지속 턴", GUILayout.Width(50f));
        _statusDurationText = IntField(_statusDurationText, 50f);
        GUILayout.Label("강도", GUILayout.Width(36f));
        _statusPowerText = IntField(_statusPowerText, 50f);
        if (GUILayout.Button("플레이어에게 적용"))
        {
            if (_status == null) _status = _player.gameObject.AddComponent<StatusController>();

            StatusType type = (StatusType)System.Enum.GetValues(typeof(StatusType)).GetValue(_statusIndex);
            int duration = Mathf.Max(1, ParseInt(_statusDurationText, 5));
            int power = Mathf.Max(1, ParseInt(_statusPowerText, 1));
            _status.ApplyStatus(new StatusRequest(_player, _player.GridPosition, type, duration, power));
            Log($"상태이상 {type} 적용 ({duration}턴, 강도 {power})");
            RefreshStatsUI();
        }
        GUILayout.EndHorizontal();
    }
}
