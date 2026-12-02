using UnityEngine;
using Cysharp.Threading.Tasks;
using System.Collections.Generic;

/// <summary>
/// 하데스 운석(용암)이 떨어진 자리에 일정 시간 남는 용암 장판.
/// hazard처럼 장판 위에 있는 동안 둔화(Slow)를 걸고 주기적으로 데미지를 준다.
/// LastBossHead가 낙하 직후 Init()을 호출해 가동한다. (Lava.prefab에 없으면 런타임에 AddComponent)
/// </summary>
public class Lava : MonoBehaviour
{
    // 현재 살아 있는 장판들이 덮고 있는 칸 (칸별 참조 카운트). 보스가 낙하 위치를 고를 때 겹침을 피하는 데 사용.
    private static readonly Dictionary<Vector2Int, int> s_activeCells = new Dictionary<Vector2Int, int>();
    public static int ActiveCount { get; private set; }
    public static bool IsLavaCell(Vector2Int cell) => s_activeCells.ContainsKey(cell);

    private List<Vector2Int> affectedCells = new List<Vector2Int>();
    private int tickDamage = 3;
    private float duration = 7f;
    private float tickInterval = 0.5f;
    private float slowSeconds = 1.5f;
    private bool registered;

    [SerializeField] private float fadeOutDuration = 1.0f; // LavaFin(꺼짐) 애니메이션 재생 대기 시간

    /// <param name="cells">장판이 덮는 칸</param>
    /// <param name="dmgPerTick">장판 위에 있을 때 틱당 데미지 (보스 강화 배율 적용 전)</param>
    /// <param name="dur">장판 유지 시간(초)</param>
    /// <param name="interval">데미지/둔화 판정 간격(초)</param>
    /// <param name="slowSec">밟을 때마다 거는 둔화 시간(초). 벗어나도 이 시간만큼 둔화가 남는다.</param>
    public void Init(List<Vector2Int> cells, int dmgPerTick, float dur, float interval, float slowSec)
    {
        affectedCells = new List<Vector2Int>(cells);
        tickDamage = dmgPerTick;
        duration = dur;
        tickInterval = Mathf.Max(0.05f, interval);
        slowSeconds = slowSec;

        RegisterCells();
        GameEvents.OnBossDefeated += HandleBossDefeated;
        LavaRoutineAsync().Forget();
    }

    private bool forceEnd;

    // 보스 처치 후에는 남은 장판이 플레이어를 괴롭히지 않도록 즉시 꺼짐 단계로 넘어간다.
    private void HandleBossDefeated()
    {
        forceEnd = true;
    }

    private async UniTaskVoid LavaRoutineAsync()
    {
        var token = this.GetCancellationTokenOnDestroy();
        float elapsed = 0f;
        float tickTimer = 0f; // 0이면 생성 직후 바로 1회 판정 (낙하 직격과 별개로 장판 효과 시작)
        GridPlayer player = FindFirstObjectByType<GridPlayer>();

        while (elapsed < duration && !forceEnd)
        {
            await UniTask.Yield(PlayerLoopTiming.Update, token);
            if (forceEnd) break;

            // 일시정지(시간 정지) 중에는 장판 시간과 틱도 멈춘다.
            if (TimeSystem.Instance != null && !TimeSystem.Instance.IsRunning)
                continue;

            elapsed += Time.deltaTime;
            tickTimer -= Time.deltaTime;
            if (tickTimer > 0f) continue;
            tickTimer = tickInterval;

            if (player == null) player = FindFirstObjectByType<GridPlayer>();
            if (player == null || player.IsDead) continue;
            if (!affectedCells.Contains(player.GridPosition)) continue;

            ApplySlow(player);
            if (tickDamage > 0)
                player.TakeDamage(BossBase.ScaleBossDamage(tickDamage));
        }

        // 장판 효과 종료 → 꺼지는 애니메이션 동안은 판정 없음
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

    private void ApplySlow(GridPlayer player)
    {
        if (slowSeconds <= 0f) return;

        StatusController status = player.GetComponent<StatusController>();
        if (status == null) return;

        // 정화(Purified) 상태면 StatusController가 알아서 무시한다.
        status.ApplyStatus(new StatusRequest(null, player.GridPosition, StatusType.Slow, Mathf.CeilToInt(slowSeconds), 1));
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
