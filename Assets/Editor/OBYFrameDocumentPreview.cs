#if UNITY_EDITOR_WIN && UNITY_6000_0_OR_NEWER && !UNITY_6000_1_OR_NEWER
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Unity 6000.0.39f1 的内置中文回退字体扩展图集时会尝试持久化 DontSave 纹理。
// 仅给框架 Markdown 预览和打包列表使用独立字体，不改共享 ScriptText 样式、导入器或游戏字体。
[InitializeOnLoad]
internal static class OBYFrameDocumentPreview
{
    private static readonly FieldInfo TextStyle = typeof(Editor).Assembly.GetType("UnityEditor.TextAssetInspector")
        ?.GetField("m_TextStyle", BindingFlags.Instance | BindingFlags.NonPublic);
    private const string FontKey = "OBYFrame.DocumentPreview.Font";
    private static Font previewFont;
    private static bool fontChecked;

    static OBYFrameDocumentPreview()
    {
        // 内置 Inspector 没有公开的样式接口。布局变化时保留 Unity 原生预览。
        if (TextStyle?.FieldType != typeof(GUIStyle)) return;
        Editor.finishedDefaultHeaderGUI += PreparePreview;
        AssemblyReloadEvents.beforeAssemblyReload += Unsubscribe;
        EditorApplication.quitting += Dispose;
    }

    private static void PreparePreview(Editor editor)
    {
        if (Event.current.type != EventType.Layout || editor.GetType() != TextStyle.DeclaringType) return;
        if (TextStyle.GetValue(editor) is GUIStyle current && previewFont != null && current.font == previewFont) return;
        string path = AssetDatabase.GetAssetPath(editor.target);
        if (!path.StartsWith("Assets/OBYFrameSkills/", StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return;

        if (GetChineseFont() == null) return;
        GUIStyle source = GUI.skin.FindStyle("ScriptText") ?? EditorStyles.wordWrappedLabel;
        TextStyle.SetValue(editor, new GUIStyle(source) { font = previewFont, fontSize = 13, wordWrap = true });
    }

    internal static Font GetChineseFont()
    {
        if (!fontChecked)
        {
            fontChecked = true;
            // TextCore 会跨脚本重载缓存 Font 的引用。在同一个编辑器会话复用实例，避免引用失效。
            int id = SessionState.GetInt(FontKey, 0);
            if (id != 0) previewFont = EditorUtility.InstanceIDToObject(id) as Font;
            if (previewFont == null)
            {
                previewFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 13);
                if (previewFont == null) return null;
                previewFont.hideFlags = HideFlags.HideAndDontSave;
                SessionState.SetInt(FontKey, previewFont.GetInstanceID());
            }
        }
        return previewFont != null && previewFont.HasCharacter('文') ? previewFont : null;
    }

    private static void Unsubscribe()
    {
        Editor.finishedDefaultHeaderGUI -= PreparePreview;
        AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
        EditorApplication.quitting -= Dispose;
    }

    private static void Dispose()
    {
        Unsubscribe();
        SessionState.EraseInt(FontKey);
        if (previewFont != null) UnityEngine.Object.DestroyImmediate(previewFont);
    }
}
#endif
