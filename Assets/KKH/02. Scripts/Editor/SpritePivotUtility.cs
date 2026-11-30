using System.Collections.Generic;
using UnityEditor;
using UnityEditor.U2D.Sprites;
using UnityEngine;

public class SpritePivotUtility : EditorWindow
{
    private Vector2 pivot = new Vector2(0.5f, 0.3f);
    private bool includeSubfolders = true;
    private bool convertToSprite = true;
    private bool useSelection = true;
    private readonly List<Texture2D> manualTargets = new List<Texture2D>();
    private Vector2 targetScroll;

    private const float PreviewSize = 180f;

    [MenuItem("Tools/Pivot Utility/Open Pivot Utility")]
    public static void OpenWindow()
    {
        SpritePivotUtility window = GetWindow<SpritePivotUtility>("Sprite Pivot Utility");
        window.minSize = new Vector2(340f, 520f);
        window.Show();
    }

    private void OnEnable()
    {
        Selection.selectionChanged += Repaint;
    }

    private void OnDisable()
    {
        Selection.selectionChanged -= Repaint;
    }

    private void OnGUI()
    {
        List<Texture2D> targets = CollectTargets();

        DrawPreview(targets.Count > 0 ? targets[0] : null);
        EditorGUILayout.Space(6f);

        DrawPivotControls();
        EditorGUILayout.Space(6f);

        DrawTargetOptions(targets);
        EditorGUILayout.Space(8f);

        DrawApplyButton(targets);
    }

    // 선택된 첫 번째 텍스처 위에 현재 피벗 위치를 십자선으로 표시하고 클릭/드래그로 조절
    private void DrawPreview(Texture2D previewTex)
    {
        EditorGUILayout.LabelField("피벗 미리보기 (클릭 / 드래그로 조절)", EditorStyles.boldLabel);

        Rect outerRect = GUILayoutUtility.GetRect(PreviewSize, PreviewSize, GUILayout.ExpandWidth(true));
        float size = Mathf.Min(outerRect.width, PreviewSize);
        Rect boxRect = new Rect(outerRect.x + (outerRect.width - size) * 0.5f, outerRect.y, size, size);

        EditorGUI.DrawRect(boxRect, new Color(0.16f, 0.16f, 0.16f, 1f));

        Rect drawRect = boxRect;
        if (previewTex != null)
        {
            float aspect = (float)previewTex.width / Mathf.Max(1, previewTex.height);
            if (aspect >= 1f)
            {
                float h = size / aspect;
                drawRect = new Rect(boxRect.x, boxRect.y + (size - h) * 0.5f, size, h);
            }
            else
            {
                float w = size * aspect;
                drawRect = new Rect(boxRect.x + (size - w) * 0.5f, boxRect.y, w, size);
            }

            GUI.DrawTexture(drawRect, previewTex, ScaleMode.ScaleToFit, true);
        }
        else
        {
            GUI.Label(boxRect, "Project 창에서\n텍스처/폴더를 선택하세요", EditorStyles.centeredGreyMiniLabel);
        }

        // 프리뷰 내 클릭/드래그로 피벗 직접 지정
        Event e = Event.current;
        if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && drawRect.Contains(e.mousePosition))
        {
            float nx = Mathf.Clamp01((e.mousePosition.x - drawRect.x) / Mathf.Max(1f, drawRect.width));
            float ny = Mathf.Clamp01(1f - (e.mousePosition.y - drawRect.y) / Mathf.Max(1f, drawRect.height));
            pivot = new Vector2(Mathf.Round(nx * 100f) / 100f, Mathf.Round(ny * 100f) / 100f);
            e.Use();
            Repaint();
        }

        // 피벗 십자선 및 포인트 표시
        float px = drawRect.x + drawRect.width * pivot.x;
        float py = drawRect.y + drawRect.height * (1f - pivot.y);
        EditorGUI.DrawRect(new Rect(drawRect.x, py, drawRect.width, 1f), new Color(1f, 0.3f, 0.3f, 0.65f));
        EditorGUI.DrawRect(new Rect(px, drawRect.y, 1f, drawRect.height), new Color(1f, 0.3f, 0.3f, 0.65f));
        EditorGUI.DrawRect(new Rect(px - 3f, py - 3f, 6f, 6f), Color.red);
    }

    // 피벗 수치 슬라이더 및 프리셋 버튼
    private void DrawPivotControls()
    {
        EditorGUILayout.LabelField("피벗 설정", EditorStyles.boldLabel);

        pivot.x = EditorGUILayout.Slider("Pivot X", pivot.x, 0f, 1f);
        pivot.y = EditorGUILayout.Slider("Pivot Y", pivot.y, 0f, 1f);

        EditorGUILayout.Space(4f);
        EditorGUILayout.LabelField("빠른 프리셋", EditorStyles.miniBoldLabel);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Center (0.5, 0.5)"))
            pivot = new Vector2(0.5f, 0.5f);
        if (GUILayout.Button("Bottom (0.5, 0.0)"))
            pivot = new Vector2(0.5f, 0f);
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("캐릭터 (0.5, 0.3)"))
            pivot = new Vector2(0.5f, 0.3f);
        if (GUILayout.Button("캐릭터 (0.5, 0.4)"))
            pivot = new Vector2(0.5f, 0.4f);
        EditorGUILayout.EndHorizontal();
    }

    // 대상 선택 모드, 옵션, 드래그 앤 드롭 영역
    private void DrawTargetOptions(List<Texture2D> targets)
    {
        EditorGUILayout.LabelField("대상 및 옵션", EditorStyles.boldLabel);

        useSelection = EditorGUILayout.Toggle("Project 선택 자동 동기화", useSelection);
        if (useSelection)
            includeSubfolders = EditorGUILayout.Toggle("선택한 폴더 하위 포함", includeSubfolders);

        convertToSprite = EditorGUILayout.Toggle("일반 텍스처도 Sprite로 변환", convertToSprite);

        if (!useSelection)
        {
            DrawDropArea();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"등록된 대상: {manualTargets.Count}개", EditorStyles.miniLabel);
            if (GUILayout.Button("목록 비우기", GUILayout.Width(80f)))
                manualTargets.Clear();
            EditorGUILayout.EndHorizontal();
        }
        else
        {
            EditorGUILayout.LabelField($"선택된 대상: {targets.Count}개", EditorStyles.miniLabel);
        }

        if (targets.Count > 0)
        {
            targetScroll = EditorGUILayout.BeginScrollView(targetScroll, GUILayout.Height(72f));
            int showCount = Mathf.Min(targets.Count, 30);
            for (int i = 0; i < showCount; i++)
                EditorGUILayout.LabelField($"• {targets[i].name}", EditorStyles.miniLabel);
            if (targets.Count > showCount)
                EditorGUILayout.LabelField($"... 외 {targets.Count - showCount}개", EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();
        }
    }

    // 수동 모드에서 텍스처/폴더를 드래그 앤 드롭으로 추가
    private void DrawDropArea()
    {
        Rect dropRect = GUILayoutUtility.GetRect(0f, 36f, GUILayout.ExpandWidth(true));
        GUI.Box(dropRect, "여기에 텍스처 또는 폴더를 드래그 앤 드롭", EditorStyles.helpBox);

        Event e = Event.current;
        if (!dropRect.Contains(e.mousePosition))
            return;

        if (e.type == EventType.DragUpdated)
        {
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            e.Use();
        }
        else if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            HashSet<Texture2D> set = new HashSet<Texture2D>(manualTargets);
            foreach (Object obj in DragAndDrop.objectReferences)
                AddTexturesFromObject(obj, set, true);

            manualTargets.Clear();
            manualTargets.AddRange(set);
            e.Use();
            Repaint();
        }
    }

    // 피벗 일괄 적용 버튼
    private void DrawApplyButton(List<Texture2D> targets)
    {
        using (new EditorGUI.DisabledScope(targets.Count == 0))
        {
            string label = $"피벗 일괄 적용 ({pivot.x:0.00}, {pivot.y:0.00}) — {targets.Count}개";
            if (GUILayout.Button(label, GUILayout.Height(34f)))
                ApplyPivotToTargets(targets);
        }
    }

    // 현재 모드에 따라 적용 대상 Texture2D 목록 수집
    private List<Texture2D> CollectTargets()
    {
        if (!useSelection)
        {
            manualTargets.RemoveAll(t => t == null);
            return manualTargets;
        }

        HashSet<Texture2D> set = new HashSet<Texture2D>();
        foreach (Object obj in Selection.objects)
            AddTexturesFromObject(obj, set, includeSubfolders);

        return new List<Texture2D>(set);
    }

    // 단일 에셋 또는 폴더에서 Texture2D 추출
    private static void AddTexturesFromObject(Object obj, HashSet<Texture2D> result, bool searchFolders)
    {
        if (obj == null)
            return;

        if (obj is Texture2D tex)
        {
            result.Add(tex);
            return;
        }

        if (obj is Sprite sprite && sprite.texture != null)
        {
            result.Add(sprite.texture);
            return;
        }

        string path = AssetDatabase.GetAssetPath(obj);
        if (!searchFolders || string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path))
            return;

        string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { path });
        foreach (string guid in guids)
        {
            Texture2D found = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guid));
            if (found != null)
                result.Add(found);
        }
    }

    // 대상 텍스처들의 피벗을 일괄 변경하고 리임포트
    private void ApplyPivotToTargets(List<Texture2D> targets)
    {
        int appliedCount = 0;
        var factory = new SpriteDataProviderFactories();
        factory.Init();

        AssetDatabase.StartAssetEditing();
        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Texture2D tex = targets[i];
                EditorUtility.DisplayProgressBar("Sprite Pivot 적용 중", tex.name, (float)i / targets.Count);

                string assetPath = AssetDatabase.GetAssetPath(tex);
                TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (importer == null)
                    continue;

                if (importer.textureType != TextureImporterType.Sprite)
                {
                    if (!convertToSprite)
                        continue;
                    importer.textureType = TextureImporterType.Sprite;
                }

                if (importer.spriteImportMode == SpriteImportMode.Multiple)
                {
                    ISpriteEditorDataProvider dataProvider = factory.GetSpriteEditorDataProviderFromObject(importer);
                    dataProvider.InitSpriteEditorDataProvider();
                    SpriteRect[] rects = dataProvider.GetSpriteRects();
                    foreach (SpriteRect rect in rects)
                    {
                        rect.alignment = SpriteAlignment.Custom;
                        rect.pivot = pivot;
                    }
                    dataProvider.SetSpriteRects(rects);
                    dataProvider.Apply();
                }
                else
                {
                    TextureImporterSettings settings = new TextureImporterSettings();
                    importer.ReadTextureSettings(settings);
                    settings.spriteAlignment = (int)SpriteAlignment.Custom;
                    settings.spritePivot = pivot;
                    importer.SetTextureSettings(settings);
                }

                EditorUtility.SetDirty(importer);
                importer.SaveAndReimport();
                appliedCount++;
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            EditorUtility.ClearProgressBar();
        }

        AssetDatabase.Refresh();
        Debug.Log($"[SpritePivotUtility] 총 {appliedCount}개의 스프라이트 피벗을 ({pivot.x:0.00}, {pivot.y:0.00})로 변경했습니다.");
    }
}
