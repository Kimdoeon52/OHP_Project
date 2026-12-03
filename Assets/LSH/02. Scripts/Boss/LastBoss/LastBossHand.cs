using UnityEngine;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using System.Collections.Generic;

public class LastBossHand : BossBase, IMultiCellGridEntity, IDamageable
{
    public enum HandSide
    {
        Left,
        Right
    }

    public enum HandMode
    {
        OpenHand,
        Fist,
        Scratch
    }

    [Header("Hand Setup")]
    [SerializeField] private HandSide side;
    [SerializeField] private int roamStepDelayMs = 200;
    [SerializeField] private float roamMoveDuration = 0.12f;
    [SerializeField] private int minStepsBetweenAttacks = 4;
    [SerializeField] private int maxStepsBetweenAttacks = 7;
    [SerializeField] private float slamStayDuration = 2.0f;
    [SerializeField] private float sweepSpeed = 0.5f;
    [SerializeField] private float slamSpeed = 0.25f;
    [SerializeField] private float warningDuration = 1.5f;
    [SerializeField] private float fistWarningDuration = 1.0f;
    [SerializeField] private int knockbackDist = 3;
    [SerializeField] private bool onlyDamageableWhenSlammed = true;
    [SerializeField] private int startDelayMs = 2500; // 보스 소환 연출 대기 지연 시간 (초기화 대기)

    [Header("Damage Parameters")]
    [SerializeField] private int fistSlamDamage = 25;
    [SerializeField] private int sweepDamage = 15;
    [SerializeField] private int scratchDamage = 15;

    [Header("Visual Prefabs/Child Objects")]
    [SerializeField] private GameObject openHandVisual;
    [SerializeField] private GameObject fistVisual;
    [SerializeField] private GameObject scratchVisual;
    [SerializeField] private GameObject slamEffectPrefab;

    [Header("Slam Camera Shake Settings")]
    [SerializeField] private float slamShakeDuration = 0.3f;
    [SerializeField] private float slamShakeStrength = 0.4f;

    private HandHpBar handHpBar;
    public HandHpBar HandHpBar { get => handHpBar; set => handHpBar = value; }

    private LastBoss _ownerBoss;
    private Vector2Int _gridPos;
    private List<Vector2Int> _perimeterPath = new List<Vector2Int>();
    private int _currentPathIndex = 0;
    private bool _moveClockwise = true;
    private bool _isAttackable = false;
    private bool _isInitialized = false;
    private Vector2Int _lastRoamPos;
    private HandMode _lastVisualMode = (HandMode)(-1);
    private bool isRegisteredToTurnManager;

    private async UniTaskVoid RegisterBossGridTargetNextFrameAsync()
    {
        await UniTask.Yield();

        if (!isActiveAndEnabled || IsDead)
            return;

        RegisterBossGridTarget();
    }

    #region 플레이어 이동공격 대상 등록 프록시
    public override Vector2Int BossSize => bossSize;
    public override Vector2Int GridPosition => _gridPos;
    public int CurrentHp => currentHp;
    public int MaxHp => maxHp;
    public bool IsDead => currentHp <= 0;

    public IEnumerable<Vector2Int> OccupiedCells
    {
        get
        {
            if (IsDead)
                yield break;

            // 내려찍혀서 딜타임 상태가 아닐 때는 공격 대상에서 제외시킴
            if (onlyDamageableWhenSlammed && !_isAttackable)
                yield break;

            // 왼손은 우측 방향으로 확장, 오른손은 좌측 방향으로 2x2 피격 판정이 확장되도록 함
            int xSign = (side == HandSide.Left) ? 1 : -1;

            for (int x = 0; x < bossSize.x; x++)
            for (int y = 0; y < bossSize.y; y++)
                yield return _gridPos + new Vector2Int(x * xSign, y);
        }
    }

    private Vector3 BossPivotOffset => new Vector3((bossSize.x - 1) * 0.5f, (bossSize.y - 1) * 0.5f, 0f);

    private void RegisterBossGridTarget()
    {
        if (isRegisteredToTurnManager)
            return;

        if (TurnManager.Instance == null)
        {
            Debug.LogWarning($"하데스 손 ({side}): TurnManager가 아직 준비되지 않아 다음 프레임에 다시 등록을 시도합니다.");
            return;
        }

        TurnManager.Instance.Register(this);
        isRegisteredToTurnManager = true;
    }

    private void UnregisterBossGridTarget()
    {
        if (isRegisteredToTurnManager && TurnManager.Instance != null)
        {
            TurnManager.Instance?.Unregister(this);
        }
        isRegisteredToTurnManager = false;
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        UnregisterBossGridTarget();
    }
    #endregion

    [Header("Grid Target Proxy Settings")]
    [SerializeField] private Vector2Int bossSize = new Vector2Int(1, 1);

    public void InitHand(LastBoss owner, HandSide handSide, int maxHpValue, List<Vector2Int> path, int startIndex, bool clockwise)
    {
        _ownerBoss = owner;
        side = handSide;
        maxHp = maxHpValue;
        currentHp = maxHpValue;
        _perimeterPath = path;
        _currentPathIndex = startIndex;
        _moveClockwise = clockwise;

        if (handHpBar != null) handHpBar.Init(this);

        Debug.Log($"<color=green>[하데스 손 ({side})]</color> InitHand 호출됨. 경로 크기: {(path != null ? path.Count : 0)}, isActiveAndEnabled: {isActiveAndEnabled}");

        if (_perimeterPath != null && _perimeterPath.Count > 0)
        {
            _gridPos = _perimeterPath[_currentPathIndex];
            if (GridSystem.Instance != null)
            {
                transform.position = GridSystem.Instance.GridToWorld(_gridPos);
            }
        }

        InitVisuals();
        UpdateVisualForPosition(_gridPos);

        _isInitialized = true;

        if (isActiveAndEnabled)
        {
            Debug.Log($"<color=green>[하데스 손 ({side})]</color> InitHand에서 RoamAndAttackLoop 호출 시작.");
            RoamAndAttackLoop().Forget();
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();

        // 손이 있는 줄과 같거나 위(뒤)에 플레이어가 있으면 손이 가리고, 아래(앞)에 있으면 플레이어가 앞에 보이게 한다.
        PlayerDepthSorter.Ensure(this, () => _isInitialized ? GridPosition.y : (int?)null);

        Debug.Log($"<color=green>[하데스 손 ({side})]</color> OnEnable 호출됨. _isInitialized: {_isInitialized}");

        RegisterBossGridTarget();
        RegisterBossGridTargetNextFrameAsync().Forget();

        if (_isInitialized)
        {
            Debug.Log($"<color=green>[하데스 손 ({side})]</color> OnEnable에서 RoamAndAttackLoop 호출 시작.");
            RoamAndAttackLoop().Forget();
        }
    }

    protected override void Update()
    {
        // Overridden to bypass the BossBase's automatic real-time PhaseState.
        // Roaming and attack patterns are managed inside RoamAndAttackLoop.
    }

    public void OnTurnUpdate()
    {
        // Hands run independently on their own asynchronous timelines.
    }

    private void SetVisualActive(GameObject visual, bool active)
    {
        if (visual == null) return;

        if (visual == gameObject)
        {
            var sr = visual.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.enabled = active;
            }
        }
        else
        {
            visual.SetActive(active);
        }
    }

    private void InitVisuals()
    {
        openHandVisual = EnsureVisualInstance(openHandVisual, "OpenHandVisual");
        fistVisual = EnsureVisualInstance(fistVisual, "FistVisual");
        scratchVisual = EnsureVisualInstance(scratchVisual, "ScratchVisual");

        SetVisualActive(openHandVisual, false);
        SetVisualActive(fistVisual, false);
        SetVisualActive(scratchVisual, false);

        ApplyFlipXBySide(openHandVisual);
        ApplyFlipXBySide(fistVisual);
        ApplyFlipXBySide(scratchVisual);
    }

    private GameObject EnsureVisualInstance(GameObject visualPrefab, string name)
    {
        if (visualPrefab == null) return null;

        if (visualPrefab.transform.IsChildOf(transform))
        {
            return visualPrefab;
        }

        GameObject instance = Instantiate(visualPrefab, transform);
        instance.name = name;
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        return instance;
    }

    private async UniTaskVoid RoamAndAttackLoop()
    {
        Debug.Log($"<color=green>[하데스 손 ({side})]</color> RoamAndAttackLoop 진입 완료!");
        try
        {
            // 보스 소환 연출 및 컷씬을 위한 대기 지연 적용
            await UniTask.Delay(startDelayMs, cancellationToken: cancelToken.Token);

            while (!isDying && !cancelToken.IsCancellationRequested)
            {
                // 1. Roam a random number of steps
                int stepsToTake = Random.Range(minStepsBetweenAttacks, maxStepsBetweenAttacks + 1);
                Debug.Log($"<color=green>[하데스 손 ({side})]</color> {stepsToTake}걸음 이동 결정. 경로 길이: {(_perimeterPath != null ? _perimeterPath.Count : 0)}");
                for (int i = 0; i < stepsToTake; i++)
                {
                    if (isDying || cancelToken.IsCancellationRequested) break;
                    if (_perimeterPath == null || _perimeterPath.Count == 0)
                    {
                        Debug.LogWarning($"<color=red>[하데스 손 ({side})]</color> 이동 경로가 비어 있습니다!");
                        break;
                    }

                    int tempIndex = _currentPathIndex;
                    if (_moveClockwise)
                        tempIndex = (tempIndex + 1) % _perimeterPath.Count;
                    else
                        tempIndex = (tempIndex - 1 + _perimeterPath.Count) % _perimeterPath.Count;

                    Vector2Int nextPos = _perimeterPath[tempIndex];

                    if (!hasMapBounds) CacheMapBounds();
                    int centerX = mapBounds.xMin + mapBounds.width / 2;

                    bool crossLimit = false;
                    if (side == HandSide.Left && nextPos.x < centerX)
                    {
                        crossLimit = true;
                    }
                    else if (side == HandSide.Right && nextPos.x > centerX)
                    {
                        crossLimit = true;
                    }

                    if (crossLimit)
                    {
                        _moveClockwise = !_moveClockwise;
                        if (_moveClockwise)
                            _currentPathIndex = (_currentPathIndex + 1) % _perimeterPath.Count;
                        else
                            _currentPathIndex = (_currentPathIndex - 1 + _perimeterPath.Count) % _perimeterPath.Count;
                        nextPos = _perimeterPath[_currentPathIndex];
                    }
                    else
                    {
                        _currentPathIndex = tempIndex;
                    }
                    Debug.Log($"<color=green>[하데스 손 ({side})]</color> {i + 1}/{stepsToTake} 걸음: {nextPos} 셀로 이동.");
                    await MoveToCell(nextPos);

                    await UniTask.Delay(roamStepDelayMs, cancellationToken: cancelToken.Token);
                }

                if (isDying || cancelToken.IsCancellationRequested) break;

                // 2. Perform attack based on current position
                Debug.Log($"<color=green>[하데스 손 ({side})]</color> Roam 완료. 현재 위치: {_gridPos}, 공격 패턴 실행 시작.");
                await ExecuteAttackAtCurrentPosition();
            }
        }
        catch (System.OperationCanceledException)
        {
            Debug.Log($"<color=green>[하데스 손 ({side})]</color> RoamAndAttackLoop가 취소되었습니다.");
        }
    }

    private async UniTask MoveToCell(Vector2Int nextPos)
    {
        _gridPos = nextPos;
        UpdateVisualForPosition(_gridPos);

        if (GridSystem.Instance != null)
        {
            Vector3 targetWorld = GridSystem.Instance.GridToWorld(nextPos);
            await transform.DOMove(targetWorld, roamMoveDuration).SetEase(Ease.InOutSine).AsyncWaitForCompletion();
        }
    }

    private void UpdatePathIndexToCurrentPosition()
    {
        if (_perimeterPath == null || _perimeterPath.Count == 0) return;

        Vector2Int currentGridPos = _gridPos;
        if (GridSystem.Instance != null)
        {
            currentGridPos = GridSystem.Instance.WorldToGrid(transform.position);
        }

        int closestIndex = 0;
        int minDistance = int.MaxValue;

        for (int i = 0; i < _perimeterPath.Count; i++)
        {
            int dist = Mathf.Abs(_perimeterPath[i].x - currentGridPos.x) + Mathf.Abs(_perimeterPath[i].y - currentGridPos.y);
            if (dist < minDistance)
            {
                minDistance = dist;
                closestIndex = i;
            }
        }

        _currentPathIndex = closestIndex;
        _gridPos = _perimeterPath[_currentPathIndex];

        if (GridSystem.Instance != null)
        {
            transform.position = GridSystem.Instance.GridToWorld(_gridPos);
        }
        UpdateVisualForPosition(_gridPos);
    }

    private void UpdateVisualForPosition(Vector2Int position)
    {
        HandMode mode = GetDefaultModeForPosition(position);
        if (mode != _lastVisualMode)
        {
            _lastVisualMode = mode;
            UpdateVisualMode(mode);
        }
    }

    private HandMode GetDefaultModeForPosition(Vector2Int position)
    {
        if (!hasMapBounds) CacheMapBounds();

        if (position.y >= mapBounds.yMax)
        {
            return HandMode.Fist;
        }
        else if (position.y < mapBounds.yMin)
        {
            return HandMode.Scratch;
        }
        else
        {
            return HandMode.OpenHand;
        }
    }

    private HandMode GetAttackModeForPosition(Vector2Int position)
    {
        if (!hasMapBounds) CacheMapBounds();

        if (player == null || player.IsDead)
        {
            return GetDefaultModeForPosition(position);
        }

        Vector2Int playerPos = player.GridPosition;

        // 위나 아래 벽에 위치할 때
        if (position.y >= mapBounds.yMax || position.y < mapBounds.yMin)
        {
            // 플레이어가 손 기준 가로 4칸 영역(x-1 ~ x+2) 내에 있다면 세로 긁기 (Scratch)
            if (playerPos.x >= position.x - 1 && playerPos.x <= position.x + 2)
            {
                return HandMode.Scratch;
            }
            else
            {
                return HandMode.Fist;
            }
        }
        // 좌우 벽에 위치할 때
        else
        {
            // 플레이어가 손 기준 세로 4칸 영역(y-1 ~ y+2) 내에 있다면 가로 쓸기 (OpenHand)
            if (playerPos.y >= position.y - 1 && playerPos.y <= position.y + 2)
            {
                return HandMode.OpenHand;
            }
            else
            {
                return HandMode.Fist;
            }
        }
    }

    private void UpdateVisualMode(HandMode mode)
    {
        SetVisualActive(openHandVisual, mode == HandMode.OpenHand);
        SetVisualActive(fistVisual, mode == HandMode.Fist);
        SetVisualActive(scratchVisual, mode == HandMode.Scratch);

        ApplyFlipXBySide(openHandVisual);
        ApplyFlipXBySide(fistVisual);
        ApplyFlipXBySide(scratchVisual);
    }

    private void ApplyFlipXBySide(GameObject visual)
    {
        if (visual == null) return;
        bool targetFlipX = (side == HandSide.Left);

        if (visual == gameObject)
        {
            var sr = visual.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.flipX = targetFlipX;
            }
        }
        else
        {
            var srs = visual.GetComponentsInChildren<SpriteRenderer>(true);
            foreach (var sr in srs)
            {
                if (sr != null)
                {
                    sr.flipX = targetFlipX;
                }
            }
        }
    }

    private async UniTask ExecuteAttackAtCurrentPosition()
    {
        if (player == null || player.IsDead || !IsInAttackFloor(player.GridPosition))
        {
            Debug.Log("<color=gray>[하데스 손]</color> 플레이어가 AttackFloor 범위 밖에 있어 공격을 수행하지 않고 대기합니다.");
            return;
        }

        isBossAttacking = true;
        _lastRoamPos = _gridPos;

        HandMode mode = GetAttackModeForPosition(_gridPos);
        _lastVisualMode = mode;
        UpdateVisualMode(mode);

        switch (mode)
        {
            case HandMode.Fist:
                await ExecuteFistMode();
                break;
            case HandMode.OpenHand:
                await ExecuteOpenHandMode();
                break;
            case HandMode.Scratch:
                await ExecuteScratchMode();
                break;
        }

        isBossAttacking = false;
    }

    private async UniTask ExecuteFistMode()
    {
        if (player == null || player.IsDead) return;

        Vector2Int targetCenter = player.GridPosition;

        // 3x3 cells centered on player
        List<Vector2Int> targetCells = new List<Vector2Int>();
        for (int x = targetCenter.x - 1; x <= targetCenter.x + 1; x++)
        {
            for (int y = targetCenter.y - 1; y <= targetCenter.y + 1; y++)
            {
                Vector2Int cell = new Vector2Int(x, y);
                if (GridSystem.Instance.IsInBounds(cell))
                {
                    targetCells.Add(cell);
                }
            }
        }

        // 1. Telegraph
        ShowWarning(targetCells);
        UpdateVisualMode(HandMode.Fist);
        await UniTask.Delay((int)(fistWarningDuration * 1000), cancellationToken: cancelToken.Token);
        ClearWarning(targetCells);

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 2. Slam Down
        _gridPos = targetCenter;
        Vector3 slamTargetWorld = GridSystem.Instance.GridToWorld(targetCenter);
        Vector3 slamStartWorld = slamTargetWorld + new Vector3(0, 8f, 0);

        transform.position = slamStartWorld;

        // Drop fast
        await transform.DOMove(slamTargetWorld, slamSpeed).SetEase(Ease.InQuad).AsyncWaitForCompletion();

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 경고가 끝나고 실제 손이 바닥에 닿은 순간에 충격음을 재생한다.
        GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.LastBoss_HandSlam);

        // Spawn slam effect
        if (slamEffectPrefab != null)
        {
            GameObject effect = Instantiate(slamEffectPrefab, slamTargetWorld, Quaternion.identity);
            Destroy(effect, 2.0f);
        }

        // Camera Shake
        if (CameraFollow.Instance != null)
        {
            CameraFollow.Instance.Shake(slamShakeDuration, slamShakeStrength);
        }

        // Hit check & knockback
        if (player != null && !player.IsDead && targetCells.Contains(player.GridPosition))
        {
            TryDamagePlayer(fistSlamDamage);

            Vector2Int pushDir = player.GridPosition - targetCenter;
            if (pushDir == Vector2Int.zero) pushDir = Vector2Int.down;
            Vector2Int kbTarget = FindKnockbackTargetOutsideRange(player.GridPosition, targetCells, pushDir);
            player.Movement.Knockback(kbTarget, 0.2f);
        }

        // 3. Stay down and be attackable
        _isAttackable = true;
        await UniTask.Delay((int)(slamStayDuration * 1000), cancellationToken: cancelToken.Token);
        _isAttackable = false;

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 4. Return to perimeter
        Vector3 returnWorldPos = GridSystem.Instance.GridToWorld(_lastRoamPos);
        await transform.DOMove(returnWorldPos, 0.4f).SetEase(Ease.OutQuad).AsyncWaitForCompletion();
        _gridPos = _lastRoamPos;
        UpdateVisualForPosition(_gridPos);
    }

    private async UniTask ExecuteOpenHandMode()
    {
        if (!hasMapBounds) CacheMapBounds();

        int baseTargetY = _gridPos.y;

        List<Vector2Int> targetCells = new List<Vector2Int>();
        for (int yOffset = -1; yOffset <= 2; yOffset++)
        {
            int targetY = baseTargetY + yOffset;
            for (int x = mapBounds.xMin; x <= mapBounds.xMax; x++)
            {
                Vector2Int cell = new Vector2Int(x, targetY);
                if (IsInAttackFloor(cell))
                {
                    targetCells.Add(cell);
                }
            }
        }

        // 1. Telegraph
        ShowWarning(targetCells);
        UpdateVisualMode(HandMode.OpenHand);
        await UniTask.Delay((int)(warningDuration * 1000), cancellationToken: cancelToken.Token);
        ClearWarning(targetCells);

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 2. Sweep: Left Hand sweeps Right -> Left, Right Hand sweeps Left -> Right (over 4 rows)
        int startX = (side == HandSide.Left) ? mapBounds.xMax + 2 : mapBounds.xMin - 2;
        int endX = (side == HandSide.Left) ? mapBounds.xMin - 2 : mapBounds.xMax + 2;
        Vector2Int sweepDir = (side == HandSide.Left) ? Vector2Int.left : Vector2Int.right;

        Vector3 startWorld = GridSystem.Instance.GridToWorld(new Vector2Int(startX, baseTargetY));
        Vector3 endWorld = GridSystem.Instance.GridToWorld(new Vector2Int(endX, baseTargetY));

        transform.position = startWorld;

        // Start sweep
        // 경고 시간이 끝난 뒤, 손이 실제로 쓸기 시작하는 순간에 재생한다.
        GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.LastBoss_Sweep);
        transform.DOMove(endWorld, sweepSpeed).SetEase(Ease.Linear);

        float hitDelay = 0.25f;
        if (player != null && !player.IsDead && targetCells.Contains(player.GridPosition))
        {
            float totalDist = Mathf.Abs(endX - startX);
            if (totalDist > 0f)
            {
                float playerDist = Mathf.Abs(player.GridPosition.x - startX);
                float progress = playerDist / totalDist;
                hitDelay = progress * sweepSpeed;
            }
        }

        await UniTask.Delay((int)(hitDelay * 1000), cancellationToken: cancelToken.Token);

        if (isDying || cancelToken.IsCancellationRequested) return;

        if (player != null && !player.IsDead && targetCells.Contains(player.GridPosition))
        {
            TryDamagePlayer(sweepDamage);
            Vector2Int kbTarget = FindKnockbackTargetOutsideRange(player.GridPosition, targetCells, sweepDir);
            player.Movement.Knockback(kbTarget, 0.2f);
        }

        float remaining = Mathf.Max(0f, sweepSpeed - hitDelay);
        if (remaining > 0f)
        {
            await UniTask.Delay((int)(remaining * 1000), cancellationToken: cancelToken.Token);
        }

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 3. Return to perimeter
        Vector3 returnWorldPos = GridSystem.Instance.GridToWorld(_lastRoamPos);
        await transform.DOMove(returnWorldPos, 0.4f).SetEase(Ease.OutQuad).AsyncWaitForCompletion();
        _gridPos = _lastRoamPos;
        UpdateVisualForPosition(_gridPos);
    }

    private async UniTask ExecuteScratchMode()
    {
        if (!hasMapBounds) CacheMapBounds();

        int baseTargetX = _gridPos.x;

        // Target cells: both hands sweep the full column
        List<Vector2Int> targetCells = new List<Vector2Int>();
        int startY = mapBounds.yMin;
        int endY = mapBounds.yMax;

        for (int xOffset = -1; xOffset <= 2; xOffset++)
        {
            int targetX = baseTargetX + xOffset;
            for (int y = startY; y <= endY; y++)
            {
                Vector2Int cell = new Vector2Int(targetX, y);
                if (IsInAttackFloor(cell))
                {
                    targetCells.Add(cell);
                }
            }
        }

        // 1. Telegraph
        ShowWarning(targetCells);
        UpdateVisualMode(HandMode.Scratch);
        await UniTask.Delay((int)(warningDuration * 1000), cancellationToken: cancelToken.Token);
        ClearWarning(targetCells);

        if (isDying || cancelToken.IsCancellationRequested) return;

        // 2. Sweep Bottom -> Top (over 4 columns)
        int sweepStartY = mapBounds.yMin - 2;
        int sweepEndY = endY + 2;

        Vector3 startWorld = GridSystem.Instance.GridToWorld(new Vector2Int(baseTargetX, sweepStartY));
        Vector3 endWorld = GridSystem.Instance.GridToWorld(new Vector2Int(baseTargetX, sweepEndY));

        transform.position = startWorld;

        // Start sweep
        // 경고 시간이 끝난 뒤, 손이 실제로 긁고 올라가는 순간에 재생한다.
        GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.LastBoss_Scratch);
        transform.DOMove(endWorld, sweepSpeed).SetEase(Ease.Linear);

        float hitDelay = 0.25f;
        if (player != null && !player.IsDead && targetCells.Contains(player.GridPosition))
        {
            float totalDist = Mathf.Abs(sweepEndY - sweepStartY);
            if (totalDist > 0f)
            {
                float playerDist = Mathf.Abs(player.GridPosition.y - sweepStartY);
                float progress = playerDist / totalDist;
                hitDelay = progress * sweepSpeed;
            }
        }

        await UniTask.Delay((int)(hitDelay * 1000), cancellationToken: cancelToken.Token);

        if (isDying || cancelToken.IsCancellationRequested) return;

        if (player != null && !player.IsDead && targetCells.Contains(player.GridPosition))
        {
            TryDamagePlayer(scratchDamage);
            Vector2Int kbTarget = FindKnockbackTargetOutsideRange(player.GridPosition, targetCells, Vector2Int.up);
            player.Movement.Knockback(kbTarget, 0.2f);
        }

        float remaining = Mathf.Max(0f, sweepSpeed - hitDelay);
        if (remaining > 0f)
        {
            await UniTask.Delay((int)(remaining * 1000), cancellationToken: cancelToken.Token);
        }

        if (isDying || cancelToken.IsCancellationRequested) return;

        // Stay at the end of the sweep and update the path index
        UpdatePathIndexToCurrentPosition();
    }

    private Vector2Int FindKnockbackTargetOutsideRange(Vector2Int playerPos, List<Vector2Int> attackCells, Vector2Int preferredDir)
    {
        for (int dist = 1; dist <= knockbackDist + 2; dist++)
        {
            Vector2Int candidate = playerPos + preferredDir * dist;
            if (GridSystem.Instance != null && GridSystem.Instance.IsWalkable(candidate) && !attackCells.Contains(candidate))
            {
                return candidate;
            }
        }

        Vector2Int[] dirs = { preferredDir, new Vector2Int(-preferredDir.y, preferredDir.x), new Vector2Int(preferredDir.y, -preferredDir.x), -preferredDir };
        for (int dist = 1; dist <= knockbackDist + 2; dist++)
        {
            foreach (var dir in dirs)
            {
                Vector2Int candidate = playerPos + dir * dist;
                if (GridSystem.Instance != null && GridSystem.Instance.IsWalkable(candidate) && !attackCells.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
        return playerPos;
    }

    public void TakeDamage(int amount)
    {
        if (IsDead) return;

        if (onlyDamageableWhenSlammed && !_isAttackable)
        {
            Debug.Log("<color=gray>[하데스 손]</color> 내려쳤을 때만 공격할 수 있습니다!");
            return;
        }

        // 내구성(방어력) 적용 (defenseMin 0 ~ defenseMax 10, BossBase 필드)
        int finalDamage = ApplyBossDefense(amount);
        if (finalDamage <= 0) return;

        // 자가 치유: 런타임 참조 유실 시 재탐색
        if (hpBar == null)
        {
            hpBar = FindFirstObjectByType<BossHpBar>(FindObjectsInactive.Include);
        }

        // 공통 HP바 타겟을 자신으로 즉시 바인딩
        if (hpBar != null)
        {
            hpBar.Init(this);
        }

        int beforeHp = currentHp;
        currentHp = Mathf.Max(0, currentHp - finalDamage);
        int actualDamage = Mathf.Max(0, beforeHp - currentHp);

        if (actualDamage > 0)
        {
            GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.BossHit);

            GameEvents.OnCombatTextRequested?.Invoke(new CombatTextRequest(
                transform.position,
                actualDamage.ToString(),
                actualDamage,
                CombatTextType.Damage
            ));

            PlayHitEffect();
        }

        if (hpBar != null)
        {
            hpBar.UpdateBar();
        }

        if (_ownerBoss != null)
        {
            _ownerBoss.OnHandDamaged(actualDamage);
        }

        if (currentHp <= 0)
        {
            Die();
        }
    }

    public void Heal(int amount)
    {
        if (IsDead) return;
        currentHp = Mathf.Min(maxHp, currentHp + amount);

        if (hpBar == null)
        {
            hpBar = FindFirstObjectByType<BossHpBar>(FindObjectsInactive.Include);
        }

        if (hpBar != null)
        {
            hpBar.Init(this);
            hpBar.UpdateBar();
        }
    }

    private void Die()
    {
        isDying = true;
        ClearAllWarnings();
        DisableHitDetection(); // TurnManager 해제 + 콜라이더 비활성화 (사망 연출 중 피격 방지)

        if (_ownerBoss != null)
        {
            _ownerBoss.OnHandDefeated(this);
        }

        // 1) 사망 파티클 프리팹 스폰
        SpawnDeathParticle();

        // 2) 1.0초 동안 좌우 격렬하게 흔들리면서 크기가 0으로 작아진 뒤 제거
        float duration = 1.0f;
        transform.DOShakePosition(duration, new Vector3(0.4f, 0f, 0f), 30, 90f, false, true);
        transform.DOScale(0f, duration).SetEase(Ease.InQuad).OnComplete(() =>
        {
            Destroy(gameObject);
        });
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (TurnManager.Instance != null)
        {
            TurnManager.Instance.Unregister(this);
        }
    }
}
