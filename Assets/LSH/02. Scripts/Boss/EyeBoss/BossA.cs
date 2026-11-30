using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;

/*
 * BossA — HP 기반 보스 (눈알 보스). 본체 행동만 담당.
 * BossBase를 상속하며, BossBase의 패턴 메서드를 오버라이드하여 동작을 구성.
 * 
 * 행동 사이클:
 *   1) AttackFloor 위에서 3보 배회 (Wander)
 *   2) BossPatternPer()로 Pattern1 또는 Pattern2 결정
 *   3) 패턴 실행 후 patternDelay 대기 및 반복
 * 
 * 패턴 종류:
 *   - Pattern 1 (점프 찍기): 플레이어 위치로 점프(DOJump)하여 3x3 범위 공격, 3초 쿨타임 후 한번 더 반복.
 *   - Pattern 2 (십자 레이저): 플레이어가 있는 라인을 향해 가로/세로 4방향 레이저 발사.
 */
public class BossA : BossBase, IGridEntity, IMultiCellGridEntity, IDamageable
{
    [Header("배회 설정")]
    [SerializeField] private float wanderMoveDuration = 0.25f; // DOTween 이동 한 칸 소요 시간(초)
    [SerializeField] private int wanderStepIntervalMs = 500;   // 배회 한 칸 이동 간격
    [SerializeField] private int wanderStepsBeforePattern = 3; // 패턴 실행 전 배회(걷기) 횟수

    [Header("공격 예고/이펙트")]
    [SerializeField] private GameObject shockwavePrefab;       // 점프 공격 시 소환할 충격파 효과
    [SerializeField] private float shockwaveLifetimeSec = 1f;

    [Header("카메라 흔들림 설정 (점프 공격)")]
    [SerializeField] private float shakeDuration = 0.4f;       // 흔들림 지속 시간 (초)
    [SerializeField] private float shakeStrength = 0.5f;       // 흔들림 세기

    [Header("레이저 설정 (Pattern 2)")]
    [SerializeField] private GameObject laserPrefab;
    [SerializeField] private int laserTelegraphMs = 800; // 레이저 발사 전 예고 시간 (ms)
    [SerializeField] private int laserActiveMs = 400;
    [SerializeField] private int laserDamage = 1;
    [SerializeField] private float laserVisualThickness = 3.5f; // 레이저 이미지의 시각적 두께 (히트 판정은 2칸 고정)

    [Header("레이저 사운드")]
    [Tooltip("레이저가 실제로 생성되는 순간 재생할 효과음입니다. 준비음과 발사음을 분리해 앞 소리에 묻히는 문제를 줄입니다.")]
    [SerializeField] private AudioEventId laserFireSfxEventId = AudioEventId.BossA_LaserFire;

    [SerializeField] private Vector2Int bossSize = new Vector2Int(2, 2); // 보스가 차지하는 크기 (2,2)

    // ─── 내부 상태 ───────────────────────────────────────────────────
    private Vector2Int gridPos;
    // BossA가 OnEnable 시점에 여러 번 등록되는 것을 막기 위한 상태값이다.
    private bool isRegisteredToTurnManager;

    #region 플레이어 이동공격 대상 등록 프록시
    public override Vector2Int BossSize => bossSize;
    public override Vector2Int GridPosition => gridPos;
    // GridToWorld가 이미 셀 중앙(+0.5)을 반환하므로, 2x2 중심까지는 (size-1)*0.5만 더한다. (BossB와 동일)
    private Vector3 BossPivotOffset => new Vector3((bossSize.x - 1) * 0.5f, (bossSize.y - 1) * 0.5f, 0f);
    public int CurrentHp => currentHp;
    public int MaxHp => maxHp;
    public bool IsDead => currentHp <= 0;

    public IEnumerable<Vector2Int> OccupiedCells
    {
        get
        {
            if (IsDead)
                yield break;

            for (int x = 0; x < bossSize.x; x++)
            for (int y = 0; y < bossSize.y; y++)
                yield return gridPos + new Vector2Int(x, y);
        }
    }

    public void TakeDamage(int amount)
    {
        BossTakeDamage(amount);
    }

    public virtual void Heal(int amount)
    {
        if (amount <= 0 || IsDead) return;
        currentHp = Mathf.Min(maxHp, currentHp + amount);
    }

    public void OnTurnUpdate()
    {
    }

    private void RegisterBossGridTarget()
    {
        // 이미 등록된 보스를 다시 등록하면 TurnManager의 엔티티 목록에 중복으로 들어갈 수 있으므로 막는다.
        if (isRegisteredToTurnManager)
            return;

        if (TurnManager.Instance == null)
        {
            Debug.LogWarning("BossA: TurnManager가 아직 준비되지 않아 다음 프레임에 다시 등록을 시도합니다.");
            return;
        }
        TurnManager.Instance.Register(this);
        isRegisteredToTurnManager = true;
    }

    private void UnregisterBossGridTarget()
    {
        // 씬 종료나 비활성화 중에는 TurnManager가 먼저 사라질 수 있으므로 null을 확인한다.
        if (isRegisteredToTurnManager && TurnManager.Instance != null)
        TurnManager.Instance?.Unregister(this);

        isRegisteredToTurnManager = false;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        UnregisterBossGridTarget();
    }
    #endregion

    //==============================================================================================
    // 1. 초기화 및 지형/범위 판정 헬퍼
    //==============================================================================================
    protected override void OnEnable()
    {
        base.OnEnable(); // patternDelay 변환, 보스전 120초 타이머 시작 및 WaitBossCoolTime 구동
        currentHp = maxHp;
        CacheMapBounds();

        if (GridSystem.Instance != null)
        {
            gridPos = GridSystem.Instance.WorldToGrid(transform.position - BossPivotOffset);
            transform.position = GridSystem.Instance.GridToWorld(gridPos) + BossPivotOffset; // 격자 중앙으로 스냅
        }

        RegisterBossGridTarget();
        RegisterBossGridTargetNextFrameAsync().Forget();

        // BossAction 가중치 설정 (Pattern1: 50% / Pattern2: 50%)
        actionCases.Clear();
        AddActionCase(BossAction.Pattern1, 50);
        AddActionCase(BossAction.Pattern2, 50);
    }



    // Unity 실행 순서상 BossA.OnEnable이 TurnManager.Awake보다 먼저 실행될 수 있어 한 프레임 뒤에 등록을 보장한다.
    private async UniTaskVoid RegisterBossGridTargetNextFrameAsync()
    {
        await UniTask.Yield();

        // 한 프레임을 기다리는 동안 보스가 비활성화되거나 제거될 수 있으므로 등록 전에 상태를 다시 확인한다.
        if (!isActiveAndEnabled || IsDead)
            return;

        RegisterBossGridTarget();
    }   



    //==============================================================================================
    // 2. 메인 행동 루프 제어 (BossBase 오버라이드)
    //==============================================================================================
    protected override async UniTask Phase1BossPattern()
    {
        isBossAttacking = true;
        if (!hasMapBounds) CacheMapBounds();

        // 설정된 횟수만큼 배회 후 패턴 발사
        await WanderStepsAsync(wanderStepsBeforePattern);

        if (cancelToken.IsCancellationRequested || isDying)
        {
            isBossAttacking = false;
            return;
        }

        BossAction bossAction = BossPatternPer();
        await UniTask.Delay(patternDelay, cancellationToken: cancelToken.Token);
        RequestBossPatternSfx(bossAction);

        switch (bossAction)
        {
            case BossAction.Pattern1:
                Phase1Pattern1().Forget();
                break;
            case BossAction.Pattern2:
                Phase1Pattern2().Forget();
                break;
            default:
                Phase1Pattern1().Forget();
                break;
        }
    }

    protected override async UniTask Phase2BossPattern()
    {
        isBossAttacking = true;
        if (!hasMapBounds) CacheMapBounds();

        // 설정된 횟수만큼 배회 후 패턴 발사
        await WanderStepsAsync(wanderStepsBeforePattern);

        if (cancelToken.IsCancellationRequested || isDying)
        {
            isBossAttacking = false;
            return;
        }

        BossAction bossAction = BossPatternPer();
        await UniTask.Delay(patternDelay, cancellationToken: cancelToken.Token);
        RequestBossPatternSfx(bossAction);

        switch (bossAction)
        {
            case BossAction.Pattern1:
                Phase2Pattern1().Forget();
                break;
            case BossAction.Pattern2:
                Phase2Pattern2().Forget();
                break;
            default:
                Phase2Pattern1().Forget();
                break;
        }
    }

    protected override void RequestBossPatternSfx(BossAction bossAction)
    {
        AudioEventId eventId = bossAction switch
        {
            BossAction.Pattern1 => AudioEventId.None,
            // 레이저 발사음은 ExecuteCrossLaserPattern에서 실제 발사 순간에 따로 재생한다.
            // 여기서 같은 빔 사운드를 미리 재생하면 회전/착지음과 겹쳐 발사 타이밍이 묻힌다.
            BossAction.Pattern2 => AudioEventId.None,
            BossAction.Pattern3 => AudioEventId.BossA_Pattern3,
            _ => AudioEventId.None
        };

        if (eventId != AudioEventId.None)
        {
            GameEvents.OnAudioEventRequested?.Invoke(eventId);
        }
    }

    //==============================================================================================
    // 3. 배회 및 이동 지원 헬퍼
    //==============================================================================================
    private async UniTask WanderStepsAsync(int steps)
    {
        var dirs = new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        for (int i = 0; i < steps; i++)
        {
            if (cancelToken.IsCancellationRequested || isDying) break;

            ShuffleDirs(dirs);
            bool moved = false;
            foreach (var d in dirs)
            {
                var next = gridPos + d;
                // 플레이어가 서 있는 칸으로는 걸어 들어가지 않는다 (보스 판정 안에 플레이어가 갇히는 문제 방지)
                if (IsAreaInAttackFloor(next, bossSize) && !FootprintContainsPlayer(next))
                {
                    // 판정 좌표를 먼저 목적지로 옮긴 뒤 이동 연출 — 트윈 도중 그림/판정이 어긋나지 않게
                    gridPos = next;
                    var targetWorld = GridSystem.Instance.GridToWorld(next) + BossPivotOffset;
                    await transform.DOMove(targetWorld, wanderMoveDuration)
                        .SetEase(Ease.InOutSine)
                        .AsyncWaitForCompletion();
                    moved = true;
                    break;
                }
            }
            if (!moved) break;

            await UniTask.Delay(wanderStepIntervalMs, cancellationToken: cancelToken.Token);
        }
    }

    private bool FootprintContainsPlayer(Vector2Int bottomLeft)
    {
        if (player == null || player.IsDead) return false;
        return IsBossOccupying(player.GridPosition, bottomLeft);
    }

    private static void ShuffleDirs(Vector2Int[] arr)
    {
        for (int i = arr.Length - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (arr[i], arr[j]) = (arr[j], arr[i]);
        }
    }

    private Vector2Int FindValidFootprintNear(Vector2Int target)
    {
        Vector2Int centerTarget = target - new Vector2Int(bossSize.x / 2, bossSize.y / 2);
        if (IsAreaInAttackFloor(centerTarget, bossSize)) return centerTarget;

        var offsets = new[]
        {
            new Vector2Int(0, 0),
            new Vector2Int(-1, 0),
            new Vector2Int(0, -1),
            new Vector2Int(-1, -1),
            new Vector2Int(1, 0),
            new Vector2Int(0, 1),
            new Vector2Int(1, 1),
        };
        foreach (var offset in offsets)
        {
            Vector2Int candidate = target + offset;
            if (IsAreaInAttackFloor(candidate, bossSize))
                return candidate;
        }
        return gridPos;
    }

    //==============================================================================================
    // 4. 패턴 1: 점프 및 3x3 범위 격자 공격
    //==============================================================================================
    protected override async UniTask Phase1Pattern1()
    {
        await ExecuteJumpAttackPattern();
        isBossAttacking = false;
    }

    protected override async UniTask Phase2Pattern1()
    {
        await ExecuteJumpAttackPattern();
        isBossAttacking = false;
    }

    private async UniTask ExecuteJumpAttackPattern()
    {
        for (int i = 0; i < 2; i++)
        {
            if (cancelToken.IsCancellationRequested || isDying) break;
            if (player == null || player.IsDead) break;

            Vector2Int playerCell = player.GridPosition;
            Vector2Int landingGridPos = FindValidFootprintNear(playerCell);

            // 1) 4x4 범위 공격 경고 표시 (착지할 보스 2x2 + 둘레 1칸)
            //    2x2 보스는 3x3(홀수) 범위의 정중앙에 설 수 없어 반 칸 어긋나 보였다.
            //    범위를 보스 발판 기준 짝수 크기로 잡아 경고 범위 중심 = 착지한 보스 중심이 되게 한다.
            //    착지 발판이 플레이어 칸을 포함하므로 플레이어는 항상 이 범위 안에 있다.
            var attackCells = new List<Vector2Int>();
            for (int x = -1; x <= bossSize.x; x++)
            {
                for (int y = -1; y <= bossSize.y; y++)
                {
                    Vector2Int c = landingGridPos + new Vector2Int(x, y);
                    if (GridSystem.Instance.IsInBounds(c))
                        attackCells.Add(c);
                }
            }

            ShowWarning(attackCells);
            try
            {
                // 경고 표시 후 2.4초 대기 (총 3초 뒤에 착지 및 데미지가 들어가도록 조정: 경고 2.4초 + 점프 0.6초 = 3.0초)
                if (bossAnimation != null) bossAnimation.SetTrigger("Jump");
                // 점프 찍기는 회전 준비음과 착지 충격음을 분리해서 재생한다.
                GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.BossA_Spin);
                await UniTask.Delay(2400, cancellationToken: cancelToken.Token);

                if (cancelToken.IsCancellationRequested || isDying) break;

                // 2) 점프 이동
                var targetWorld = GridSystem.Instance.GridToWorld(landingGridPos) + BossPivotOffset;
                
                // 공중에 있는 동안은 판정 없음 (출발 칸에 남은 판정에 막히거나 맞는 문제 방지).
                // 착지 지점은 플레이어 칸을 포함할 수 있으므로 미리 점유하지 않고, 착지 순간 gridPos를 확정한다.
                UnregisterBossGridTarget();
                try
                {
                    await transform.DOJump(targetWorld, jumpPower: 2f, numJumps: 1, duration: 0.6f)
                        .SetEase(Ease.OutQuad)
                        .AsyncWaitForCompletion();
                }
                finally
                {
                    gridPos = landingGridPos;
                    // 체공 중 비활성화/사망했으면 재등록하지 않는다 (OnDisable이 이미 해제함)
                    if (isActiveAndEnabled && !IsDead)
                        RegisterBossGridTarget();
                }
                GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.BossA_LandImpact);

                // 카메라 흔들림 트리거
                if (CameraFollow.Instance != null)
                {
                    CameraFollow.Instance.Shake(shakeDuration, shakeStrength);
                }

                // 3) 충격파 및 데미지 판정
                if (shockwavePrefab != null)
                {
                    var go = Instantiate(shockwavePrefab, transform.position, Quaternion.identity);
                    if (shockwaveLifetimeSec > 0f) Destroy(go, shockwaveLifetimeSec);
                }

                bool playerHit = false;
                if (player != null && !player.IsDead)
                {
                    foreach (var c in attackCells)
                    {
                        if (player.GridPosition == c)
                        {
                            playerHit = true;
                            break;
                        }
                    }
                }

                if (playerHit)
                {
                    TryDamagePlayer(20);
                    Vector2Int? knockbackTarget = FindKnockbackTarget(player.GridPosition, attackCells, landingGridPos);
                    if (knockbackTarget.HasValue)
                    {
                        player.Movement.Knockback(knockbackTarget.Value);
                        Debug.Log($"<color=orange>[보스 점프 공격]</color> 플레이어를 {knockbackTarget.Value}로 밀쳐냈습니다.");
                    }
                    else
                    {
                        Debug.LogWarning("[보스 점프 공격] 플레이어를 밀쳐낼 빈 공간이 없습니다.");
                    }
                }
            }
            finally
            {
                ClearWarning(attackCells);
            }

            // 4) 대기 시간 처리
            if (i == 0)
            {
                bossAnimation.SetTrigger("JumpFin");
                // 첫 번째 점프 후에는 3초 쿨타임 대기
                await UniTask.Delay(3000, cancellationToken: cancelToken.Token);
            }
            else
            {
                bossAnimation.SetTrigger("JumpFin");
                // 두 번째 점프 후에는 충격파 나오고 1초 뒤 다시 걷기
                await UniTask.Delay(1000, cancellationToken: cancelToken.Token);
            }
        }
    }

    //==============================================================================================
    // 5. 패턴 2: 플레이어 방향 십자 레이저 발사
    //==============================================================================================
    protected override async UniTask Phase1Pattern2()
    {
        if (bossAnimation != null) bossAnimation.SetTrigger("Attack");
        await ExecuteCrossLaserPattern();
        isBossAttacking = false;
    }

    protected override async UniTask Phase2Pattern2()
    {
        if (bossAnimation != null) bossAnimation.SetTrigger("Attack");
        await ExecuteCrossLaserPattern();
        isBossAttacking = false;
    }

    private async UniTask ExecuteCrossLaserPattern()
    {
        if (player == null || player.IsDead) return;

        var attackCells = GetCrossCells();
        ShowWarning(attackCells);
        List<GameObject> lasers = new List<GameObject>();

        try
        {
            await UniTask.Delay(laserTelegraphMs, cancellationToken: cancelToken.Token);

            if (laserPrefab != null && hasMapBounds)
            {
                // 준비음과 별개로 실제 레이저가 화면에 나오는 순간 발사음을 재생한다.
                // AudioManager는 SFX 풀의 빈 AudioSource를 사용하므로 기존 준비음을 강제로 끊지 않는다.
                RequestLaserFireSfx();

                // 세로 레이저 (두께 2칸, 시각적 두께 laserVisualThickness)
                Vector3 vStart = GridSystem.Instance.GridToWorld(new Vector2Int(gridPos.x, mapBounds.yMin));
                Vector3 vEnd = GridSystem.Instance.GridToWorld(new Vector2Int(gridPos.x + 1, mapBounds.yMax - 1));
                Vector3 vCenter = (vStart + vEnd) * 0.5f;
                GameObject vLaser = Instantiate(laserPrefab, vCenter, Quaternion.Euler(0, 0, 90));
                float vLength = Vector3.Distance(vStart, vEnd);
                vLaser.transform.localScale = new Vector3(vLength, laserVisualThickness, 1f);
                lasers.Add(vLaser);

                // 가로 레이저 (두께 2칸, 시각적 두께 laserVisualThickness)
                Vector3 hStart = GridSystem.Instance.GridToWorld(new Vector2Int(mapBounds.xMin, gridPos.y));
                Vector3 hEnd = GridSystem.Instance.GridToWorld(new Vector2Int(mapBounds.xMax - 1, gridPos.y + 1));
                Vector3 hCenter = (hStart + hEnd) * 0.5f;
                GameObject hLaser = Instantiate(laserPrefab, hCenter, Quaternion.identity);
                float hLength = Vector3.Distance(hStart, hEnd);
                hLaser.transform.localScale = new Vector3(hLength, laserVisualThickness, 1f);
                lasers.Add(hLaser);
            }

            DamagePlayerIfInCells(attackCells, laserDamage);

            await UniTask.Delay(laserActiveMs, cancellationToken: cancelToken.Token);

            foreach (var l in lasers) if (l != null) Destroy(l);
            lasers.Clear();
        }
        finally
        {
            ClearWarning(attackCells);
            foreach (var l in lasers) if (l != null) Destroy(l);
            if (bossAnimation != null) bossAnimation.SetTrigger("Attack2Fin");
        }
    }

    private void RequestLaserFireSfx()
    {
        if (laserFireSfxEventId == AudioEventId.None)
            return;

        GameEvents.OnAudioEventRequested?.Invoke(laserFireSfxEventId);
    }

    private List<Vector2Int> GetCrossCells()
    {
        var cells = new List<Vector2Int>();
        if (!hasMapBounds) return cells;

        // 세로 두께 2줄
        for (int y = mapBounds.yMin; y < mapBounds.yMax; y++)
        {
            cells.Add(new Vector2Int(gridPos.x, y));
            cells.Add(new Vector2Int(gridPos.x + 1, y));
        }

        // 가로 두께 2줄
        for (int x = mapBounds.xMin; x < mapBounds.xMax; x++)
        {
            cells.Add(new Vector2Int(x, gridPos.y));
            cells.Add(new Vector2Int(x, gridPos.y + 1));
        }

        return cells;
    }

    // 공격 범위(attackCells) 밖의 빈 칸 중, 보스 중심에서 멀어지는 방향으로 가장 가까운 칸을 고른다.
    private Vector2Int? FindKnockbackTarget(Vector2Int playerPos, List<Vector2Int> attackCells, Vector2Int bossPos)
    {
        var attackArea = new HashSet<Vector2Int>(attackCells);
        List<Vector2Int> candidates = new List<Vector2Int>();
        int searchRadius = 4;
        for (int x = -searchRadius; x <= searchRadius; x++)
        {
            for (int y = -searchRadius; y <= searchRadius; y++)
            {
                Vector2Int candidate = playerPos + new Vector2Int(x, y);

                if (GridSystem.Instance == null) continue;
                if (!GridSystem.Instance.IsInBounds(candidate)) continue;
                if (!GridSystem.Instance.IsWalkable(candidate)) continue;
                if (GridSystem.Instance.IsCellOccupied(candidate)) continue;
                if (attackArea.Contains(candidate)) continue;
                if (IsBossOccupying(candidate, bossPos)) continue;

                candidates.Add(candidate);
            }
        }

        if (candidates.Count == 0) return null;

        // 공격 범위 중심 = 착지한 보스 중심. 보스에서 바깥쪽으로 밀어낸다.
        Vector2 bossCenter = (Vector2)bossPos + new Vector2((bossSize.x - 1) * 0.5f, (bossSize.y - 1) * 0.5f);
        Vector2 pushDir = (Vector2)playerPos - bossCenter;
        if (pushDir.sqrMagnitude < 0.01f)
            pushDir = Vector2.down;
        pushDir.Normalize();

        candidates.Sort((a, b) =>
        {
            float distA = Vector2Int.Distance(a, playerPos);
            float distB = Vector2Int.Distance(b, playerPos);

            Vector2 dirA = (Vector2)(a - playerPos);
            float dotA = dirA.sqrMagnitude > 0 ? Vector2.Dot(dirA.normalized, pushDir) : 0;

            Vector2 dirB = (Vector2)(b - playerPos);
            float dotB = dirB.sqrMagnitude > 0 ? Vector2.Dot(dirB.normalized, pushDir) : 0;

            float scoreA = distA - dotA * 1.5f;
            float scoreB = distB - dotB * 1.5f;

            return scoreA.CompareTo(scoreB);
        });
        return candidates[0];
    }

    private bool IsBossOccupying(Vector2Int cell, Vector2Int bossPos) //범위 2x2로 보스가 차지하는 영역 판정 (bossPos는 보스의 왼쪽 아래 기준)
    {
        return cell.x >= bossPos.x && cell.x < bossPos.x + bossSize.x &&
               cell.y >= bossPos.y && cell.y < bossPos.y + bossSize.y;
    }

    // ---------------------------- 사망 판정 ---------------------------------
    protected override async UniTask OnDeath()
    {
        bossAnimation.SetTrigger("Dead");
        
        // 2초 대기 후 파티클 생성
        await UniTask.Delay(2000);

        // 제작된 사망 파티클 스폰
        SpawnDeathParticle();

        // 파티클 생성 후 1초 더 대기하고 보스 제거
        await UniTask.Delay(1000);

        Destroy(gameObject);
        base.OnDeath().Forget();
    }
}
