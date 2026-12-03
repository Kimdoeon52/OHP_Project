using System.Collections;
using UnityEngine;

namespace PrototypeRT
{
    /// <summary>
    /// UI 패널이 켜질 때(SetActive(true)) 팍 나타나지 않고 부드럽게 나타나게 하는 컴포넌트입니다.
    /// 게임 종료 확인창(ConfirmDialog)과 같은 연출: 0.14초 동안 투명→불투명 + 살짝 작은 크기→원래 크기.
    ///
    /// - 켜질 때만 연출하고 닫힐 때는 즉시 닫습니다(조작 반응이 느려지지 않게).
    /// - 화면 전체를 덮는(늘어난) 패널은 크기 변화 없이 페이드만 합니다(가장자리가 드러나지 않게).
    /// - 부모 패널이 같은 순간에 연출 중이면 자식은 따로 연출하지 않아 이중으로 커지지 않습니다.
    /// - 일시정지(timeScale 0) 중에도 동작하도록 unscaled 시간을 씁니다.
    ///
    /// 씬에 직접 붙여도 되고, 코드에서 UIPopIn.Attach(panel)로 붙여도 됩니다.
    /// </summary>
    [DisallowMultipleComponent]
    public class UIPopIn : MonoBehaviour
    {
        [Tooltip("나타나는 데 걸리는 시간(초).")]
        [SerializeField, Min(0f)] private float duration = 0.14f;

        [Tooltip("시작 크기 배율. 1이면 크기 변화 없이 페이드만 합니다.")]
        [SerializeField, Range(0.5f, 1f)] private float startScale = 0.95f;

        [Tooltip("끄면 크기 변화 없이 페이드만 합니다.")]
        [SerializeField] private bool animateScale = true;

        [Tooltip("크기 연출을 적용할 대상. 비우면 자기 자신입니다. 화면 전체 어둡게+가운데 카드 구조면 카드를 넣으면 배경은 페이드, 카드는 커지며 나타납니다.")]
        [SerializeField] private Transform scaleTarget;

        private CanvasGroup _group;
        private Vector3 _baseScale;
        private float _baseAlpha = 1f;
        private bool _scaleAllowed;
        private bool _captured;
        private Coroutine _routine;

        public bool IsPlaying => _routine != null;

        /// <summary>대상에 연출을 붙입니다. 이미 붙어 있으면 그대로 돌려줍니다. 대상이 null이면 아무 일도 하지 않습니다.</summary>
        public static UIPopIn Attach(GameObject target, bool animateScale = true, float startScale = 0.95f, Transform scaleTarget = null)
        {
            if (target == null)
                return null;

            UIPopIn pop = target.GetComponent<UIPopIn>();
            if (pop != null)
                return pop;

            // 대상이 켜져 있으면 AddComponent 즉시 OnEnable이 돌 수 있다. 옵션은 바로 뒤에 넣고 크기 연출 여부만 다시 계산한다.
            // (대상을 껐다 켜서 설정하면 패널의 다른 컴포넌트 OnEnable/OnDisable까지 불려 부작용이 생기므로 쓰지 않는다.)
            pop = target.AddComponent<UIPopIn>();
            pop.animateScale = animateScale;
            pop.startScale = startScale;
            pop.scaleTarget = scaleTarget;
            if (pop._captured)
                pop._baseScale = pop.ScaleTransform.localScale;
            pop.RefreshScaleAllowed();
            return pop;
        }

        private Transform ScaleTransform => scaleTarget != null ? scaleTarget : transform;

        private void RefreshScaleAllowed()
        {
            if (!_captured)
                return;

            RectTransform rect = ScaleTransform as RectTransform;
            bool stretched = rect != null && rect.anchorMin == Vector2.zero && rect.anchorMax == Vector2.one;
            _scaleAllowed = animateScale && !stretched && startScale < 1f;
        }

        private void Capture()
        {
            if (_captured)
                return;

            _group = GetComponent<CanvasGroup>();
            if (_group == null)
                _group = gameObject.AddComponent<CanvasGroup>();

            _baseAlpha = _group.alpha;
            _baseScale = ScaleTransform.localScale;
            _captured = true;

            // 화면 전체로 늘어난 패널(배경 등)은 크기를 바꾸면 가장자리가 비어 보이므로 페이드만 한다.
            RefreshScaleAllowed();
        }

        private void OnEnable()
        {
            Capture();

            if (duration <= 0f || IsParentPopPlaying())
            {
                Restore();
                return;
            }

            if (_routine != null)
                StopCoroutine(_routine);
            _routine = StartCoroutine(Play());
        }

        private void OnDisable()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }

            // 연출 도중 닫혀도 다음에 원래 크기/투명도에서 다시 시작하도록 되돌린다.
            Restore();
        }

        private IEnumerator Play()
        {
            float elapsed = 0f;
            Apply(0f);
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = 1f - (1f - t) * (1f - t) * (1f - t); // 빠르게 나타났다가 부드럽게 멈춘다
                Apply(eased);
                yield return null;
            }

            Restore();
            _routine = null;
        }

        private void Apply(float progress)
        {
            if (_group != null)
                _group.alpha = Mathf.Lerp(0f, _baseAlpha, progress);

            if (_scaleAllowed)
                ScaleTransform.localScale = _baseScale * Mathf.Lerp(startScale, 1f, progress);
        }

        private void Restore()
        {
            if (!_captured)
                return;

            if (_group != null)
                _group.alpha = _baseAlpha;

            if (_scaleAllowed)
                ScaleTransform.localScale = _baseScale;
        }

        // 부모 창이 같은 순간에 나타나는 중이면 자식까지 따로 연출하면 이중으로 흐려지고 커지므로 건너뛴다.
        private bool IsParentPopPlaying()
        {
            Transform parent = transform.parent;
            while (parent != null)
            {
                UIPopIn parentPop = parent.GetComponent<UIPopIn>();
                if (parentPop != null && parentPop.isActiveAndEnabled && parentPop.IsPlaying)
                    return true;

                parent = parent.parent;
            }

            return false;
        }
    }
}
