using UnityEngine;

// 플레이어가 Hazard 칸에 서 있는 동안 효과 주기적 재적용 (넉백/텔레포트 진입 포함)
public class HazardStandTicker : MonoBehaviour
{
    [Tooltip("재적용 간격(초)")]
    [SerializeField, Min(0.05f)] private float interval = 0.5f;

    private GridPlayer _player;
    private float _timer;

    private void Awake()
    {
        _player = GetComponent<GridPlayer>();
    }

    private void Update()
    {
        if (_player == null || _player.IsDead)
            return;

        // 타이머 정지(세이프룸 등) 중엔 멈춤, 무한 시간(15층 보스전)은 진행
        if (TimeSystem.Instance != null && !TimeSystem.Instance.IsRunning && !TimeSystem.Instance.IsInfinite)
            return;

        _timer -= Time.deltaTime;
        if (_timer > 0f)
            return;

        _timer = interval;
        HazardTerrainEffect.ApplyOnEnter(_player, _player.GridPosition);
    }
}
