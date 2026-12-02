using UnityEngine;
using Cysharp.Threading.Tasks;
using System.Collections.Generic;
using DG.Tweening;

/// <summary>
/// 하데스 운석(용암)이 떨어진 자리에 일정 시간 남는 용암 장판.
/// 장판 칸은 HazardTerrainEffect에서 hazard 칸으로 취급된다 → 밟으면 hazard와 똑같이
/// 이동 비용 2배 + 둔화(Slow)가 걸리고, 독 대신 화상(Burn) 지속 데미지가 들어간다.
/// 장판 위에 가만히 서 있어도 tickInterval마다 같은 효과를 다시 걸어 유지시킨다.
/// LastBossHead가 낙하 직후 Init()을 호출해 가동한다. (Lava.prefab에 없으면 런타임에 AddComponent)
/// </summary>
public class Lava : MonoBehaviour
{
    // 현재 살아 있는 장판들이 덮고 있는 칸 (칸별 참조 카운트).
    private static readonly Dictionary<Vector2Int, int> s_activeCells = new Dictionary<Vector2Int, int>();
    public static int ActiveCount { get; private set; }
    public static bool IsLavaCell(Vector2Int cell) => s_activeCells.ContainsKey(cell);

    // 장판 효과 수치 (LastBossHead가 Init으로 넘긴 값. 모든 장판 공통)
    private static int s_slowSeconds = 2;
    private static int s_burnSeconds = 2;
    private static int s_burnPower = 3;

    /// <summary>
    /// 용암 칸에 들어왔거나 서 있을 때 거는 효과. HazardTerrainEffect.ApplyOnEnter에서 호출된다.
    /// (이동 비용 2배는 HazardTerrainEffect.ModifyMoveCost가 hazard 칸과 동일하게 처리)
    /// </summary>
    public static void ApplyLavaStatus(IGridEntity entity, Vector2Int cell, bool halveDamage, bool ignoreSlow)
    {
        if (!ignoreSlow && s_slowSeconds > 0)
            TrapEffectUtility.RequestStatus(entity, cell, StatusType.Slow, s_slowSeconds, 1);

        if (s_burnSeconds > 0)
        {
            int power = halveDamage ? Mathf.Max(1, s_burnPower / 2) : s_burnPower;
            TrapEffectUtility.RequestStatus(entity, cell, StatusType.Burn, s_burnSeconds, power);
        }
    }

    private List<Vector2Int> affectedCells = new List<Vector2Int>();
    private float duration = 7f;
    private float tickInterval = 0.5f;
    private bool registered;
    private bool forceEnd;

    [SerializeField] private float fadeOutDuration = 1.0f; // LavaFin(꺼짐) 애니메이션 재생 대기 시간

    [Header("장판 표시")]
    [Tooltip("장판 그리기 순서. 바닥/위험지형/벽(0~2) 위, 플레이어(8)·안개(10)·경고타일(20) 아래")]
    [SerializeField] private int poolSortingOrder = 3;
    [Tooltip("장판 그림이 판정 칸을 채우는 비율. 스프라이트 테두리 여백 때문에 작아 보이면 1보다 크게")]
    [SerializeField] private float visualFill = 1f;

    /// <param name="cells">장판이 덮는 칸</param>
    /// <param name="dur">장판 유지 시간(초)</param>
    /// <param name="interval">가만히 서 있을 때 효과를 다시 거는 간격(초)</param>
    /// <param name="slowSec">둔화 시간(초)</param>
    /// <param name="burnSec">화상 시간(초)</param>
    /// <param name="burnPower">화상 틱(1초)당 데미지</param>
    public void Init(List<Vector2Int> cells, float dur, float interval, int slowSec, int burnSec, int burnPower)
    {
        affectedCells = new List<Vector2Int>(cells);
        duration = dur;
        tickInterval = Mathf.Max(0.05f, interval);
        s_slowSeconds = slowSec;
        s_burnSeconds = burnSec;
        s_burnPower = burnPower;

        FitVisualToGrid();
        RegisterCells();
        GameEvents.OnBossDefeated += HandleBossDefeated;
        LavaRoutineAsync().Forget();
    }

    // 보스 처치 후에는 남은 장판이 플레이어를 괴롭히지 않도록 즉시 꺼짐 단계로 넘어간다.
    private void HandleBossDefeated()
    {
        forceEnd = true;
    }

    private async UniTaskVoid LavaRoutineAsync()
    {
        var token = this.GetCancellationTokenOnDestroy();
        float elapsed = 0f;
        float tickTimer = 0f; // 0이면 생성 직후 바로 1회 판정 (장판이 생길 때 이미 위에 서 있던 경우)
        GridPlayer player = FindFirstObjectByType<GridPlayer>();

        while (elapsed < duration && !forceEnd)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, token);
            if (forceEnd) break;

            // 타이머 정지 중에는 장판 시간과 틱도 멈춘다.
            // 15층은 시간이 무한이라 타이머(IsRunning)가 항상 꺼져 있으므로, 무한 상태는 진행 중으로 본다.
            if (TimeSystem.Instance != null && !TimeSystem.Instance.IsRunning && !TimeSystem.Instance.IsInfinite)
                continue;

            elapsed += Time.deltaTime;
            tickTimer -= Time.deltaTime;
            if (tickTimer > 0f) continue;
            tickTimer = tickInterval;

            if (player == null) player = FindFirstObjectByType<GridPlayer>();
            if (player == null || player.IsDead) continue;
            if (!affectedCells.Contains(player.GridPosition)) continue;

            // 가만히 서 있는 경우: hazard 진입과 같은 효과를 다시 걸어 둔화/화상이 끊기지 않게 유지
            HazardTerrainEffect.ApplyOnEnter(player, player.GridPosition);
        }

        // 장판 효과 종료 → 꺼지는 애니메이션 동안은 hazard 판정 없음
        UnregisterCells();

        var anim = GetComponent<Animator>();
        if (anim != null)
        {
            anim.SetTrigger("LavaFin");
            int fadeOutMs = Mathf.RoundToInt(fadeOutDuration * 1000);
            if (fadeOutMs > 0)
                await UniTask.Delay(fadeOutMs, cancellationToken: token);
        }

        Destroy(gameObject);
    }

    // 장판 그림을 실제 판정 칸(그리드) 영역에 정확히 맞춘다: 그림 중앙 = 칸 영역 중앙, 크기 = 칸 영역 크기.
    // 그리기 순서도 플레이어 아래로 내려서 플레이어를 가리지 않게 한다.
    private void FitVisualToGrid()
    {
        // 낙하 연출 중 걸려 있던 크기/이동 트윈 정리 (아래에서 직접 크기를 정함)
        transform.DOKill();

        var sr = GetComponent<SpriteRenderer>();
        if (sr != null) sr.sortingOrder = poolSortingOrder;

        if (GridSystem.Instance == null || affectedCells.Count == 0) return;

        Vector2Int min = affectedCells[0], max = affectedCells[0];
        foreach (var c in affectedCells)
        {
            min = Vector2Int.Min(min, c);
            max = Vector2Int.Max(max, c);
        }

        // GridToWorld는 칸 중앙을 반환하므로 양 끝 칸 중앙의 평균이 영역 중앙
        Vector3 worldMin = GridSystem.Instance.GridToWorld(min);
        Vector3 worldMax = GridSystem.Instance.GridToWorld(max);
        Vector3 center = (worldMin + worldMax) * 0.5f;
        transform.position = new Vector3(center.x, center.y, transform.position.z);

        if (sr == null || sr.sprite == null) return;

        // 칸 한 변의 월드 길이 (보통 1)
        float cellSize = Mathf.Abs(GridSystem.Instance.GridToWorld(min + Vector2Int.right).x - worldMin.x);
        if (cellSize <= 0f) cellSize = 1f;

        Vector2 areaSize = new Vector2((max.x - min.x + 1) * cellSize, (max.y - min.y + 1) * cellSize) * visualFill;
        Bounds spriteBounds = sr.sprite.bounds; // 스케일 1 기준, 피벗을 원점으로 한 그림 영역
        Vector2 spriteSize = spriteBounds.size;
        if (spriteSize.x <= 0f || spriteSize.y <= 0f) return;

        Vector3 scale = new Vector3(areaSize.x / spriteSize.x, areaSize.y / spriteSize.y, 1f);
        transform.localScale = scale;

        // 용암 스프라이트의 피벗이 그림 중앙이 아니므로(0.53, 0.32) 피벗→그림 중앙 차이만큼 되돌려
        // 그림의 '중앙'이 판정 영역 중앙에 오게 한다.
        Vector3 pivotToCenter = Vector3.Scale(spriteBounds.center, scale);
        transform.position = new Vector3(center.x - pivotToCenter.x, center.y - pivotToCenter.y, transform.position.z);
    }

    private void RegisterCells()
    {
        if (registered) return;
        registered = true;
        ActiveCount++;
        foreach (var c in affectedCells)
            s_activeCells[c] = s_activeCells.TryGetValue(c, out int n) ? n + 1 : 1;
    }

    private void UnregisterCells()
    {
        if (!registered) return;
        registered = false;
        ActiveCount = Mathf.Max(0, ActiveCount - 1);
        foreach (var c in affectedCells)
        {
            if (!s_activeCells.TryGetValue(c, out int n)) continue;
            if (n <= 1) s_activeCells.Remove(c);
            else s_activeCells[c] = n - 1;
        }
    }

    private void OnDestroy()
    {
        GameEvents.OnBossDefeated -= HandleBossDefeated;
        UnregisterCells();
    }
}
