using UnityEngine;

public class TimeSystem : Singleton<TimeSystem>
{
    [SerializeField] private GameConfig config;

    public float TimeRemaining { get; private set; }
    public bool IsRunning { get; private set; }

    // 15층 보스전처럼 시간이 무한으로 설정된 상태. 타이머는 꺼져 있지만 게임이 멈춘 것은 아니다.
    public bool IsInfinite => float.IsPositiveInfinity(TimeRemaining);

    protected override void Awake()
    {
        base.Awake();
        TimeRemaining = config != null ? config.startTime : 60f;
    }

    public void StartTimer() => IsRunning = true;
    public void StopTimer() => IsRunning = false;

    public void ResetForNewFloor()
    {
        float baseTime = config != null ? config.startTime : 60f;
        // 시간 압박 챌린지 — 층 제한시간 단축
        if (config != null && ChallengeState.Has(ChallengeType.TimePressure))
            baseTime *= config.timePressureMultiplier;

        TimeRemaining = baseTime;
        IsRunning = false;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);
    }

    private void Update()
    {
        if (!IsRunning) 
            return;

        TimeRemaining -= Time.deltaTime;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);

        if (TimeRemaining <= 0f)
        {
            TimeRemaining = 0f;
            IsRunning = false;
            GameEvents.OnTimeUp?.Invoke();
        }
    }

    public void ConsumeTime(float seconds)
    {
        if (!IsRunning)
            return;

        TimeRemaining = Mathf.Max(0f, TimeRemaining - seconds);
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);

        if (TimeRemaining <= 0f)
        {
            IsRunning = false;
            GameEvents.OnTimeUp?.Invoke();
        }
    }

    // 적 처치 보너스 등 시간 추가
    public void AddTime(float seconds)
    {
        TimeRemaining += seconds;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);
    }

    // 남은 시간을 직접 설정 (정지 상태 유지)
    public void SetTime(float seconds)
    {
        TimeRemaining = seconds;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);
    }

    // 보스전 제한시간으로 설정하고 정지 — 연출 끝나면 StartTimer로 시작
    public void SetBossTime()
    {
        TimeRemaining = config != null ? config.bossStartTime : 120f;
        IsRunning = false;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);
    }

    // 시간을 무한으로 설정
    public void SetInfinite()
    {
        TimeRemaining = float.PositiveInfinity;
        GameEvents.OnTimeChanged?.Invoke(TimeRemaining);
        Debug.Log("[TimeSystem] 시간이 무한으로 설정되었습니다.");
    }
}
