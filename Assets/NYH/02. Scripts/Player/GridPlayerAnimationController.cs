using System.Collections;
using UnityEngine;

/// <summary>
/// 플레이어 애니메이션 전용 컨트롤러.
/// 이동/공격/체력 로직이 Animator를 직접 알지 않도록 이벤트만 구독합니다.
/// 사용법:
/// 1. Player 오브젝트에 Animator와 이 컴포넌트를 붙인다.
/// 2. Animator Controller에 Attack, Move Trigger와 IsMoving Bool을 만든다.
/// 3. idleStateName/runStateName을 Animator의 실제 상태 이름과 맞춘다.
/// 피격/사망 전용 애니메이션은 없다. 피격은 PlayerDamageFeedback(깜빡임), 사망은 회색으로 멈춘 자세로 표현한다.
/// </summary>
[RequireComponent(typeof(Animator))]
[RequireComponent(typeof(SpriteRenderer))]
[RequireComponent(typeof(GridPlayer))]
public class GridPlayerAnimationController : MonoBehaviour
{
    [Header("Animator Parameters")]
    [Tooltip("공격 성공 시 사용하는 Trigger 이름.")]
    [SerializeField] private string attackTriggerName = "Attack";

    [Tooltip("이전 Move Trigger가 남아 있으면 겹쳐서 애니메이션이 꼬일 수 있어 이동 시작/종료 시 Reset만 한다.")]
    [SerializeField] private string moveTriggerName = "Move";

    [Tooltip("이동 중 true, 이동 종료 시 false가 되는 Bool 이름.")]
    [SerializeField] private string isMovingBoolName = "IsMoving";

    [Header("사망 표현")]
    [Tooltip("사망 시 플레이어 스프라이트에 적용할 색. 사망 애니메이션 대신 이 색으로 멈춘 자세를 보여준다.")]
    [SerializeField] private Color deathColor = new Color(0.45f, 0.45f, 0.45f, 1f);

    [Header("Animator States")]
    [Tooltip("기본 Base Layer는 0. 다른 레이어에서 애니메이션이 재생될 때만 바꾼다.")]
    [SerializeField] private int baseLayerIndex;

    [Tooltip("이동이 끝났을 때 즉시 재생할 Idle 상태 이름.")]
    [SerializeField] private string idleStateName = "warrior idle";

    [Tooltip("이동을 시작할 때 즉시 재생할 Run/Walk 상태 이름.")]
    [SerializeField] private string runStateName = "warrior run";

    [Tooltip("공격할 때 즉시 처음부터 재생할 Animator 상태 이름.")]
    [SerializeField] private string attackStateName = "warrior single swing1";

    [Header("Facing")]
    [Tooltip("원본 스프라이트가 오른쪽을 보고 있으면 true, 왼쪽을 보고 있으면 false.")]
    [SerializeField] private bool faceRightByDefault = true;

    [Header("공격 애니메이션 속도")]
    [Tooltip("공격 애니메이션 배속이 이 값보다 높아지지 않게 제한합니다.")]
    [SerializeField, Min(1f)] private float maxAttackAnimationSpeed = 12f;

    [Tooltip("공격 후 Animator speed를 기본값으로 되돌리기까지 기다리는 시간입니다.")]
    [SerializeField, Min(0.01f)] private float attackSpeedResetDelay = 0.25f;

    [Tooltip("공격 애니메이션이 너무 짧아져 아예 안 보이지 않도록 보장할 최소 재생 시간입니다.")]
    [SerializeField, Min(0.01f)] private float minAttackAnimationDuration = 0.08f;

    [Tooltip("컨트롤러에서 공격 클립 길이를 찾지 못했을 때 사용할 기본 길이입니다.")]
    [SerializeField, Min(0.01f)] private float attackClipLengthFallback = 1.1f;

    [Tooltip("공격 클립(AnimationClip) 이름. 상태 이름과 클립 이름이 달라도 길이를 정확히 찾기 위해 사용합니다.")]
    [SerializeField] private string attackClipName = "New_Player_Attack";

    [Tooltip("공격 모션을 시작할 정규화 시간. NewPlayer_Attack은 0프레임이 대기 자세라 1프레임(1/9)부터 시작해 반응을 빠르게 합니다.")]
    [SerializeField, Range(0f, 0.9f)] private float attackStartNormalized = 1f / 9f;

    [Tooltip("공격 모션이 화면에 보이는 최대 시간(초). 공격 간격이 길어도 모션은 이 시간 안에 끝나 굼떠 보이지 않습니다.")]
    [SerializeField, Min(0.05f)] private float maxAttackVisualDuration = 0.45f;

    [Header("Move Visual Readability")]
    [Tooltip("실제 이동 속도는 그대로 두고, 걷기/달리기 모션이 화면에 최소 이 시간만큼 보이게 합니다.")]
    [SerializeField, Min(0f)] private float minMoveAnimationVisibleTime = 0.12f;

    [Header("Jump Move (NewPlayer_Move: 0 준비 / 1 체공 / 2 착지 / 3 회복)")]
    // 이동 클립에서 각 자세가 보이는 위치(정규화 시간 0~1). 클립 키프레임 구성이 바뀌면 여기만 맞추면 된다.
    // 현재 New_Player_move: 0~1초 체공(Move_1), 1~1.083초 착지(Move_2), 전체 1.083초.
    // ※ 클립 길이는 화면에 보이는 시간과 무관하다. 자세는 이동 진행도로 고르므로 보이는 시간 = 한 칸 이동 시간(baseMoveDuration).
    [Tooltip("준비 자세를 표시할 클립 위치(정규화). 준비 프레임이 없으면 체공과 같은 값.")]
    [SerializeField, Range(0f, 1f)] private float moveTakeoffPoseNormalized = 0.43f;

    [Tooltip("체공 자세를 표시할 클립 위치(정규화).")]
    [SerializeField, Range(0f, 1f)] private float moveAirPoseNormalized = 0.43f;

    [Tooltip("착지 자세를 표시할 클립 위치(정규화).")]
    [SerializeField, Range(0f, 1f)] private float moveLandPoseNormalized = 0.96f;

    [Tooltip("멈출 때 Idle 전에 보여 줄 회복 자세 위치(정규화). 회복 프레임이 없으면 착지와 같은 값.")]
    [SerializeField, Range(0f, 1f)] private float moveRecoveryPoseNormalized = 0.96f;

    [Tooltip("이동 진행도가 이 값 전까지는 준비 자세. 0이면 바로 체공.")]
    [SerializeField, Range(0f, 1f)] private float moveTakeoffEndProgress = 0f;

    [Tooltip("이동 진행도가 이 값 전까지는 체공 자세, 이후 착지 자세. 체공을 길게 보이려면 키우세요.")]
    [SerializeField, Range(0f, 1f)] private float moveAirEndProgress = 0.85f;

    [Tooltip("회복 프레임을 보여 줄 시간(초). 0이면 바로 Idle.")]
    [SerializeField, Min(0f)] private float moveRecoveryDuration = 0.08f;

    [Header("고속 이동 연출")]
    [Tooltip("고속 이동(GridPlayerMovement.fastMoveVisualThreshold보다 빠른 이동)에서 한 사이클 중 체공 자세가 보이는 비율. 나머지는 착지 자세입니다.")]
    [SerializeField, Range(0.1f, 0.9f)] private float fastCycleAirRatio = 0.5f;

    private Animator _animator;
    private SpriteRenderer _spriteRenderer;
    private GridPlayer _player;
    private Coroutine _attackSpeedCoroutine;
    private Coroutine _moveFinishCoroutine;
    private bool _isDead;
    private bool _isFacingRight;
    private bool _isSubscribed;
    private bool _isMoveVisualActive;
    private bool _isAttackVisualActive;
    private float _cachedAttackClipLength = -1f;
    private int _currentJumpFrame = -1;
    private float _lastMoveStartedTime;
    private bool _fastCycleActive;    // 고속 이동 연출 중: 칸 단위가 아니라 시간 주기로 자세를 고른다
    private float _fastCycleElapsed;

    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _spriteRenderer = GetComponent<SpriteRenderer>();
        _player = GetComponent<GridPlayer>();
        _isFacingRight = faceRightByDefault;
        ApplyFacing();

        // 자식 "Shadow"가 점프 때 같이 뜨거나 좌우 반전 때 어긋나지 않도록 바닥 고정 컴포넌트를 붙입니다.
        PlayerShadowFollower.EnsureFor(transform);
    }

    private void OnEnable()
    {
        TrySubscribe();
    }

    private void Start()
    {
        TrySubscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
        if (_attackSpeedCoroutine != null)
        {
            StopCoroutine(_attackSpeedCoroutine);
            _attackSpeedCoroutine = null;
        }

        if (_moveFinishCoroutine != null)
        {
            StopCoroutine(_moveFinishCoroutine);
            _moveFinishCoroutine = null;
        }

        if (_animator != null)
            _animator.speed = 1f;

        _isMoveVisualActive = false;
        _isAttackVisualActive = false;
        _fastCycleActive = false;
    }

    private void OnDestroy()
    {
        Unsubscribe();
    }

    private void Update()
    {
        if (_isDead || !_isSubscribed || _player == null || _player.Movement == null) return;

        UpdateJumpFrame();

        if (!_isMoveVisualActive || _player.Movement.IsMoving) return;

        // 고속 연속 이동 중에는 이동 코루틴 사이 빈 프레임에 Idle로 빠지지 않게 유지한다.
        // 키 입력을 놓았거나 다음 칸이 벽이면 즉시 Idle로 돌려 걷기 모션이 남지 않게 한다.
        if (!_player.Movement.ShouldKeepMoveAnimationAfterMove())
            OnMoveFinished();
    }

    private void TrySubscribe()
    {
        if (_isSubscribed) return;

        if (_player == null)
            _player = GetComponent<GridPlayer>();

        if (_player == null || _player.Movement == null || _player.Combat == null || _player.Health == null)
            return;

        // GridPlayer.Awake 이후에만 구독해 컴포넌트 초기화 순서 문제를 피한다.
        _player.Movement.OnMoveSucceeded += OnMoveSucceeded;
        _player.Movement.OnMoveFinished += OnMoveFinished;
        _player.Movement.OnMoveSpeedChanged += OnMoveSpeedChanged;
        _player.Movement.OnMoveStepLanded += OnMoveStepLanded;
        _player.Combat.OnAttackPerformed += OnAttackPerformed;
        _player.Health.OnDied += OnDied;
        _isSubscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_isSubscribed || _player == null) return;

        _player.Movement.OnMoveSucceeded -= OnMoveSucceeded;
        _player.Movement.OnMoveFinished -= OnMoveFinished;
        _player.Movement.OnMoveSpeedChanged -= OnMoveSpeedChanged;
        _player.Movement.OnMoveStepLanded -= OnMoveStepLanded;
        _player.Combat.OnAttackPerformed -= OnAttackPerformed;
        _player.Health.OnDied -= OnDied;
        _isSubscribed = false;
    }

    private void OnMoveSucceeded(Vector2Int direction)
    {
        if (_isDead) return;

        // 직전 칸에서 이어지는 연속 이동인지 (멈춤 처리 대기 중이어도 아직 이동 연출 중이면 연속으로 본다)
        bool wasMoveVisualActive = _isMoveVisualActive;

        if (_moveFinishCoroutine != null)
        {
            StopCoroutine(_moveFinishCoroutine);
            _moveFinishCoroutine = null;
        }

        // 이동이 공격 모션을 끊는 경우(연속 이동 모드는 공격 직후 이동 가능) 공격 연출 상태를 정리한다.
        CancelAttackVisual();

        _lastMoveStartedTime = Time.time;
        UpdateHorizontalFacing(direction);
        ResetTriggerIfConfigured(moveTriggerName);
        SetBoolIfConfigured(isMovingBoolName, true);
        _isMoveVisualActive = true;

        // 한 칸 = 점프 한 번. 클립을 일정 속도로 흘리지 않고(그러면 체공이 1/3밖에 안 보임)
        // Animator를 멈춘 채 이동 진행도에 따라 프레임을 직접 고른다 → Update의 UpdateJumpFrame 참고.
        if (_animator != null)
            _animator.speed = 0f;

        if (_player.Movement.IsFastMoveVisual)
        {
            // 고속: 칸마다 자세를 처음(체공)부터 다시 고르면 착지 자세가 1프레임도 안 그려져
            // 다리를 든 체공 자세로 굳어 보인다. 연속 이동이면 사이클을 끊지 않고 이어간다.
            if (!(wasMoveVisualActive && _fastCycleActive))
            {
                _fastCycleActive = true;
                _fastCycleElapsed = 0f;
                _currentJumpFrame = -1;
                ShowJumpFrame(1);
            }
            return;
        }

        _fastCycleActive = false;
        _currentJumpFrame = -1;
        ShowJumpFrame(0);
    }

    // 이동 진행도 → 점프 프레임: [0, takeoffEnd) 준비 / [takeoffEnd, airEnd) 체공 / [airEnd, 1] 착지
    private void UpdateJumpFrame()
    {
        if (_isAttackVisualActive || !_isMoveVisualActive) return;
        if (_player == null || _player.Movement == null) return;

        if (_fastCycleActive)
        {
            // 고속 이동: 칸 경계와 무관하게 일정 주기로 체공 → 착지를 번갈아 보여준다.
            // 칸 사이 빈 프레임(IsMoving == false)에도 사이클을 계속 진행해 자세가 끊기지 않게 한다.
            float cycle = Mathf.Max(0.02f, _player.Movement.FastMoveVisualCycle);
            _fastCycleElapsed += Time.deltaTime;
            float phase = Mathf.Repeat(_fastCycleElapsed, cycle) / cycle;
            ShowJumpFrame(phase < fastCycleAirRatio ? 1 : 2);
            return;
        }

        if (!_player.Movement.IsMoving) return;

        float progress = _player.Movement.CurrentMoveProgress;
        int frame = progress < moveTakeoffEndProgress ? 0
                  : progress < moveAirEndProgress ? 1
                  : 2;
        ShowJumpFrame(frame);
    }

    private void ShowJumpFrame(int frame)
    {
        if (frame == _currentJumpFrame) return;
        if (!PlayStateAt(runStateName, GetMoveFrameNormalized(frame))) return;

        _currentJumpFrame = frame;
        if (_animator != null)
            _animator.speed = 0f;
    }

    // 0 준비 / 1 체공 / 2 착지 / 3 회복
    private float GetMoveFrameNormalized(int pose)
    {
        switch (pose)
        {
            case 0: return moveTakeoffPoseNormalized;
            case 1: return moveAirPoseNormalized;
            case 2: return moveLandPoseNormalized;
            default: return moveRecoveryPoseNormalized;
        }
    }

    // 연속 이동 중 한 칸 착지 — 다음 점프 전까지 착지 자세(2프레임)로 멈춰 둔다.
    private void OnMoveStepLanded()
    {
        if (_isDead || _isAttackVisualActive || !_isMoveVisualActive) return;

        // 고속 이동 연출 중에는 시간 주기가 자세를 정하므로 칸 착지마다 강제로 바꾸지 않는다.
        if (_fastCycleActive) return;

        // 2프레임(착지)으로 고정 — 다음 칸 시작 시 0프레임(준비)로 자연스럽게 이어진다.
        ShowJumpFrame(2);
    }

    private void OnMoveFinished()
    {
        // 벽/적 방향 입력처럼 실제 이동 없이 FinishMoveVisual만 호출된 경우는 무시한다.
        // (이걸 처리하면 회복/착지 프레임이 잠깐 재생돼 제자리에서 점프 모션이 깜빡였다.)
        if (!_isMoveVisualActive)
            return;

        if (_moveFinishCoroutine != null)
            return;

        float remainingVisibleTime = minMoveAnimationVisibleTime - (Time.time - _lastMoveStartedTime);
        _moveFinishCoroutine = StartCoroutine(FinishMoveVisualRoutine(Mathf.Max(0f, remainingVisibleTime)));
    }

    // 이동 종료: (최소 노출 시간 대기) → 회복 프레임(3프레임) 잠깐 → Idle.
    // 대기 없이 시작되면 첫 yield 전까지는 즉시 실행된다.
    private IEnumerator FinishMoveVisualRoutine(float delaySeconds)
    {
        if (delaySeconds > 0f)
        {
            yield return new WaitForSeconds(delaySeconds);
            if (!CanFinishMoveVisual())
            {
                _moveFinishCoroutine = null;
                yield break;
            }
        }

        ResetTriggerIfConfigured(moveTriggerName);
        SetBoolIfConfigured(isMovingBoolName, false);
        _isMoveVisualActive = false;
        _fastCycleActive = false;

        if (_isAttackVisualActive)
        {
            _moveFinishCoroutine = null;
            yield break;
        }

        _currentJumpFrame = -1;
        if (moveRecoveryDuration > 0f && PlayStateAt(runStateName, GetMoveFrameNormalized(3)))
        {
            if (_animator != null)
                _animator.speed = 0f;

            yield return new WaitForSeconds(moveRecoveryDuration);

            if (!CanFinishMoveVisual() || _isAttackVisualActive)
            {
                _moveFinishCoroutine = null;
                yield break;
            }
        }

        _moveFinishCoroutine = null;

        if (_animator != null)
            _animator.speed = 1f;

        PlayStateAt(idleStateName, 0f);
    }

    private bool CanFinishMoveVisual()
    {
        if (_isDead) return false;
        return _player == null || _player.Movement == null || !_player.Movement.IsMoving;
    }

    private void OnMoveSpeedChanged(float speedMultiplier)
    {
        // 점프 이동은 OnMoveSucceeded에서 이번 이동 시간(CurrentMoveDuration)에 맞춘 배속을 직접 적용한다.
        // 기존 걷기용 배속 이벤트는 점프 프레임 동기화를 깨뜨리므로 무시한다.
    }


    //최종 공격 성공시
    private void OnAttackPerformed(Vector2Int direction)
    {
        if (_isDead) return;

        GameEvents.OnAudioEventRequested?.Invoke(AudioEventId.PlayerAttack);
        UpdateHorizontalFacing(direction);
        _currentJumpFrame = -1;
        ApplyAttackAnimationSpeed();

        // 0프레임(대기 자세)은 건너뛰고 들어올리기부터 시작해 입력 직후 바로 휘두르는 느낌을 준다.
        if (!PlayStateAt(attackStateName, attackStartNormalized))
            SetTriggerIfConfigured(attackTriggerName);
    }

    private void CancelAttackVisual()
    {
        if (_attackSpeedCoroutine != null)
        {
            StopCoroutine(_attackSpeedCoroutine);
            _attackSpeedCoroutine = null;
        }
        _isAttackVisualActive = false;
    }

    private void OnDied()
    {
        if (_isDead) return;

        _isDead = true;
        _isMoveVisualActive = false;
        _fastCycleActive = false;
        _isAttackVisualActive = false;
        if (_attackSpeedCoroutine != null)
        {
            StopCoroutine(_attackSpeedCoroutine);
            _attackSpeedCoroutine = null;
        }

        if (_moveFinishCoroutine != null)
        {
            StopCoroutine(_moveFinishCoroutine);
            _moveFinishCoroutine = null;
        }

        ResetTriggerIfConfigured(attackTriggerName);
        ResetTriggerIfConfigured(moveTriggerName);
        SetBoolIfConfigured(isMovingBoolName, false);

        // 사망 애니메이션 대신 Idle 첫 프레임에서 멈추고 회색으로 칠한다.
        PlayStateAt(idleStateName, 0f);
        if (_animator != null)
            _animator.speed = 0f;

        ApplyDeathColor();
    }

    // 상태이상 색 갱신(PlayerStatusVisual.Refresh) 등이 사망 후에 색을 덮어쓸 수 있어 매 프레임 회색을 유지한다.
    private void LateUpdate()
    {
        if (_isDead)
            ApplyDeathColor();
    }

    private void ApplyDeathColor()
    {
        if (_spriteRenderer != null && _spriteRenderer.color != deathColor)
            _spriteRenderer.color = deathColor;
    }

    private void UpdateHorizontalFacing(Vector2Int direction)
    {
        if (direction.x == 0) return;

        _isFacingRight = direction.x > 0;
        ApplyFacing();
    }

    private void ApplyFacing()
    {
        // 원본 스프라이트가 오른쪽을 본다면 반대로 flipX만 뒤집어 좌우 리소스 중복을 줄인다.
        _spriteRenderer.flipX = faceRightByDefault ? !_isFacingRight : _isFacingRight;
    }

    private void ApplyAttackAnimationSpeed()
    {
        if (_animator == null) return;

        if (_attackSpeedCoroutine != null)
            StopCoroutine(_attackSpeedCoroutine);

        float targetDuration = GetAttackAnimationTargetDuration();
        _isAttackVisualActive = true;
        _animator.speed = GetAttackAnimationSpeed(targetDuration);
        _attackSpeedCoroutine = StartCoroutine(RestoreAnimatorSpeedAfterAttack(targetDuration));
    }

    private IEnumerator RestoreAnimatorSpeedAfterAttack(float delaySeconds)
    {
        yield return new WaitForSeconds(delaySeconds);

        _isAttackVisualActive = false;
        _attackSpeedCoroutine = null;

        if (_animator == null || _isDead)
            yield break;

        // 이동 연출이 진행 중이면 이동 쪽이 배속/상태를 관리하므로 건드리지 않는다.
        bool isMoving = _isMoveVisualActive || (_player != null && _player.Movement != null && _player.Movement.IsMoving);
        if (isMoving)
            yield break;

        // 공격 클립이 Loop라서 그대로 두면 다시 휘두르므로 직접 Idle로 돌린다.
        _animator.speed = 1f;
        PlayStateAt(idleStateName, 0f);
    }

    private float GetAttackAnimationSpeed(float targetDuration)
    {
        // 시작 프레임을 건너뛴 만큼 실제 재생 구간이 짧아진다.
        float playLength = GetAttackClipLength() * (1f - attackStartNormalized);
        float safeDuration = Mathf.Max(0.01f, targetDuration);
        float speed = playLength / safeDuration;
        return Mathf.Clamp(speed, 1f, maxAttackAnimationSpeed);
    }

    private float GetAttackAnimationTargetDuration()
    {
        float actionInterval = _player != null && _player.Combat != null
            ? _player.Combat.GetMeleeActionInterval()
            : attackSpeedResetDelay;

        // 공격 간격이 길어도 모션은 maxAttackVisualDuration 안에 끝내 굼떠 보이지 않게 한다.
        // 공격속도가 빨라 간격이 더 짧으면 그 간격에 맞춰 빨라진다.
        float duration = Mathf.Min(actionInterval, maxAttackVisualDuration);
        return Mathf.Max(minAttackAnimationDuration, duration);
    }

    private float GetAttackClipLength()
    {
        if (_cachedAttackClipLength > 0f)
            return _cachedAttackClipLength;

        _cachedAttackClipLength = FindClipLength(attackClipName, attackStateName, attackClipLengthFallback);
        return _cachedAttackClipLength;
    }

    // 상태 이름과 클립 이름이 다를 수 있으므로(예: 상태 "warrior single swing1" / 클립 "New_Player_Attack")
    // 클립 이름 → 상태 이름 순서로 찾고, 없으면 fallback을 쓴다.
    private float FindClipLength(string clipName, string stateName, float fallback)
    {
        if (_animator == null || _animator.runtimeAnimatorController == null)
            return fallback;

        AnimationClip[] clips = _animator.runtimeAnimatorController.animationClips;
        foreach (string name in new[] { clipName, stateName })
        {
            if (string.IsNullOrEmpty(name)) continue;
            foreach (AnimationClip clip in clips)
            {
                if (clip != null && clip.name == name)
                    return Mathf.Max(0.01f, clip.length);
            }
        }

        return fallback;
    }

    private bool PlayStateAt(string stateName, float normalizedTime)
    {
        if (string.IsNullOrEmpty(stateName) || !CanUseAnimator())
            return false;

        int stateHash = Animator.StringToHash(stateName);
        if (!_animator.HasState(baseLayerIndex, stateHash))
            return false;

        _animator.Play(stateHash, baseLayerIndex, normalizedTime);
        return true;
    }

    private void SetTriggerIfConfigured(string triggerName)
    {
        if (string.IsNullOrEmpty(triggerName) || !CanUseAnimator() || !HasParameter(triggerName, AnimatorControllerParameterType.Trigger)) return;
        _animator.SetTrigger(triggerName);
    }

    private void ResetTriggerIfConfigured(string triggerName)
    {
        if (string.IsNullOrEmpty(triggerName) || !CanUseAnimator() || !HasParameter(triggerName, AnimatorControllerParameterType.Trigger)) return;
        _animator.ResetTrigger(triggerName);
    }

    private void SetBoolIfConfigured(string boolName, bool value)
    {
        if (string.IsNullOrEmpty(boolName) || !CanUseAnimator() || !HasParameter(boolName, AnimatorControllerParameterType.Bool)) return;
        _animator.SetBool(boolName, value);
    }

    private bool HasParameter(string parameterName, AnimatorControllerParameterType parameterType)
    {
        if (!CanUseAnimator()) return false;

        foreach (AnimatorControllerParameter parameter in _animator.parameters)
        {
            if (parameter.type == parameterType && parameter.name == parameterName)
                return true;
        }

        return false;
    }

    private bool CanUseAnimator()
    {
        // 씬 전환/사망 처리 중 비활성화된 Animator에 Play/Trigger를 보내면 Unity 경고가 발생한다.
        return _animator != null
            && _animator.runtimeAnimatorController != null
            && _animator.isActiveAndEnabled
            && _animator.gameObject.activeInHierarchy;
    }
}
