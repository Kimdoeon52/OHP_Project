using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PrototypeRT
{
    /// <summary>
    /// 확인창/상점 구매창처럼 "카드형 팝업"을 코드로 만들 때 쓰는 공용 도구입니다.
    /// 모든 팝업이 같은 판 스프라이트(PPanel)·색·버튼 모양을 쓰도록 여기서 한 번에 관리합니다.
    ///
    /// 핵심: 테두리 정보가 없는 작은 픽셀 판 스프라이트를 9-slice로 잘라 써서,
    /// 판 크기가 달라도 테두리 두께가 항상 같게 보이게 합니다.
    /// </summary>
    public static class PixelUiKit
    {
        // 픽셀 판 스프라이트의 9-slice 테두리(px)와 화면 배율. 배율 3이면 2px 테두리가 6 단위 두께로 보입니다.
        public const float SliceBorderPixels = 6f;
        public const float PixelScale = 3f;

        public static readonly Color DimColor = new Color(0f, 0f, 0f, 0.6f);
        public static readonly Color CardColor = new Color(0.85f, 0.85f, 0.69f, 1f);
        public static readonly Color TextColor = new Color(0.32f, 0.28f, 0.25f, 1f);
        public static readonly Color PrimaryButtonTint = new Color(0.42f, 0.30f, 0.24f, 1f);
        public static readonly Color PrimaryTextColor = new Color(0.98f, 0.94f, 0.82f, 1f);
        public static readonly Color WarningTextColor = new Color(0.69f, 0.23f, 0.18f, 1f);
        public static readonly Color GoldTextColor = new Color(0.55f, 0.37f, 0.02f, 1f);

        /// <summary>취소 등 보조 버튼 색. 카드보다 살짝 어둡게 해 판 위에서 구분되게 합니다.</summary>
        public static Color SecondaryButtonTint(Color cardColor)
        {
            return new Color(cardColor.r * 0.93f, cardColor.g * 0.93f, cardColor.b * 0.93f, cardColor.a);
        }

        /// <summary>테두리 정보가 없는 픽셀 판 스프라이트를 같은 텍스처로 9-slice 스프라이트로 다시 만든다.</summary>
        public static Sprite MakeSlicedSprite(Sprite source)
        {
            if (source == null)
                return null;

            if (source.border.sqrMagnitude > 0f)
                return source;

            Rect rect = source.packed ? source.textureRect : source.rect;
            float border = Mathf.Min(SliceBorderPixels, Mathf.Floor(Mathf.Min(rect.width, rect.height) * 0.5f) - 1f);
            Sprite sliced = Sprite.Create(source.texture, rect, new Vector2(0.5f, 0.5f), source.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            sliced.name = source.name + "_Sliced";
            return sliced;
        }

        public static Image AddPanelImage(GameObject target, Sprite sliced, Color color)
        {
            Image image = target.AddComponent<Image>();
            image.sprite = sliced;
            image.color = color;
            if (sliced != null)
            {
                image.type = Image.Type.Sliced;
                image.fillCenter = true;
                image.pixelsPerUnitMultiplier = 1f / PixelScale;
            }

            return image;
        }

        public static Button CreateButton(string name, Transform parent, Sprite sliced, Color tint, TMP_FontAsset font,
            float fontSize, Color labelColor, out TextMeshProUGUI label)
        {
            RectTransform rect = CreateRect(name, parent);
            Image image = AddPanelImage(rect.gameObject, sliced, tint);

            Button button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            // 판 색(Image.color)에 곱해지는 값. 마우스를 올리면 살짝, 누르면 조금 더 어두워진다.
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.9f, 0.9f, 0.9f, 1f);
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.06f;
            button.colors = colors;

            // 키보드 포커스 표시가 남지 않도록 내비게이션은 끈다(Enter/Esc는 창이 직접 처리).
            Navigation nav = button.navigation;
            nav.mode = Navigation.Mode.None;
            button.navigation = nav;

            label = CreateText("Label", rect, font, fontSize, labelColor);
            Stretch(label.rectTransform);
            return button;
        }

        public static TextMeshProUGUI CreateText(string name, Transform parent, TMP_FontAsset font, float size, Color color)
        {
            RectTransform rect = CreateRect(name, parent);
            TextMeshProUGUI text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null)
                text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            return text;
        }

        public static Image CreateDivider(Transform parent, Vector2 position, float width, Color textColor)
        {
            RectTransform rect = CreateRect("Divider", parent);
            Place(rect, position, new Vector2(width, 4f));
            Image image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(textColor.r, textColor.g, textColor.b, 0.35f);
            image.raycastTarget = false;
            return image;
        }

        public static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        public static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>anyUnderCanvas가 속한 최상위 Canvas를 찾는다. 팝업은 여기 맨 위에 올린다.</summary>
        public static Transform FindRootCanvas(Transform anyUnderCanvas)
        {
            Canvas canvas = anyUnderCanvas != null ? anyUnderCanvas.GetComponentInParent<Canvas>(true) : null;
            if (canvas == null)
                return null;

            return canvas.rootCanvas != null ? canvas.rootCanvas.transform : canvas.transform;
        }

        /// <summary>
        /// 화면 전체를 어둡게 덮어 뒤 UI 클릭을 막는 팝업 루트를 만든다(처음엔 꺼진 상태).
        /// </summary>
        public static RectTransform CreateDimRoot(string name, Transform rootCanvas)
        {
            RectTransform root = CreateRect(name, rootCanvas);
            Stretch(root);
            Image dim = root.gameObject.AddComponent<Image>();
            dim.color = DimColor;
            dim.raycastTarget = true;
            return root;
        }

        /// <summary>
        /// 툴팁 리치텍스트의 밝은 색(노랑/주황/하늘색)은 어두운 배경용이라 베이지 판에서 안 보인다.
        /// 같은 의미의 진한 색으로 바꿔 준다.
        /// </summary>
        public static string AdaptRichColorsForLightCard(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            return text
                .Replace("<color=yellow>", "<color=#9A6A00>")
                .Replace("<color=orange>", "<color=#B4501E>")
                .Replace("<color=#00ffff>", "<color=#1E7A8C>")
                .Replace("<color=#00FFFF>", "<color=#1E7A8C>")
                .Replace("<color=red>", "<color=#B03A2E>")
                .Replace("<color=green>", "<color=#3C7A2A>");
        }

        /// <summary>
        /// 씬에서 PPanel 판 스프라이트를 쓰는 Image를 찾아 그 스프라이트를 돌려준다(인스펙터 연결이 없을 때의 대체 경로).
        /// </summary>
        public static Sprite FindPanelSpriteInScene(string spriteName = "PPanel_0")
        {
            foreach (Image image in Object.FindObjectsByType<Image>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (image != null && image.sprite != null && image.sprite.name == spriteName)
                    return image.sprite;
            }

            return null;
        }
    }
}
