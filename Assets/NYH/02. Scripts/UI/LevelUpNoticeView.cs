using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 레벨업 시 "레벨업! N단계 특성 포인트 획득 (지금 남은 N단계 포인트: N)"을 화면 상단에 잠깐 띄우는 공지.
// 행동 실패 알림(PlayerNoticeView, 빨간 글씨 중앙)과 겹치지 않도록 위치/색을 따로 둔다.
// 한 번에 여러 레벨이 오르면 순서대로 하나씩 보여준다.
public class LevelUpNoticeView : PersistentSingleton<LevelUpNoticeView>
{
    [Tooltip("표시할 TMP 텍스트. 비워두면 런타임에 화면 상단 Canvas와 함께 생성한다.")]
    [SerializeField] private TextMeshProUGUI noticeText;

    [Tooltip("텍스트 색상")]
    [SerializeField] private Color noticeColor = new Color(1f, 0.85f, 0.3f);

    [Tooltip("텍스트 크기")]
    [SerializeField] private float fontSize = 44f;

    [Tooltip("화면 중앙 기준 세로 위치(px). 양수면 위쪽")]
    [SerializeField] private float verticalOffset = 220f;

    [Tooltip("완전히 보이는 시간(초)")]
    [SerializeField, Min(0.1f)] private float displayDuration = 2.5f;

    [Tooltip("사라지는 데 걸리는 시간(초)")]
    [SerializeField, Min(0f)] private float fadeDuration = 0.5f;

    private const int NoticeSortingOrder = 29990;

    private readonly Queue<string> _queue = new();
    private Coroutine _routine;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (Instance != null)
            return;

        GameObject root = new GameObject("LevelUpNoticeView");
        root.AddComponent<LevelUpNoticeView>();
    }

    protected override void Awake()
    {
        base.Awake();
        if (Instance != this)
            return;

        if (noticeText == null)
            noticeText = CreateRuntimeText();

        noticeText.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        PlayerLevelSystem.OnLevelUpNotice += HandleLevelUp;
    }

    private void OnDisable()
    {
        PlayerLevelSystem.OnLevelUpNotice -= HandleLevelUp;
    }

    private void HandleLevelUp(int reachedLevel, TraitTier? tier, int remainingPoints)
    {
        string message = LocalizationManager.GetOrDefault("msg_레벨업", "레벨업!");

        if (tier.HasValue)
        {
            int tierNumber = (int)tier.Value;
            string gained = LocalizationManager.GetOrDefault("msg_특성포인트획득", "{0}단계 특성 포인트 획득");
            message += " " + string.Format(gained, tierNumber);

            // 남은 포인트가 없으면 괄호 줄은 표시하지 않는다.
            if (remainingPoints > 0)
            {
                string remain = LocalizationManager.GetOrDefault("msg_남은특성포인트", "(지금 남은 {0}단계 포인트: {1})");
                message += "\n" + string.Format(remain, tierNumber, remainingPoints);
            }
        }

        _queue.Enqueue(message);
        if (_routine == null)
            _routine = StartCoroutine(PlayQueue());
    }

    private IEnumerator PlayQueue()
    {
        while (_queue.Count > 0)
        {
            noticeText.text = _queue.Dequeue();
            noticeText.alpha = 1f;
            noticeText.gameObject.SetActive(true);

            // 일시정지 메뉴 등 timeScale 영향 없이 정해진 시간만큼 보여준다.
            yield return new WaitForSecondsRealtime(displayDuration);

            float t = 0f;
            while (t < fadeDuration)
            {
                t += Time.unscaledDeltaTime;
                noticeText.alpha = 1f - Mathf.Clamp01(t / fadeDuration);
                yield return null;
            }

            noticeText.gameObject.SetActive(false);
        }

        _routine = null;
    }

    private TextMeshProUGUI CreateRuntimeText()
    {
        GameObject canvasObj = new GameObject("LevelUpNoticeCanvas");
        canvasObj.transform.SetParent(transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = NoticeSortingOrder;
        canvasObj.AddComponent<CanvasScaler>();

        GameObject textObj = new GameObject("LevelUpNoticeText");
        textObj.transform.SetParent(canvasObj.transform, false);

        TextMeshProUGUI text = textObj.AddComponent<TextMeshProUGUI>();
        text.alignment = TextAlignmentOptions.Center;
        text.fontSize = fontSize;
        text.color = noticeColor;
        text.raycastTarget = false;

        RectTransform rect = text.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, verticalOffset);
        rect.sizeDelta = new Vector2(1200f, 160f);

        return text;
    }
}
