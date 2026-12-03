using UnityEngine;

/// <summary>
/// 플레이어 발밑 그림자를 바닥에 고정합니다.
/// - 그림자가 Player의 자식이라 이동 점프(VisualHopOffset) 때 같이 떠오르던 문제를 막습니다.
/// - 좌우 반전(flipX) 시 그림자 가로 오프셋도 같이 뒤집어 항상 발밑에 오도록 맞춥니다.
/// - 점프 중에는 그림자를 살짝 줄여 높이감을 줍니다.
/// Player 아래에 "Shadow"라는 자식이 있으면 GridPlayerAnimationController가 자동으로 붙입니다.
/// </summary>
[DefaultExecutionOrder(1000)]
public class PlayerShadowFollower : MonoBehaviour
{
    private const string DefaultShadowName = "Shadow";

    [Tooltip("따라갈 플레이어. 비워두면 부모에서 찾습니다.")]
    [SerializeField] private GridPlayerMovement movement;

    [Tooltip("좌우 반전 기준이 되는 플레이어 SpriteRenderer. 비워두면 부모에서 찾습니다.")]
    [SerializeField] private SpriteRenderer playerRenderer;

    [Tooltip("플레이어 위치 기준 그림자 위치(월드 단위). 0,0이면 플레이어 피벗 바로 아래. flipX가 꺼진 상태 기준이며 반전되면 X가 자동으로 뒤집힙니다.")]
    [SerializeField] private Vector2 groundOffset = new Vector2(-0.06f, -0.53f);

    [Tooltip("좌우 반전 시 X 오프셋도 뒤집을지 여부.")]
    [SerializeField] private bool mirrorWithFlip = true;

    [Tooltip("점프 최고점에서 그림자 크기 배율. 1이면 크기 변화 없음.")]
    [Range(0.3f, 1f)]
    [SerializeField] private float scaleAtHopPeak = 0.85f;

    [Tooltip("scaleAtHopPeak가 적용되는 점프 높이(월드 단위).")]
    [Min(0.01f)]
    [SerializeField] private float hopHeightForMinScale = 0.15f;

    private Vector3 _baseLocalScale;

    public static PlayerShadowFollower EnsureFor(Transform player)
    {
        if (player == null) return null;

        Transform shadow = player.Find(DefaultShadowName);
        if (shadow == null) return null;

        PlayerShadowFollower follower = shadow.GetComponent<PlayerShadowFollower>();
        if (follower == null)
            follower = shadow.gameObject.AddComponent<PlayerShadowFollower>();
        return follower;
    }

    private void Awake()
    {
        if (movement == null) movement = GetComponentInParent<GridPlayerMovement>();
        if (playerRenderer == null && transform.parent != null)
            playerRenderer = transform.parent.GetComponent<SpriteRenderer>();

        _baseLocalScale = transform.localScale;
    }

    private void LateUpdate()
    {
        Transform player = transform.parent;
        if (player == null) return;

        Vector3 hop = movement != null ? movement.VisualHopOffset : Vector3.zero;
        Vector3 ground = player.position - hop;

        float x = groundOffset.x;
        // groundOffset은 flipX가 꺼진 상태 기준입니다.
        if (mirrorWithFlip && playerRenderer != null && playerRenderer.flipX)
            x = -x;

        transform.position = new Vector3(ground.x + x, ground.y + groundOffset.y, transform.position.z);

        float hopT = Mathf.Clamp01(hop.y / hopHeightForMinScale);
        transform.localScale = _baseLocalScale * Mathf.Lerp(1f, scaleAtHopPeak, hopT);
    }

    private void OnDisable()
    {
        transform.localScale = _baseLocalScale;
    }
}
