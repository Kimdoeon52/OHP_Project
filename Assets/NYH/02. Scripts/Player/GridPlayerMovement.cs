using System;
using System.Collections;
using UnityEngine;

public enum PlayerGridMoveMode
{
    LegacyActionDelay,
    ContinuousGridMove
}

/// <summary>
/// 플레이어의 4방향 그리드 이동을 담당합니다.
/// 논리 위치(GridPosition)를 이동 시작 시점에 먼저 바꾸고,
/// 실제 Transform은 코루틴으로 다음 칸 중심까지 부드럽게 이동(보간)시킵니다.
/// </summary>
public class GridPlayerMovement : MonoBehaviour
{
    /// <summary>
    /// 이동을 실제로 시작했을 때 호출됩니다.
    /// 사용 예: 애니메이션 컨트롤러가 이 이벤트를 구독해서 걷기 애니메이션을 켭니다.
    /// </summary>
    public event Action<Vector2Int> OnMoveSucceeded;

    /// <summary>
    /// 보간 이동과 도착 후 추가 대기시간이 모두 끝났을 때 호출됩니다.
    /// 사용 예: 애니메이션 컨트롤러가 이 이벤트를 구독해서 걷기 애니메이션을 끄고 Idle로 돌아갑니다.
    /// </summary>
    public event Action OnMoveFinished;

    /// <summary>
    /// 이동속도 스탯에 따라 이번 이동의 애니메이션 배속이 바뀔 때 호출됩니다.
    /// 사용 예: 애니메이션 컨트롤러가 Animator.speed에 이 값을 적용합니다.
    /// </summary>
    public event Action<float> OnMoveSpeedChanged;

    /// <summary>
    /// 한 칸 이동(점프)이 착지했고, 키를 계속 누르고 있어 바로 다음 칸으로 이어질 때 호출됩니다.
    /// 사용 예: 애니메이션 컨트롤러가 착지 프레임에서 멈춰 다음 점프를 기다립니다.
    /// </summary>
    public event Action OnMoveStepLanded;

    [Header("Grid Move Duration")]
    [Tooltip("MoveSpeed가 0일 때 한 칸 이동에 걸리는 기본 시간(초).")]
    [SerializeField, Min(0.01f)] private float baseMoveDuration = 0.18f;

    [Tooltip("MoveSpeed 1당 이동 시간이 줄어드는 계수. 공식: duration = base / (1 + MoveSpeed * multiplier)")]
    [SerializeField, Min(0f)] private float moveSpeedDurationMultiplier = 0.15f;

    [Tooltip("MoveSpeed가 높아져도 한 칸 이동 시간이 이 값보다 짧아지지 않게 합니다.")]
    [SerializeField, Min(0.0001f)] private float minMoveDuration = 0.02f;

    [Tooltip("기존 씬에 남아 있는 높은 minMoveDuration 값보다 아래까지 속도 보너스가 체감되도록 허용할 최소 이동 시간입니다.")]
    [SerializeField, Min(0.0001f)] private float speedBonusMinMoveDuration = 0.02f;

    [Header("Jump Move Visual")]
    [Tooltip("한 칸 점프 이동 시 화면상 최고 높이(월드 단위, 1 = 한 칸). 0이면 기존처럼 바닥을 따라 미끄러집니다.")]
    [SerializeField, Min(0f)] private float jumpHopHeight = 0.35f;

    [Tooltip("켜면 이동 초반에 살짝 머물렀다가 튀어나가고 착지 직전에 감속합니다(SmoothStep). 끄면 등속 이동.")]
    [SerializeField] private bool easeJumpMove = true;

    [Header("고속 이동 연출 (실제 이동 속도와 무관)")]
    [Tooltip("한 칸 이동 시간이 이 값(초)보다 짧으면 '고속 이동 연출'로 바뀝니다.\n" +
             "칸마다 점프 자세를 처음부터 다시 고르면 착지 자세가 1프레임도 안 보여 다리를 든 채 떠 보이므로,\n" +
             "고속에서는 이 시간 주기로 체공/착지 자세를 번갈아 보여줍니다(점프 모션 한 번이 여러 칸에 걸침).")]
    [SerializeField, Min(0.02f)] private float fastMoveVisualThreshold = 0.12f;

    [Header("점프 박자 (화면 연출 전용, 실제 이동/판정과 무관)")]
    [Tooltip("점프 한 번의 최소 시간(초). 한 칸 이동이 이보다 빠르면 점프 한 번이 여러 칸에 걸쳐,\n" +
             "아무리 빨라도 점프 높이와 체공/착지 모션이 또렷하게 보입니다. 느릴 때는 한 칸 = 점프 한 번 그대로입니다.")]
    [SerializeField, Min(0.05f)] private float minHopDuration = 0.16f;

    [Tooltip("이동을 멈췄을 때 공중에 떠 있으면 이 시간(초) 안에 착지시킵니다. 연출 때문에 멈춤이 늦어 보이지 않게 합니다.")]
    [SerializeField, Min(0f)] private float stopLandDuration = 0.06f;

    [Tooltip("키를 누르고 있어 다음 칸으로 이어질 예정일 때, 다음 이동이 이 시간(초) 안에 시작되지 않으면 착지 처리합니다.")]
    [SerializeField, Min(0f)] private float chainGraceSeconds = 0.06f;

    [Header("Move Mode")]
    [SerializeField] private PlayerGridMoveMode moveMode = PlayerGridMoveMode.ContinuousGridMove;

    [Header("Move Action Delay")]
    [Tooltip("GDD 기준 최소 이동 행동 딜레이입니다. 레벨/MoveSpeed가 높아도 이 값보다 작아지지 않습니다.")]
    [SerializeField, Min(0.0005f)] private float minMoveActionDelay = 0.001f;

    [Tooltip("GDD 8.3 기준 레벨별 이동 행동 딜레이입니다. index 0은 1레벨, index 9는 10레벨입니다.")]
    [SerializeField] private float[] levelMoveActionDelays =
    {
        1.0f,
        0.9f,
        0.8f,
        0.7f,
        0.6f,
        0.5f,
        0.45f,
        0.4f,
        0.35f,
        0.3f
    };

    [Tooltip("이 MoveSpeed에 도달하면 이동 행동 딜레이가 minMoveActionDelay에 도달합니다. 기본값 10은 GDD의 10레벨 0.3초 기준입니다.")]
    [SerializeField, Min(1)] private int moveSpeedForMinActionDelay = 10;

    [Tooltip("MoveSpeed 1당 이동 행동 딜레이에서 추가로 줄일 시간입니다. 속도 포션 체감을 위해 레벨 테이블 이후에 적용합니다.")]
    [SerializeField, Min(0f)] private float actionDelayReductionPerMoveSpeed = 0.01f;

    [Header("Animation Speed")]
    [Tooltip("걷기 애니메이션 배속 계산에 반영할 최대 MoveSpeed. 실제 이동속도는 이 값을 넘어도 계속 빨라집니다.")]
    [SerializeField, Min(0)] private int animationSpeedCapMoveSpeed = 5;

    [Tooltip("켜두면 걷기 애니메이션 배속을 animationSpeedCapMoveSpeed에서 제한합니다. 꺼두면 속도 포션/고레벨 MoveSpeed를 그대로 반영합니다.")]
    [SerializeField] private bool useAnimationSpeedCap;

    public Vector2Int Facing { get; private set; } = Vector2Int.right;

    /// <summary>
    /// 그리드에서 다음 그리드로 넘어가거나 도착 후 추가 대기시간을 처리하는 동안 true가 됩니다.
    /// 이 값이 이동 중 입력 잠금의 기준이 됩니다.
    /// </summary>
    public bool IsMoving { get; private set; }
    public bool UsesActionDelayForMovement => moveMode == PlayerGridMoveMode.LegacyActionDelay;
    public bool IgnoresActionDelayForMovement => moveMode == PlayerGridMoveMode.ContinuousGridMove;

    /// <summary>
    /// 현재 진행 중인 한 칸 이동에 실제 적용된 보간 시간.
    /// 디버그 UI 등에서 이동값 변화를 확인할 때 읽을 수 있습니다.
    /// </summary>
    public float CurrentMoveDuration { get; private set; }

    /// <summary>
    /// 점프 이동 중 Transform에 더해진 화면용 높이 오프셋.
    /// 카메라처럼 플레이어를 따라가는 쪽은 이 값을 빼서 점프에 같이 출렁이지 않게 합니다.
    /// </summary>
    public Vector3 VisualHopOffset { get; private set; }

    /// <summary>
    /// 현재 한 칸 이동의 진행도(0~1). 애니메이션이 점프 프레임(준비/체공/착지)을 고르는 기준입니다.
    /// </summary>
    public float CurrentMoveProgress { get; private set; }

    /// <summary>현재 한 칸 이동이 고속 이동 연출 대상인지 여부. 애니메이션이 자세 선택 방식을 바꾸는 기준입니다.</summary>
    public bool IsFastMoveVisual => CurrentMoveDuration < fastMoveVisualThreshold;

    /// <summary>고속 이동 연출에서 체공→착지 자세 한 사이클에 걸리는 시간(초).</summary>
    public float FastMoveVisualCycle => fastMoveVisualThreshold;

    /// <summary>
    /// 현재 점프 한 번의 진행도(0 = 도약, 1 = 착지). 칸 경계가 아니라 점프 박자 기준이라
    /// 고속 이동에서는 점프 한 번이 여러 칸에 걸칩니다. 높이와 애니메이션 자세가 모두 이 값을 따릅니다.
    /// </summary>
    public float HopPhase { get; private set; } = 1f;

    /// <summary>점프 연출이 진행 중인지(이동 중이거나, 멈춘 직후 착지 중) 여부.</summary>
    public bool IsHopActive { get; private set; }

    private Coroutine _settleCoroutine;

    private GridPlayer _player;
    private NYHPlayerStats _stats;
    private PlayerLevelSystem _levelSystem;
    private NYHEquipmentController _equipmentController;
    private GridPlayerHungerController _hungerController;
    private Coroutine _moveCoroutine;

    public void Init(GridPlayer player)
    {
        _player = player;
        _stats = GetComponent<NYHPlayerStats>();
        if (_stats == null)
            _stats = NYHPlayerStats.Instance;

        _levelSystem = GetComponent<PlayerLevelSystem>();
        if (_levelSystem == null)
            _levelSystem = PlayerLevelSystem.Instance;

        _equipmentController = GetComponent<NYHEquipmentController>();
        _hungerController = GetComponent<GridPlayerHungerController>();
        gameObject.GetOrAddComponent<HazardStandTicker>();
    }

    /// <summary>
    /// 공격처럼 실제 이동 없이 바라보는 방향만 바꿀 때 등에 사용합니다.
    /// 내부 호출 시 GridPlayerCombat 등에서 공격 방향을 맞출 때 호출됩니다.
    /// </summary>
    public void SetFacing(Vector2Int dir)
    {
        if (dir == Vector2Int.zero) return;
        Facing = dir;
    }

    /// <summary>
    /// 이동 종료 직후에도 걷기 애니메이션을 유지해도 되는지 판단합니다.
    /// 키를 누르고 있어서 다음 칸으로 바로 이동할 예정이면 걷기 모션이 끊기지 않도록 walkable 여부를 다시 확인합니다.
    /// </summary>
    public bool ShouldKeepMoveAnimationAfterMove()
    {
        if (_player == null || _player.Input == null) return false;
        if (UsesActionDelayForMovement && (_player.ActionDelay == null || !_player.ActionDelay.CanAct)) return false;
        if (GridSystem.Instance == null) return false;
        if (!_player.Input.TryGetHeldMoveDirection(out Vector2Int heldDirection)) return false;

        Vector2Int nextCell = _player.GridPosition + heldDirection;
        return CanContinueMoveAnimationInto(nextCell);
    }

    private bool CanContinueMoveAnimationInto(Vector2Int cell)
    {
        if (!GridSystem.Instance.IsWalkable(cell)) return false;
        if (TurnManager.Instance != null && TurnManager.Instance.GetEntityAt(cell) != null) return false;
        return !GridSystem.Instance.IsCellOccupied(cell);
    }

    private void FinishMoveVisual()
    {
        OnMoveFinished?.Invoke();
        OnMoveSpeedChanged?.Invoke(1f);
    }

    /// <summary>
    /// 플레이어를 direction 방향의 다음 그리드로 이동시킵니다.
    /// 외부 호출 시 GridPlayerInput에서 WASD/방향키 입력을 받아 호출합니다.
    /// 이동 중(IsMoving == true)에는 새 이동을 무시해서 위치 계산 처리가 꼬이지 않게 합니다.
    /// </summary>
    public void TryMove(Vector2Int direction)
    {
        // 그리드 이동 중 입력 잠금은 여기서 1차로 걸립니다.
        // GridPlayerInput에서도 IsMoving을 보고 입력 자체를 막아 중복 호출을 줄입니다.
        if (IsMoving) return;
        if (UsesActionDelayForMovement && _player.ActionDelay != null && !_player.ActionDelay.CanAct) return;

        Facing = direction;

        Vector2Int target = _player.GridPosition + direction;

        // 그리드 이동 중 공격 가능 entity가 있다면 이동을 취소하고 target을 공격합니다.
        IGridEntity entity = TurnManager.Instance.GetEntityAt(target);
        if (entity is IDamageable damageable && (UnityEngine.Object)damageable != _player)
        {
            FinishMoveVisual();
            _player.Combat.TryMeleeAt(target);
            return;
        }
        if (!GridSystem.Instance.IsWalkable(target))
        {
            FinishMoveVisual();
            return;
        }
        if (TurnManager.Instance.GetEntityAt(target) != null)
        {
            FinishMoveVisual();
            return;
        }
        if (GridSystem.Instance.IsCellOccupied(target))
        {
            FinishMoveVisual();
            return;
        }
        float totalCost = GetMoveActionDelay();
        StatusController statusController = _player.GetComponent<StatusController>();
        if (statusController != null)
            totalCost = statusController.ModifyMoveTimeCost(totalCost);

        // 연속 이동 중에는 직전 칸의 점프 높이가 Transform에 남아 있으므로 바닥 위치 기준으로 시작한다.
        Vector3 startWorld = transform.position - VisualHopOffset;
        _player.SetGridPosition(target);
        Vector3 targetWorld = transform.position;

        // EntityBase.SetGridPosition은 즉시 순간이동하므로 화면 위치만 원래대로 되돌린 뒤 직접 보간합니다.
        transform.position = startWorld + VisualHopOffset;

        _moveCoroutine = StartCoroutine(MoveToCell(direction, target, startWorld, targetWorld, totalCost));
    }

    private IEnumerator MoveToCell(Vector2Int direction, Vector2Int target, Vector3 startWorld, Vector3 targetWorld, float totalCost)
    {
        // 직전 칸에서 점프가 이어지는 중이면(연속 이동) 착지 처리를 멈추고 같은 점프 박자를 이어간다.
        bool chained = IsHopActive;
        StopSettle();

        IsMoving = true;
        CurrentMoveDuration = GetMoveDuration();
        CurrentMoveProgress = 0f;

        // 점프 박자: 점프 한 번은 최소 minHopDuration. 한 칸이 그보다 빠르면 점프 한 번이 여러 칸에 걸친다.
        // 느릴 때(ratio = 1)는 칸 시작 = 도약, 칸 끝 = 착지로 정확히 맞는다.
        float hopDuration = Mathf.Max(CurrentMoveDuration, minHopDuration);
        float hopAdvancePerTile = CurrentMoveDuration / hopDuration;
        float hopStartPhase = chained && HopPhase < 1f ? HopPhase : 0f;
        HopPhase = hopStartPhase;
        IsHopActive = true;

        // 수평 보간: 연속 이동 중에는 등속(칸 경계에서 멈칫하지 않게).
        // 처음 출발할 때는 키를 누르고 있으면 가속만(다음 칸 등속과 속도가 이어짐), 한 칸 탭 이동이면 가속+감속.
        bool holdingMove = _player.Input != null && _player.Input.TryGetHeldMoveDirection(out _);
        int easeMode = !easeJumpMove || chained ? 0 : holdingMove ? 1 : 2;

        OnMoveSpeedChanged?.Invoke(GetAnimationSpeedMultiplier());
        OnMoveSucceeded?.Invoke(direction);
        PlayStepSfx(target);

        float elapsed = 0f;
        while (elapsed < CurrentMoveDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / CurrentMoveDuration);
            CurrentMoveProgress = t;
            float moveT = easeMode == 0 ? t
                        : easeMode == 1 ? 2f * t * t - t * t * t   // 가속만: 끝 속도가 등속과 같다
                        : Mathf.SmoothStep(0f, 1f, t);

            // 높이는 칸 진행도가 아니라 점프 박자로 계산한다. 화면 연출용이며 GridPosition과 무관합니다.
            SetHopPhase(hopStartPhase + t * hopAdvancePerTile);
            transform.position = Vector3.Lerp(startWorld, targetWorld, moveT) + VisualHopOffset;
            yield return null;
        }

        CurrentMoveProgress = 1f;
        transform.position = targetWorld + VisualHopOffset;

        HazardTerrainEffect.ApplyOnEnter(_player, target);
        VisionSystem.Instance.UpdateVision(_player.GridPosition);
        TrapTerrainController.TryApplyTerrainAt(_player, target);

        const bool skipEnemyTurnDelay = false;

        IsMoving = false;
        _moveCoroutine = null;

        if (UsesActionDelayForMovement)
            _player.ActionDelay?.StartDelay(totalCost);

        bool keepMoveAnimation = ShouldKeepMoveAnimationAfterMove();
        if (keepMoveAnimation)
        {
            OnMoveStepLanded?.Invoke();
        }
        else
        {
            FinishMoveVisual();
        }

        // 공중에서 칸 이동이 끝났으면: 다음 칸이 이어지면 점프를 그대로 이어가고, 멈추면 짧게 착지시킨다.
        StartSettle(keepMoveAnimation);

        if (UsesActionDelayForMovement)
            TurnManager.Instance.OnPlayerActionCompleted(totalCost, skipEnemyTurnDelay);
        else
            TurnManager.Instance.OnPlayerActionCompletedWithoutEnemyTurns(totalCost);
    }

    // 점프 진행도를 정하고 그에 맞는 높이를 계산한다. 1을 넘으면 다음 점프로 넘어간다(정확히 1이면 착지 상태 유지).
    private void SetHopPhase(float rawPhase)
    {
        HopPhase = rawPhase > 1f ? rawPhase - 1f : Mathf.Max(0f, rawPhase);
        VisualHopOffset = Vector3.up * (Mathf.Sin(HopPhase * Mathf.PI) * jumpHopHeight);
    }

    private void StartSettle(bool waitForChain)
    {
        StopSettle();

        if (HopPhase >= 1f)
        {
            // 이미 착지 상태면 정리만 한다. 연속 이동이면 다음 칸이 새 점프로 시작한다.
            VisualHopOffset = Vector3.zero;
            IsHopActive = waitForChain;
            if (waitForChain)
                _settleCoroutine = StartCoroutine(SettleHopRoutine(true));
            return;
        }

        _settleCoroutine = StartCoroutine(SettleHopRoutine(waitForChain));
    }

    private void StopSettle()
    {
        if (_settleCoroutine == null)
            return;

        StopCoroutine(_settleCoroutine);
        _settleCoroutine = null;
    }

    /// <summary>
    /// 이동이 끝난 뒤 공중에 떠 있는 점프를 마무리한다.
    /// waitForChain이면 다음 칸 이동이 곧 시작될 수 있으므로 잠깐(chainGraceSeconds) 공중 자세를 유지하고,
    /// 그 사이 이동이 시작되면 MoveToCell이 이 코루틴을 멈추고 점프를 이어받는다.
    /// 바닥 위치는 매 프레임 GridPosition으로 다시 계산해 층 이동/순간이동이 끼어들어도 어긋나지 않는다.
    /// </summary>
    private IEnumerator SettleHopRoutine(bool waitForChain)
    {
        if (waitForChain)
        {
            float waited = 0f;
            while (waited < chainGraceSeconds)
            {
                waited += Time.deltaTime;
                yield return null;
            }
        }

        float startPhase = Mathf.Min(HopPhase, 1f);
        // 거의 착지했으면 더 빨리 끝낸다. 상승 중이면 꼭대기를 짧게 지나 착지한다.
        float duration = stopLandDuration * Mathf.Clamp01((1f - startPhase) * 2f);
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            SetHopPhase(Mathf.Lerp(startPhase, 1f, Mathf.Clamp01(elapsed / duration)));
            ApplyRestingHopPosition();
            yield return null;
        }

        HopPhase = 1f;
        VisualHopOffset = Vector3.zero;
        ApplyRestingHopPosition();
        IsHopActive = false;
        _settleCoroutine = null;
    }

    private void ApplyRestingHopPosition()
    {
        if (GridSystem.Instance == null || _player == null)
            return;

        transform.position = GridSystem.Instance.GridToWorld(_player.GridPosition) + VisualHopOffset;
    }

    private void ResetHopVisual()
    {
        StopSettle();
        HopPhase = 1f;
        IsHopActive = false;
        VisualHopOffset = Vector3.zero;
    }

    private void PlayStepSfx(Vector2Int target)
    {
        // 부유 상태에서는 공중에 떠 있으므로 일반/독장판(Hazard) 발소리를 내지 않는다.
        StatusController statusController = _player.GetComponent<StatusController>();
        if (statusController != null && statusController.IsFloating)
            return;

        AudioEventId eventId = HazardTerrainEffect.IsHazardCell(target)
            ? AudioEventId.PlayerStepHazard
            : AudioEventId.PlayerStep;

        GameEvents.OnAudioEventRequested?.Invoke(eventId);
    }

    private float GetMoveDuration()
    {
        int moveSpeed = GetMoveSpeed();

        // 실제 그리드 이동 시간 공식:
        // MoveSpeed가 5를 넘어도 계속 전체 수치를 반영합니다.
        float speedFactor = 1f + Mathf.Max(0, moveSpeed) * moveSpeedDurationMultiplier;
        return Mathf.Max(GetEffectiveMinMoveDuration(), baseMoveDuration / speedFactor);
    }

    private float GetMoveActionDelay()
    {
        float delay;
        if (TryGetLevelMoveActionDelay(out float levelDelay))
        {
            delay = levelDelay;
        }
        else
        {
            float baseDelay = _player.Config != null ? _player.Config.moveTimeDelay : 1f;
            int moveSpeed = GetMoveSpeed();
            float progress = moveSpeedForMinActionDelay <= 1
                ? 1f
                : Mathf.Clamp01((moveSpeed - 1f) / (moveSpeedForMinActionDelay - 1f));
            delay = Mathf.Lerp(baseDelay, minMoveActionDelay, progress);
        }

        delay -= Mathf.Max(0, GetMoveSpeed()) * actionDelayReductionPerMoveSpeed;

        float magicBonus = (GetEquippedMagic(EquipmentSlot.Armor)?.GetMoveCooldownBonus() ?? 0f)
                         + (GetEquippedMagic(EquipmentSlot.Weapon)?.GetMoveCooldownBonus() ?? 0f);

        // hungry == 0 이면 이동 쿨타임에 고정 +0.5초 패널티를 더합니다.
        float hungerPenalty = 0f;
        if (_hungerController == null)
            _hungerController = GetComponent<GridPlayerHungerController>();
        if (_hungerController != null && _hungerController.IsHungerPenaltyActive)
            hungerPenalty = _hungerController.HungerMovePenalty;

        return Mathf.Max(minMoveActionDelay, delay + magicBonus + hungerPenalty);
    }

    // 장착 장비의 MagicData를 가져옴
    private MagicData GetEquippedMagic(EquipmentSlot slot)
    {
        if (_equipmentController == null)
            _equipmentController = GetComponent<NYHEquipmentController>();
        if (_equipmentController == null || !_equipmentController.TryGetEquipped(slot, out NYHEquipmentItemInstance item))
            return null;
        return item.SourceInstance is EquipmentInstance inst ? inst.magic : null;
    }

    private bool TryGetLevelMoveActionDelay(out float delay)
    {
        delay = 0f;

        if (_levelSystem == null)
            _levelSystem = PlayerLevelSystem.Instance;

        if (_levelSystem == null || levelMoveActionDelays == null || levelMoveActionDelays.Length == 0)
            return false;

        // GDD 8.3의 레벨별 이동 코스트 수치를 우선 적용합니다.
        int index = Mathf.Clamp(_levelSystem.Level - 1, 0, levelMoveActionDelays.Length - 1);
        delay = levelMoveActionDelays[index];

        delay = Mathf.Max(minMoveActionDelay, delay);
        return delay > 0f;
    }

    private float GetAnimationSpeedMultiplier()
    {
        int moveSpeed = GetMoveSpeed();
        int cappedMoveSpeed = useAnimationSpeedCap
            ? Mathf.Min(moveSpeed, animationSpeedCapMoveSpeed)
            : moveSpeed;

        // 애니메이션 배속 공식:
        // MoveSpeed 5 이후에는 cappedMoveSpeed가 고정되어 걷기 애니메이션이 너무 빨라지지 않게 합니다.
        float animationDuration = GetDurationForMoveSpeed(cappedMoveSpeed);
        if (animationDuration <= 0f) return 1f;

        return Mathf.Max(1f, baseMoveDuration / animationDuration);
    }

    private float GetDurationForMoveSpeed(int moveSpeed)
    {
        float speedFactor = 1f + Mathf.Max(0, moveSpeed) * moveSpeedDurationMultiplier;
        return Mathf.Max(GetEffectiveMinMoveDuration(), baseMoveDuration / speedFactor);
    }

    private float GetEffectiveMinMoveDuration()
    {
        return Mathf.Max(0.0001f, Mathf.Min(minMoveDuration, speedBonusMinMoveDuration));
    }

    private int GetMoveSpeed()
    {
        if (_stats == null)
            _stats = NYHPlayerStats.Instance;

        return _stats != null ? _stats.MoveSpeed : 0;
    }

    /// <summary>
    /// 플레이어를 특정 격자 좌표로 밀쳐냅니다. (이동 딜레이나 턴 소모 없이 강제 이동)
    /// </summary>
    public void Knockback(Vector2Int targetGridPos, float duration = 0.2f)
    {
        if (_moveCoroutine != null)
        {
            StopCoroutine(_moveCoroutine);
            _moveCoroutine = null;
        }

        // 점프 중에 밀려나면 공중 높이를 뺀 바닥 위치에서 밀려나게 한다.
        Vector3 startWorld = transform.position - VisualHopOffset;
        ResetHopVisual();
        _player.SetGridPosition(targetGridPos);
        Vector3 targetWorld = transform.position;
        transform.position = startWorld;

        IsMoving = true;
        _moveCoroutine = StartCoroutine(KnockbackRoutine(startWorld, targetWorld, duration));
    }

    private IEnumerator KnockbackRoutine(Vector3 startWorld, Vector3 targetWorld, float duration)
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Ease out quad
            float easeT = 1f - (1f - t) * (1f - t);
            transform.position = Vector3.Lerp(startWorld, targetWorld, easeT);
            yield return null;
        }
        transform.position = targetWorld;

        IsMoving = false;
        _moveCoroutine = null;

        FinishMoveVisual();
        VisionSystem.Instance.UpdateVision(_player.GridPosition);
    }

    private void OnDisable()
    {
        if (_moveCoroutine != null)
        {
            StopCoroutine(_moveCoroutine);
            _moveCoroutine = null;
        }
        IsMoving = false;
        ResetHopVisual();
        OnMoveFinished?.Invoke();
        OnMoveSpeedChanged?.Invoke(1f);
    }

    private void OnValidate()
    {
        minMoveActionDelay = Mathf.Max(0.0005f, minMoveActionDelay);
        minMoveDuration = Mathf.Max(0.0001f, minMoveDuration);
        speedBonusMinMoveDuration = Mathf.Max(0.0001f, speedBonusMinMoveDuration);
        actionDelayReductionPerMoveSpeed = Mathf.Max(0f, actionDelayReductionPerMoveSpeed);

        if (levelMoveActionDelays == null || levelMoveActionDelays.Length == 0)
            return;

        for (int i = 0; i < levelMoveActionDelays.Length; i++)
            levelMoveActionDelays[i] = Mathf.Max(minMoveActionDelay, levelMoveActionDelays[i]);
    }
}
