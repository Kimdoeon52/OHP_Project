using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 플레이어 사망 순간의 스프라이트 연출을 담당합니다. PlayerDeathSequenceController가 호출합니다.
///
/// - PlayBurst  (체력 0)    : 좌우로 흔들리며 점점 빨라지고 커짐 → 하얗게 멈춤(히트스톱) → 조각으로 터짐 + 흰 연기
/// - PlayCrumble(시간 종료) : 돌처럼 회색으로 굳음 → 아래부터 한 줄씩 재가 되어 바람에 흩날림
///
/// 사망 시 GridPlayerAnimationController가 매 프레임 원본 스프라이트 색을 회색으로 덮어쓰므로,
/// 원본은 숨기고 똑같이 생긴 복제 스프라이트(proxy)로 연출합니다. 그림 리소스 없이 코드만으로 동작합니다.
/// 연출은 모두 unscaled 시간 기준입니다.
/// </summary>
public class PlayerDeathEffects : MonoBehaviour
{
    [Header("체력 0 - 흔들다 터지기")]
    [Tooltip("좌우로 흔들며 부풀어 오르는 시간(초)")]
    [SerializeField, Min(0.1f)] private float windupSeconds = 0.9f;

    [Tooltip("흔들기 시작/끝 속도(초당 왕복 횟수). 점점 빨라집니다.")]
    [SerializeField] private Vector2 shakeFrequency = new Vector2(3f, 14f);

    [Tooltip("흔들기 시작/끝 폭(스프라이트 크기 대비 비율)")]
    [SerializeField] private Vector2 shakeAmplitude = new Vector2(0.03f, 0.12f);

    [Tooltip("터지기 직전 최대 크기 배율")]
    [SerializeField, Min(1f)] private float maxSwellScale = 1.3f;

    [Tooltip("터지기 직전 하얗게 멈추는 시간(초)")]
    [SerializeField, Min(0f)] private float hitStopSeconds = 0.12f;

    [Tooltip("터질 때 카메라 흔들림 시간/세기")]
    [SerializeField] private Vector2 burstCameraShake = new Vector2(0.3f, 0.2f);

    [Tooltip("남는 흰 연기 개수")]
    [SerializeField, Min(0)] private int smokePuffCount = 10;

    [Header("시간 종료 - 굳어서 부서지기")]
    [Tooltip("돌처럼 굳는 시간(초)")]
    [SerializeField, Min(0.1f)] private float petrifySeconds = 0.8f;

    [Tooltip("굳은 뒤 색")]
    [SerializeField] private Color stoneColor = new Color(0.58f, 0.58f, 0.62f, 1f);

    [Tooltip("흩날리며 변하는 재 색")]
    [SerializeField] private Color ashColor = new Color(0.3f, 0.3f, 0.33f, 1f);

    [Tooltip("아래 줄부터 맨 윗줄까지 모두 부서지는 데 걸리는 시간(초)")]
    [SerializeField, Min(0.1f)] private float crumbleSeconds = 1.0f;

    [Tooltip("재가 날아가는 바람 방향")]
    [SerializeField] private Vector2 windDirection = new Vector2(1f, 0.6f);

    [Header("조각")]
    [Tooltip("조각 한 변의 대략적인 픽셀 크기. 작을수록 조각이 많아집니다.")]
    [SerializeField, Min(1)] private int pieceSizePixels = 4;

    [Tooltip("가로/세로 최대 조각 수")]
    [SerializeField, Min(2)] private int maxPiecesPerAxis = 8;

    private const float BurstSmokeLifetime = 1.8f;

    // 매 프레임 직접 움직이는 조각/연기 하나.
    private class Piece
    {
        public Transform transform;
        public SpriteRenderer renderer;
        public Vector3 velocity;
        public float angularVelocity;
        public float gravity;
        public float damping;
        public float releaseTime;   // 이 시각 전에는 제자리에서 대기(부서지기 순서용)
        public float lifetime;
        public float age;
        public Vector3 startScale;
        public float endScaleMultiplier;
        public Color startColor;
        public Color endColor;
        public bool done;
    }

    private readonly List<Piece> _pieces = new();
    private readonly List<Object> _spawned = new();

    private SpriteRenderer _source;
    private float _unit = 1f; // 스프라이트 크기 기준 길이. 속도/크기를 스프라이트 크기에 비례시킨다.

    private static Sprite _softCircleSprite;
    private static Sprite _whitePixelSprite;

    private void OnDestroy()
    {
        Cleanup();
    }

    // ───────────────────────────── 체력 0: 흔들다 터지기 ─────────────────────────────

    public IEnumerator PlayBurst(SpriteRenderer source)
    {
        if (source == null || source.sprite == null)
            yield break;

        SpriteRenderer proxy = CreateProxy(source, Color.white);
        SpriteRenderer flash = CreateFlashOverlay(proxy);
        Transform proxyTransform = proxy.transform;
        Vector3 basePosition = proxyTransform.position;
        Vector3 baseScale = proxyTransform.localScale;

        // 1) 좌우로 흔들며 점점 빨라지고 커진다. 흔들릴 때마다 하얗게 번쩍이고 번쩍임도 점점 잦아진다.
        float elapsed = 0f;
        float phase = 0f;
        while (elapsed < windupSeconds)
        {
            KeepSourceHidden();
            float dt = Time.unscaledDeltaTime;
            elapsed += dt;
            float t = Mathf.Clamp01(elapsed / windupSeconds);
            float eased = t * t;

            phase += dt * Mathf.Lerp(shakeFrequency.x, shakeFrequency.y, eased) * Mathf.PI * 2f;
            float amplitude = Mathf.Lerp(shakeAmplitude.x, shakeAmplitude.y, t) * _unit;
            float swell = Mathf.Lerp(1f, maxSwellScale, eased);
            float wobble = Mathf.Sin(phase);

            proxyTransform.position = basePosition + new Vector3(wobble * amplitude, 0f, 0f);
            // 흔들리는 방향으로 살짝 찌그러져 탄력감을 준다.
            proxyTransform.localScale = new Vector3(
                baseScale.x * swell * (1f + 0.06f * Mathf.Abs(wobble)),
                baseScale.y * swell * (1f - 0.04f * Mathf.Abs(wobble)),
                baseScale.z);

            // 흔들림 끝(좌/우 최대)마다 번쩍인다. 뒤로 갈수록 진해진다.
            float flashAmount = Mathf.Abs(wobble) > 0.85f ? Mathf.Lerp(0.35f, 0.9f, t) : 0f;
            SetFlash(proxy, flash, flashAmount, t);
            yield return null;
        }

        // 2) 히트스톱: 가장 커진 상태로 새하얗게 잠깐 멈춘다.
        proxyTransform.position = basePosition;
        proxyTransform.localScale = baseScale * maxSwellScale;
        SetFlash(proxy, flash, 1f, 1f);
        if (hitStopSeconds > 0f)
            yield return WaitRealtimeKeepingHidden(hitStopSeconds);

        // 3) 터짐: 조각이 사방으로 튀고, 섬광이 번지고, 카메라가 흔들린다.
        Vector3 center = proxy.bounds.center;
        SpawnShards(proxy, ShardMode.Burst);
        SpawnFlashRing(center);
        SpawnSmoke(center, smokePuffCount);
        proxy.enabled = false;
        if (flash != null) flash.enabled = false;

        if (CameraFollow.Instance != null)
            CameraFollow.Instance.Shake(burstCameraShake.x, burstCameraShake.y);

        // 4) 여운: 조각과 연기가 모두 사라질 때까지 진행한다.
        yield return RunPiecesUntilDone();
    }

    // ───────────────────────────── 시간 종료: 굳어서 부서지기 ─────────────────────────────

    public IEnumerator PlayCrumble(SpriteRenderer source)
    {
        if (source == null || source.sprite == null)
            yield break;

        SpriteRenderer proxy = CreateProxy(source, Color.white);
        Transform proxyTransform = proxy.transform;
        Vector3 basePosition = proxyTransform.position;

        // 1) 돌처럼 회색으로 굳는다. 끝무렵 미세하게 떨려 금이 가는 느낌을 준다.
        float elapsed = 0f;
        while (elapsed < petrifySeconds)
        {
            KeepSourceHidden();
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / petrifySeconds);
            proxy.color = Color.Lerp(Color.white, stoneColor, Mathf.SmoothStep(0f, 1f, t));

            float tremble = t > 0.6f ? (t - 0.6f) / 0.4f * 0.015f * _unit : 0f;
            proxyTransform.position = basePosition + new Vector3(Random.Range(-tremble, tremble), 0f, 0f);
            yield return null;
        }

        proxyTransform.position = basePosition;
        if (CameraFollow.Instance != null)
            CameraFollow.Instance.Shake(0.15f, 0.05f);

        // 2) 같은 모양의 돌 조각으로 바꾼 뒤, 아래 줄부터 차례로 재가 되어 날아간다.
        // 렌더러를 끄면 bounds가 비므로 먼저 위치를 계산한다.
        Bounds bounds = proxy.bounds;
        SpawnShards(proxy, ShardMode.Crumble);
        proxy.enabled = false;
        SpawnSmoke(bounds.center + Vector3.down * bounds.extents.y * 0.6f, Mathf.Max(3, smokePuffCount / 3), ashColor, 0.45f);

        yield return RunPiecesUntilDone();
    }

    // ───────────────────────────── 조각 만들기 ─────────────────────────────

    private enum ShardMode { Burst, Crumble }

    /// <summary>
    /// 복제 스프라이트를 격자로 잘라 같은 위치에 조각 스프라이트를 만든다.
    /// 텍스처를 자를 수 없는 경우(Tight 아틀라스 등)는 같은 격자의 흰 사각 조각으로 대신한다.
    /// </summary>
    private void SpawnShards(SpriteRenderer proxy, ShardMode mode)
    {
        Sprite sprite = proxy.sprite;
        Transform proxyTransform = proxy.transform;
        Vector3 center = proxy.bounds.center;
        float now = 0f; // RunPiecesUntilDone가 0부터 시간을 센다.

        bool canSlice = sprite != null && sprite.texture != null
                        && !(sprite.packed && sprite.packingMode == SpritePackingMode.Tight);

        Rect textureRect = canSlice ? sprite.textureRect : new Rect(0f, 0f, sprite.rect.width, sprite.rect.height);
        Vector2 rectOffset = canSlice ? sprite.textureRectOffset : Vector2.zero;
        float ppu = sprite.pixelsPerUnit;
        Vector2 pivot = sprite.pivot;

        int width = Mathf.Max(1, Mathf.RoundToInt(textureRect.width));
        int height = Mathf.Max(1, Mathf.RoundToInt(textureRect.height));
        int cols = Mathf.Clamp(Mathf.CeilToInt(width / (float)pieceSizePixels), 2, maxPiecesPerAxis);
        int rows = Mathf.Clamp(Mathf.CeilToInt(height / (float)pieceSizePixels), 2, maxPiecesPerAxis);
        int pieceW = Mathf.CeilToInt(width / (float)cols);
        int pieceH = Mathf.CeilToInt(height / (float)rows);

        Texture2D readable = canSlice && sprite.texture.isReadable ? sprite.texture : null;
        Vector2 wind = windDirection.sqrMagnitude > 0f ? windDirection.normalized : Vector2.right;

        int rowIndex = 0;
        for (int py = 0; py < height; py += pieceH, rowIndex++)
        {
            for (int px = 0; px < width; px += pieceW)
            {
                int w = Mathf.Min(pieceW, width - px);
                int h = Mathf.Min(pieceH, height - py);

                // 읽을 수 있는 텍스처면 완전히 투명한 조각은 건너뛴다.
                if (readable != null && IsFullyTransparent(readable, (int)textureRect.x + px, (int)textureRect.y + py, w, h))
                    continue;

                // 조각 중심의 로컬 좌표(스프라이트 피벗 기준, 유닛 단위)
                float localX = (rectOffset.x + px + w * 0.5f - pivot.x) / ppu;
                float localY = (rectOffset.y + py + h * 0.5f - pivot.y) / ppu;
                if (proxy.flipX) localX = -localX;
                if (proxy.flipY) localY = -localY;
                Vector3 worldPos = proxyTransform.TransformPoint(new Vector3(localX, localY, 0f));

                GameObject go = new GameObject("DeathShard");
                _spawned.Add(go);
                go.transform.SetPositionAndRotation(worldPos, proxyTransform.rotation);

                SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
                sr.sortingLayerID = proxy.sortingLayerID;
                sr.sortingOrder = proxy.sortingOrder + 1;
                sr.flipX = proxy.flipX;
                sr.flipY = proxy.flipY;

                if (canSlice)
                {
                    Rect pieceRect = new Rect(textureRect.x + px, textureRect.y + py, w, h);
                    Sprite pieceSprite = Sprite.Create(sprite.texture, pieceRect, new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
                    _spawned.Add(pieceSprite);
                    sr.sprite = pieceSprite;
                    sr.sharedMaterial = proxy.sharedMaterial;
                    go.transform.localScale = proxyTransform.lossyScale;
                }
                else
                {
                    sr.sprite = GetWhitePixelSprite();
                    go.transform.localScale = Vector3.Scale(proxyTransform.lossyScale, new Vector3(w / ppu, h / ppu, 1f));
                }

                Vector3 fromCenter = worldPos - center;
                Piece piece = new Piece
                {
                    transform = go.transform,
                    renderer = sr,
                    startScale = go.transform.localScale
                };

                if (mode == ShardMode.Burst)
                {
                    // 중심에서 바깥으로 튀고, 위로 살짝 솟았다가 떨어진다.
                    Vector2 dir = fromCenter.sqrMagnitude > 0.0001f ? (Vector2)fromCenter.normalized : Random.insideUnitCircle.normalized;
                    dir = (dir + Random.insideUnitCircle * 0.35f).normalized;
                    piece.velocity = (Vector3)(dir * Random.Range(2.2f, 4.5f) * _unit) + Vector3.up * Random.Range(0.8f, 2.0f) * _unit;
                    piece.angularVelocity = Random.Range(-720f, 720f);
                    piece.gravity = 9f * _unit;
                    piece.damping = 1.5f;
                    piece.releaseTime = now;
                    piece.lifetime = Random.Range(0.6f, 1.0f);
                    piece.endScaleMultiplier = 0.4f;
                    piece.startColor = Color.white;
                    piece.endColor = new Color(1f, 1f, 1f, 0f);
                }
                else
                {
                    // 아래 줄부터 순서대로 떨어져 나가 바람에 실려 위/옆으로 흩날린다.
                    float rowDelay = rows > 1 ? rowIndex / (float)(rows - 1) * crumbleSeconds : 0f;
                    piece.releaseTime = now + rowDelay + Random.Range(0f, 0.12f);
                    piece.velocity = (Vector3)(wind * Random.Range(0.6f, 1.6f) * _unit)
                                     + new Vector3(Random.Range(-0.2f, 0.2f), Random.Range(0.1f, 0.6f), 0f) * _unit;
                    piece.angularVelocity = Random.Range(-240f, 240f);
                    piece.gravity = -0.4f * _unit; // 음수: 재가 천천히 떠오른다
                    piece.damping = 0.6f;
                    piece.lifetime = Random.Range(0.9f, 1.4f);
                    piece.endScaleMultiplier = 0.2f;
                    piece.startColor = stoneColor;
                    piece.endColor = new Color(ashColor.r, ashColor.g, ashColor.b, 0f);
                }

                sr.color = piece.startColor;
                _pieces.Add(piece);
            }
        }
    }

    private static bool IsFullyTransparent(Texture2D texture, int x, int y, int w, int h)
    {
        try
        {
            Color[] pixels = texture.GetPixels(x, y, w, h);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a > 0.05f)
                    return false;
            }

            return true;
        }
        catch
        {
            // 압축 포맷 등으로 읽기에 실패하면 조각을 그대로 둔다(투명이면 어차피 안 보인다).
            return false;
        }
    }

    // ───────────────────────────── 연기/섬광 ─────────────────────────────

    private void SpawnSmoke(Vector3 center, int count)
    {
        SpawnSmoke(center, count, new Color(0.95f, 0.95f, 0.95f, 1f), 0.85f);
    }

    private void SpawnSmoke(Vector3 center, int count, Color color, float alpha)
    {
        for (int i = 0; i < count; i++)
        {
            GameObject go = new GameObject("DeathSmoke");
            _spawned.Add(go);
            Vector2 offset = Random.insideUnitCircle * 0.25f * _unit;
            go.transform.position = center + (Vector3)offset;
            go.transform.rotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetSoftCircleSprite();
            sr.sortingLayerID = _source != null ? _source.sortingLayerID : 0;
            sr.sortingOrder = (_source != null ? _source.sortingOrder : 0) + 2;

            float size = Random.Range(0.35f, 0.55f) * _unit;
            Vector2 drift = (offset.sqrMagnitude > 0.0001f ? offset.normalized : Random.insideUnitCircle.normalized) * Random.Range(0.3f, 0.7f);

            Piece piece = new Piece
            {
                transform = go.transform,
                renderer = sr,
                velocity = (Vector3)(drift * _unit) + Vector3.up * Random.Range(0.25f, 0.55f) * _unit,
                angularVelocity = Random.Range(-40f, 40f),
                gravity = 0f,
                damping = 1.8f,
                releaseTime = Random.Range(0f, 0.1f),
                lifetime = Random.Range(BurstSmokeLifetime * 0.7f, BurstSmokeLifetime),
                startScale = Vector3.one * size,
                endScaleMultiplier = Random.Range(2.0f, 2.8f),
                startColor = new Color(color.r, color.g, color.b, alpha),
                endColor = new Color(color.r, color.g, color.b, 0f)
            };

            go.transform.localScale = piece.startScale;
            sr.color = piece.startColor;
            _pieces.Add(piece);
        }
    }

    // 터지는 순간 퍼지는 하얀 원형 섬광
    private void SpawnFlashRing(Vector3 center)
    {
        GameObject go = new GameObject("DeathFlash");
        _spawned.Add(go);
        go.transform.position = center;

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetSoftCircleSprite();
        sr.sortingLayerID = _source != null ? _source.sortingLayerID : 0;
        sr.sortingOrder = (_source != null ? _source.sortingOrder : 0) + 3;

        Piece piece = new Piece
        {
            transform = go.transform,
            renderer = sr,
            lifetime = 0.22f,
            startScale = Vector3.one * 0.6f * _unit,
            endScaleMultiplier = 4f,
            startColor = Color.white,
            endColor = new Color(1f, 1f, 1f, 0f)
        };

        go.transform.localScale = piece.startScale;
        sr.color = piece.startColor;
        _pieces.Add(piece);
    }

    // ───────────────────────────── 업데이트 루프 ─────────────────────────────

    private IEnumerator RunPiecesUntilDone()
    {
        float time = 0f;
        bool anyAlive = true;

        while (anyAlive)
        {
            KeepSourceHidden();
            float dt = Time.unscaledDeltaTime;
            time += dt;
            anyAlive = false;

            foreach (Piece piece in _pieces)
            {
                if (piece.done || piece.transform == null)
                    continue;

                anyAlive = true;
                if (time < piece.releaseTime)
                    continue;

                piece.age += dt;
                float t = Mathf.Clamp01(piece.age / piece.lifetime);

                piece.velocity.y -= piece.gravity * dt;
                piece.velocity *= Mathf.Max(0f, 1f - piece.damping * dt);
                piece.transform.position += piece.velocity * dt;
                piece.transform.Rotate(0f, 0f, piece.angularVelocity * dt);
                piece.transform.localScale = piece.startScale * Mathf.Lerp(1f, piece.endScaleMultiplier, t);

                // 앞부분은 색을 유지하다가 뒤로 갈수록 빠르게 사라진다.
                piece.renderer.color = Color.Lerp(piece.startColor, piece.endColor, t * t);

                if (t >= 1f)
                {
                    piece.done = true;
                    piece.renderer.enabled = false;
                }
            }

            yield return null;
        }
    }

    // ───────────────────────────── 복제 스프라이트 / 번쩍임 ─────────────────────────────

    private SpriteRenderer CreateProxy(SpriteRenderer source, Color color)
    {
        Cleanup();
        _source = source;

        GameObject go = new GameObject("PlayerDeathProxy");
        _spawned.Add(go);
        go.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        go.transform.localScale = source.transform.lossyScale;

        SpriteRenderer proxy = go.AddComponent<SpriteRenderer>();
        proxy.sprite = source.sprite;
        proxy.flipX = source.flipX;
        proxy.flipY = source.flipY;
        proxy.sharedMaterial = source.sharedMaterial;
        proxy.sortingLayerID = source.sortingLayerID;
        proxy.sortingOrder = source.sortingOrder;
        proxy.color = color;

        Vector3 size = proxy.bounds.size;
        _unit = Mathf.Max(0.1f, Mathf.Max(size.x, size.y));

        source.enabled = false;
        return proxy;
    }

    /// <summary>
    /// 스프라이트 모양 그대로 새하얗게 덮는 오버레이. GUI/Text Shader는 텍스처의 알파만 쓰고 색은 정점 색을 써서
    /// 흰 실루엣을 만들 수 있다. 셰이더를 못 찾으면 null을 돌려주고 붉은 틴트로 대신 번쩍인다.
    /// </summary>
    private SpriteRenderer CreateFlashOverlay(SpriteRenderer proxy)
    {
        Shader shader = Shader.Find("GUI/Text Shader");
        if (shader == null)
            return null;

        Material material = new Material(shader);
        _spawned.Add(material);

        GameObject go = new GameObject("PlayerDeathFlash");
        _spawned.Add(go);
        go.transform.SetParent(proxy.transform, false);

        SpriteRenderer flash = go.AddComponent<SpriteRenderer>();
        flash.sprite = proxy.sprite;
        flash.flipX = proxy.flipX;
        flash.flipY = proxy.flipY;
        flash.sharedMaterial = material;
        flash.sortingLayerID = proxy.sortingLayerID;
        flash.sortingOrder = proxy.sortingOrder + 1;
        flash.color = new Color(1f, 1f, 1f, 0f);
        return flash;
    }

    private static void SetFlash(SpriteRenderer proxy, SpriteRenderer flash, float amount, float progress)
    {
        if (flash != null)
        {
            flash.color = new Color(1f, 1f, 1f, amount);
            // 점점 달아오르는 느낌으로 본체도 살짝 붉어진다.
            proxy.color = Color.Lerp(Color.white, new Color(1f, 0.6f, 0.6f), progress * 0.6f);
            return;
        }

        // 셰이더가 없을 때: 번쩍임 대신 붉은 틴트로 깜빡인다.
        Color hot = new Color(1f, 0.35f, 0.35f);
        proxy.color = amount > 0f ? hot : Color.Lerp(Color.white, new Color(1f, 0.7f, 0.7f), progress);
    }

    // 다른 시스템(시야 등)이 원본 렌더러를 다시 켜도 연출 중에는 숨겨둔다.
    private void KeepSourceHidden()
    {
        if (_source != null && _source.enabled)
            _source.enabled = false;
    }

    private IEnumerator WaitRealtimeKeepingHidden(float seconds)
    {
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            KeepSourceHidden();
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    private void Cleanup()
    {
        foreach (Object obj in _spawned)
        {
            if (obj != null)
                Destroy(obj);
        }

        _spawned.Clear();
        _pieces.Clear();
    }

    // ───────────────────────────── 런타임 생성 스프라이트 ─────────────────────────────

    // 픽셀 느낌을 살리려고 16x16, 4단계 알파로 만든 둥근 연기 스프라이트
    private static Sprite GetSoftCircleSprite()
    {
        if (_softCircleSprite != null)
            return _softCircleSprite;

        const int size = 16;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "RuntimeDeathSmokeTexture",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        float radius = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - radius;
                float dy = y + 0.5f - radius;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / radius;
                float a = Mathf.Clamp01(1f - d);
                a = Mathf.Ceil(a * 4f) / 4f; // 4단계로 계단화
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }

        texture.Apply();
        _softCircleSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return _softCircleSprite;
    }

    private static Sprite GetWhitePixelSprite()
    {
        if (_whitePixelSprite != null)
            return _whitePixelSprite;

        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            name = "RuntimeDeathPixelTexture",
            filterMode = FilterMode.Point
        };
        texture.SetPixel(0, 0, Color.white);
        texture.Apply();
        _whitePixelSprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        return _whitePixelSprite;
    }
}
