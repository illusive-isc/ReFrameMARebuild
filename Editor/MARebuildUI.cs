using UnityEditor;
using UnityEngine;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>Inspector の部品。</summary>
    internal static class MARebuildUI
    {
        const float SelectWidth = 44f;
        static GUIStyle wrap, bold, mini, fold, foldBold;

        internal static GUIStyle Wrap => wrap ?? (wrap = new GUIStyle(EditorStyles.label) { wordWrap = true, richText = true });
        static GUIStyle Bold => bold ?? (bold = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true });
        static GUIStyle Mini => mini ?? (mini = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true, richText = true });
        static GUIStyle Fold => fold ?? (fold = new GUIStyle(EditorStyles.foldout) { wordWrap = true });
        static GUIStyle FoldBold => foldBold ?? (foldBold = new GUIStyle(Fold) { fontStyle = FontStyle.Bold });

        internal static void Text(string s, float indent = 0) => Draw(s, Wrap, indent);
        internal static void Title(string s, float indent = 0) => Draw(s, Bold, indent);
        internal static void Small(string s, float indent = 0) => Draw(s, Mini, indent);

        static void Draw(string s, GUIStyle style, float indent)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (indent > 0) GUILayout.Space(indent);
                GUILayout.Label(s, style, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
            }
        }

        /// <summary>同じ幅のボタンを 2 つ並べる。</summary>
        internal static int Pair(string a, bool aOn, string b, bool bOn)
        {
            var h = EditorGUIUtility.singleLineHeight + 6;
            var stack = EditorGUIUtility.currentViewWidth < 260;
            var r = EditorGUILayout.GetControlRect(false, stack ? h * 2 + 2 : h);
            var w = stack ? r.width : (r.width - 4) / 2;
            var hit = -1;
            using (new EditorGUI.DisabledScope(!aOn))
                if (GUI.Button(new Rect(r.x, r.y, w, h), a)) hit = 0;
            using (new EditorGUI.DisabledScope(!bOn))
                if (GUI.Button(stack ? new Rect(r.x, r.y + h + 2, w, h) : new Rect(r.x + w + 4, r.y, w, h), b)) hit = 1;
            return hit;
        }

        /// <summary>select があれば右端に「選ぶ」。</summary>
        internal static bool Foldout(bool open, string title, bool strong, GameObject select)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var c = new GUIContent(title);
                var r = GUILayoutUtility.GetRect(c, strong ? FoldBold : Fold, GUILayout.MinWidth(0), GUILayout.ExpandWidth(true));
                open = GUI.Toggle(r, open, c, strong ? FoldBold : Fold);
                if (select != null) Select(select);
            }
            return open;
        }

        internal static void Select(GameObject go)
        {
            if (!GUILayout.Button("選ぶ", GUILayout.Width(SelectWidth))) return;
            Selection.activeObject = go;
            EditorGUIUtility.PingObject(go);
        }
    }
}
