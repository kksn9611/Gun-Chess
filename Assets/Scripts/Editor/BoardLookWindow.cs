using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools > Units > Board Look: try out unit outline, map color, unit shading and surface while the game runs.
/// Changes are saved right away; one button returns to the original look.
/// </summary>
public class BoardLookWindow : EditorWindow
{
    private const string AssetPath = "Assets/Resources/" + BoardLook.ResourcePath + ".asset";

    private BoardLook look;
    private Vector2 scroll;

    [MenuItem("Tools/Units/Board Look")]
    private static void Open()
    {
        BoardLookWindow window = GetWindow<BoardLookWindow>("화면 설정");
        window.minSize = new Vector2(300, 420);
        window.Show();
    }

    private void OnEnable()
    {
        look = AssetDatabase.LoadAssetAtPath<BoardLook>(AssetPath);
        Undo.undoRedoPerformed += OnUndo;
    }

    private void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndo;
        BoardLookRenderer.ShowOriginal = false; // never leave the options hidden with the window closed
        RepaintViews();
    }

    private void OnUndo()
    {
        if (look != null) AssetDatabase.SaveAssetIfDirty(look);
        Repaint();
        RepaintViews();
    }

    // Drawing //

    private void OnGUI()
    {
        if (look == null) look = AssetDatabase.LoadAssetAtPath<BoardLook>(AssetPath);
        if (look == null)
        {
            EditorGUILayout.HelpBox($"설정 파일이 없습니다: {AssetPath}", MessageType.Error);
            return;
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUIUtility.labelWidth = 110;
        DrawTop();
        EditorGUI.BeginChangeCheck();
        BoardLook.Values values = DrawValues(look.current);
        if (EditorGUI.EndChangeCheck()) Apply(values, "Board Look");
        DrawSlots();
        EditorGUILayout.EndScrollView();
    }

    private void DrawTop()
    {
        EditorGUILayout.Space(4);
        if (GUILayout.Button("처음 모습으로 되돌리기", GUILayout.Height(30))) Apply(BoardLook.Off(look.current), "Reset Board Look");
        if (GUILayout.Button("추천값으로 모두 켜기")) Apply(BoardLook.Recommended, "Recommended Board Look");

        bool original = GUILayout.Toggle(BoardLookRenderer.ShowOriginal,
            BoardLookRenderer.ShowOriginal ? "처음 모습을 보는 중 (누르면 설정한 모습)" : "처음 모습과 비교", GUI.skin.button);
        if (original != BoardLookRenderer.ShowOriginal)
        {
            BoardLookRenderer.ShowOriginal = original;
            RepaintViews();
        }

        if (!EditorApplication.isPlaying && GUILayout.Button("유닛 테스트 화면 열기"))
        {
            EditorApplication.ExecuteMenuItem("Tools/Unit Test/Open and Play");
            GUIUtility.ExitGUI();
        }
    }

    private static BoardLook.Values DrawValues(BoardLook.Values v)
    {
        v.outline = Header("검은 외곽선", v.outline);
        using (new EditorGUI.DisabledScope(!v.outline))
        {
            v.outlineWidth = EditorGUILayout.Slider("굵기", v.outlineWidth, 0.2f, 3f);
            v.innerLines = EditorGUILayout.Toggle("몸 안쪽 선도", v.innerLines);
        }

        v.map = Header("맵 색 줄이기", v.map);
        using (new EditorGUI.DisabledScope(!v.map))
        {
            v.mapMute = Percent("강한 색 줄이기", v.mapMute);
            v.mapDarken = Percent("맵 어둡게", v.mapDarken);
        }

        v.shade = Header("위는 밝고 아래는 어둡게", v.shade);
        using (new EditorGUI.DisabledScope(!v.shade))
        {
            v.shadeTop = Percent("머리 쪽 밝게", v.shadeTop, 50);
            v.shadeBottom = Percent("발 쪽 어둡게", v.shadeBottom);
        }

        v.tone = Header("캐릭터 재질", v.tone);
        using (new EditorGUI.DisabledScope(!v.tone))
        {
            v.toneShadow = Percent("그림자 두 단계", v.toneShadow);
            v.toneShine = Percent("머리카락 윤기", v.toneShine);
            v.toneLift = Percent("어두운 옷 밝게", v.toneLift);
        }
        return v;
    }

    private static bool Header(string text, bool on)
    {
        EditorGUILayout.Space(10);
        return EditorGUILayout.ToggleLeft(text, on, EditorStyles.boldLabel);
    }

    private static float Percent(string label, float value, int max = 100)
    {
        int shown = Mathf.RoundToInt(value * 100);
        int edited = EditorGUILayout.IntSlider(label + " (%)", shown, 0, max);
        return edited == shown ? value : edited / 100f;
    }

    private void DrawSlots()
    {
        EditorGUILayout.Space(12);
        EditorGUILayout.LabelField("설정 저장 칸", EditorStyles.boldLabel);
        for (int i = 0; i < BoardLook.SlotCount; i++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField($"{i + 1}번" + (look.slotUsed[i] ? "" : " (비어 있음)"), GUILayout.Width(100));
                if (GUILayout.Button("저장")) SaveSlot(i);
                using (new EditorGUI.DisabledScope(!look.slotUsed[i]))
                    if (GUILayout.Button("불러오기")) Apply(look.slots[i], "Load Board Look");
            }
        }
    }

    // Saving //

    private void SaveSlot(int index)
    {
        Undo.RecordObject(look, "Save Board Look");
        look.slots[index] = look.current;
        look.slotUsed[index] = true;
        Save();
    }

    private void Apply(BoardLook.Values values, string undoName)
    {
        Undo.RecordObject(look, undoName);
        look.current = values;
        BoardLookRenderer.ShowOriginal = false; // show what was just changed
        Save();
    }

    private void Save()
    {
        EditorUtility.SetDirty(look);
        if (GUIUtility.hotControl == 0) AssetDatabase.SaveAssetIfDirty(look); // not on every step of a slider drag
        RepaintViews();
    }

    private void Update()
    {
        if (look != null && GUIUtility.hotControl == 0 && EditorUtility.IsDirty(look)) AssetDatabase.SaveAssetIfDirty(look);
    }

    private static void RepaintViews() => UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
}
