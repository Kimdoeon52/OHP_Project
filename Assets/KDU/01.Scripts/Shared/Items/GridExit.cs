using UnityEngine;


// 출구 셀
[RequireComponent(typeof(SpriteRenderer))]
public class GridExit : MonoBehaviour
{
    public Vector2Int GridPosition { get; private set; }

    [SerializeField] private string areaParamName = "Area";

    [Tooltip("최종 층 (출품 범위 15층). 이 층 출구는 승리 포탈")]
    [SerializeField] private int finalDepth = 15;

    [Tooltip("최종층 출구 전용 Area 값")]
    [SerializeField] private int finalAreaValue = 4;

    [Header("포탈 문")]
    [Tooltip("포탈 문(돌 아치)만 그린 자식 스프라이트. 문이 포함되지 않은 애니메이션(Volcano 등)에서만 켭니다.")]
    [SerializeField] private SpriteRenderer gateRenderer;

    [Tooltip("gateRenderer를 켤 Area 값 목록. 애니메이션에 문이 없는 구역만 넣습니다. (3 = Volcano)")]
    [SerializeField] private int[] gateAreas = { 3 };

    [Header("앞뒤 정렬")]
    [Tooltip("켜면 플레이어가 포탈보다 위쪽 칸에 있을 때 포탈이 플레이어를 가리고, 같은 줄이거나 아래쪽이면 플레이어가 포탈 앞에 그려집니다.")]
    [SerializeField] private bool sortAgainstPlayer = true;

    private SpriteRenderer _renderer;
    private bool _showGate;
    private GridPlayer _player;
    private bool _triggered;
    private bool _revealed;   // 지도 스크롤로 강제 공개 — 탐험 여부와 무관하게 계속 표시.

    // 기본 정렬 순서(프리팹 값). 플레이어가 앞에 있을 때는 이 값을 그대로 쓴다.
    private int _baseOrder;
    private int _gateBaseOrder;
    private SpriteRenderer _playerRenderer;
    private bool _drawnInFrontOfPlayer;

    private void Awake()
    {
        _renderer = GetComponent<SpriteRenderer>();
        if (_renderer != null)
            _baseOrder = _renderer.sortingOrder;
        if (gateRenderer != null)
            _gateBaseOrder = gateRenderer.sortingOrder;
    }

    private void OnEnable()
    {
        GameEvents.OnVisionUpdated += OnVisionUpdated;
    }

    private void OnDisable()
    {
        GameEvents.OnVisionUpdated -= OnVisionUpdated;
    }

    private void Start()
    {
        GridPosition = GridSystem.Instance.WorldToGrid(transform.position);
        transform.position = GridSystem.Instance.GridToWorld(GridPosition);
        _player = FindFirstObjectByType<GridPlayer>();

        ApplyAreaAnimation();
        if (gateRenderer != null)
            gateRenderer.enabled = _showGate && _renderer != null && _renderer.enabled;
        UpdateVisibility();
    }

    private void ApplyAreaAnimation()
    {
        if (MapGenerator.Instance == null || string.IsNullOrEmpty(areaParamName))
            return;

        var animator = GetComponentInChildren<Animator>();

        if (animator == null)
            return;

        // 최종층은 다음 영역이 없으므로 전용 Area 값으로 분기.
        int area = MapGenerator.Instance.CurrentDepth >= finalDepth
            ? finalAreaValue
            : MapGenerator.AreaFromDepth(MapGenerator.Instance.CurrentDepth + 1);

        animator.SetInteger(areaParamName, area);
        _showGate = gateRenderer != null && gateAreas != null && System.Array.IndexOf(gateAreas, area) >= 0;
    }

    private void Update()
    {
        UpdateSortingAgainstPlayer();

        if (_triggered || _player == null || _player.IsDead)
            return;

        if (_player.GridPosition == GridPosition)
        {
            _triggered = true;
            GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.PortalEnter);
            GameEvents.OnLevelComplete?.Invoke();
            TimeSystem.Instance.StopTimer();
        }
    }

    /// <summary>
    /// 플레이어가 포탈보다 위쪽 줄(GridPosition.y가 더 큼)에 서 있으면 포탈(문+이펙트)을 플레이어보다 앞에 그려
    /// 아치 뒤에 선 것처럼 가리고, 같은 줄이거나 아래쪽이면 원래 순서로 되돌려 플레이어가 앞에 보이게 한다.
    /// 사망 연출 중에는 플레이어를 암전 위로 올리므로 건드리지 않고 원래 순서로 둔다.
    /// </summary>
    private void UpdateSortingAgainstPlayer()
    {
        if (!sortAgainstPlayer || _renderer == null)
            return;

        if (_player == null)
            _player = FindFirstObjectByType<GridPlayer>();

        if (_player != null && _playerRenderer == null)
            _playerRenderer = _player.GetComponent<SpriteRenderer>();

        bool playerBehind = _player != null && _playerRenderer != null && !_player.IsDead
                            && _player.GridPosition.y > GridPosition.y;

        if (!playerBehind)
        {
            if (_drawnInFrontOfPlayer)
            {
                _renderer.sortingOrder = _baseOrder;
                if (gateRenderer != null)
                    gateRenderer.sortingOrder = _gateBaseOrder;
                _drawnInFrontOfPlayer = false;
            }

            return;
        }

        // 문은 플레이어 바로 앞, 포탈 이펙트는 문보다 한 칸 더 앞(기존 문 < 이펙트 순서 유지).
        int playerOrder = _playerRenderer.sortingOrder;
        int gateOrder = Mathf.Max(_gateBaseOrder, playerOrder + 1);
        int fxOrder = Mathf.Max(_baseOrder, gateOrder + 1);

        if (gateRenderer != null)
            gateRenderer.sortingOrder = gateOrder;
        _renderer.sortingOrder = fxOrder;
        _drawnInFrontOfPlayer = true;
    }

    private void OnVisionUpdated(System.Collections.Generic.IReadOnlyCollection<Vector2Int> visible, System.Collections.Generic.IReadOnlyCollection<Vector2Int> explored)
    {
        UpdateVisibility();
    }

    /// <summary>지도 스크롤 등으로 출구 위치만 강제 공개 — 탐험 게이팅을 무시하고 계속 표시.</summary>
    public void Reveal()
    {
        _revealed = true;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (_renderer == null || VisionSystem.Instance == null)
            return;

        // 한 번이라도 봤거나(탐험) 지도 스크롤로 공개됐으면 계속 보임.
        _renderer.enabled = _revealed || VisionSystem.Instance.IsExplored(GridPosition);

        // 포탈 문도 본체와 같은 시야 규칙을 따른다. 문이 없는 애니메이션 구역에서만 켠다.
        if (gateRenderer != null)
            gateRenderer.enabled = _renderer.enabled && _showGate;
    }
}
