using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using Node = jp.illusive_isc.ReFrame.MARebuild.Editor.MARebuildRemoverTree.Node;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>チェックの一覧の画面。</summary>
    internal sealed class MARebuildRemoverView
    {
        const float RowH = 22, Indent = 16, BitW = 48, MotionW = 56;
        const int Limit = 256;

        GameObject avatar;
        string search = "";
        bool showNumbers;
        static readonly List<string> open = new List<string>();
        MARebuildRemoverTree tree;
        string message;
        System.Action repaint;
        static GUIStyle right, name, off, head;

        internal GameObject Avatar => avatar;

        internal static bool IsTarget(GameObject go) =>
            go != null && !EditorUtility.IsPersistent(go) && go.GetComponent<VRCAvatarDescriptor>() != null && go.GetComponent<MARebuildLayerOrder>() != null;

        internal void Use(GameObject go)
        {
            avatar = go;
            Reload();
            if (tree != null) tree.Reapply();
        }

        internal void Enable(System.Action onChange)
        {
            repaint += onChange;
            EditorApplication.hierarchyChanged += Reload;
            Undo.undoRedoPerformed += Reload;
        }

        internal void Disable(System.Action onChange)
        {
            EditorApplication.hierarchyChanged -= Reload;
            Undo.undoRedoPerformed -= Reload;
            repaint -= onChange;
        }

        void Reload()
        {
            tree = null;
            if (!EditorApplication.isPlayingOrWillChangePlaymode && IsTarget(avatar))
            {
                tree = new MARebuildRemoverTree(avatar);
                tree.Measure();
            }
            repaint?.Invoke();
        }

        /// <summary>一覧を出せるか。</summary>
        internal bool Ready()
        {
            Styles();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorGUILayout.HelpBox("Play 中は使えません。", MessageType.Info);
                return false;
            }
            if (Event.current.type == EventType.Layout && tree == null && IsTarget(avatar)) Reload();
            return tree != null && avatar != null;
        }

        internal void Draw()
        {
            Top();
            var words = search.Trim();
            if (words.Length > 0) Found(words);
            else foreach (var n in tree.Tops) Section(n);
        }

        void Top()
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                MARebuildUI.Title(avatar.name);
                var saved = tree.Full - tree.Used;
                var r = EditorGUILayout.GetControlRect(false, 20);
                EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.35f));
                var full = new Rect(r.x, r.y, r.width * Mathf.Clamp01(tree.Full / (float)Limit), r.height);
                EditorGUI.DrawRect(full, new Color(0.5f, 0.5f, 0.5f, 0.35f));
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width * Mathf.Clamp01(tree.Used / (float)Limit), r.height), tree.Used > Limit ? new Color(0.75f, 0.25f, 0.2f) : new Color(0.2f, 0.5f, 0.75f));
                GUI.Label(r, " 使用量 " + tree.Used + " / " + Limit + " bit" + (saved > 0 ? "　(" + saved + " bit 減)" : ""), EditorStyles.whiteLabel);
                MARebuildUI.Text(tree.RemovedParts + tree.RemovedMotions == 0
                    ? "チェックを外すと、アップロードするときに消えます。入れ直せば戻ります。"
                    : "外した物: 部品 " + tree.RemovedParts + "・モーション " + tree.RemovedMotions + "　(チェックを入れ直せば戻ります)");
                Numbers();
                using (new EditorGUI.DisabledScope(tree.Remover == null || tree.Remover.entries.Count == 0))
                    if (GUILayout.Button("全部元に戻す", GUILayout.Height(24))) tree.RestoreAll(null);
            }
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Warning);
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
        }

        /// <summary>番号で選ぶモーションは、数が減って区切りを越えると bit も減る。</summary>
        void Numbers()
        {
            if (tree.Numbers.Count == 0) return;
            showNumbers = EditorGUILayout.Foldout(showNumbers, "モーションの数と bit", true);
            if (!showNumbers) return;
            foreach (var (p, left, bits) in tree.Numbers)
            {
                var r = EditorGUILayout.GetControlRect(false, 18);
                GUI.Label(new Rect(r.x + 14, r.y, 82, r.height), p.Label);
                GUI.Label(new Rect(r.x + 94, r.y, 38, r.height), left + " 個", right);
                GUI.Label(new Rect(r.x + 132, r.y, 40, r.height), bits + " bit", right);
                if (bits <= 0) continue;
                var next = bits <= 2 ? 0 : MARebuildMotionBits.Capacity(bits - 1, p.Int);
                var rest = new Rect(r.x + 180, r.y, Mathf.Max(20, r.width - 180), r.height);
                var to = (next == 0 ? 0 : bits - 1) + " bit";
                var text = new GUIContent("あと " + (left - next) + " 個外すと " + to);
                if (EditorStyles.miniLabel.CalcSize(text).x > rest.width) text = new GUIContent("−" + (left - next) + "→" + to.Replace(" ", ""), text.text);
                GUI.Label(rest, text, EditorStyles.miniLabel);
            }
        }

        void Section(Node n)
        {
            EditorGUILayout.Space(4);
            var r = EditorGUILayout.GetControlRect(false, 26);
            EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.18f));
            var isOpen = !open.Contains("-" + n.Key);
            var allOff = tree.IsMarked(n);
            var canClear = n.Key != "closet";
            var x = r.xMax - 4;
            using (new EditorGUI.DisabledScope(!AnyMarked(n)))
                if (GUI.Button(new Rect(x -= 66, r.y + 3, 66, 20), "全部戻す")) tree.RestoreAll(n);
            if (canClear)
                using (new EditorGUI.DisabledScope(allOff))
                    if (GUI.Button(new Rect(x -= 70, r.y + 3, 66, 20), "全部外す")) tree.Set(n, false);
            var now = EditorGUI.Foldout(new Rect(r.x + 4, r.y, x - r.x - 8, r.height), isOpen, Label(n), true, head);
            if (now != isOpen) { if (now) open.Remove("-" + n.Key); else open.Add("-" + n.Key); }
            if (!now) return;
            if (n.Children.Count == 0) Row(n, 0, false);
            foreach (var c in n.Children) Rows(c, 0);
        }

        bool AnyMarked(Node n) => tree.IsMarked(n) || n.Children.Any(AnyMarked);

        void Rows(Node n, int depth)
        {
            var isOpen = open.Contains(n.Key);
            if (n.Children.Count > 0 && n.Motions == 0) isOpen = !open.Contains("-" + n.Key);
            Row(n, depth, isOpen);
            if (isOpen) foreach (var c in n.Children) Rows(c, depth + 1);
        }

        void Row(Node n, int depth, bool isOpen, string place = null)
        {
            var r = EditorGUILayout.GetControlRect(false, RowH);
            if (Event.current.type == EventType.Repaint && r.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(r, new Color(1, 1, 1, 0.06f));
            var isOff = tree.IsOff(n);
            var x = r.x + 4 + depth * Indent;
            if (n.Children.Count > 0 && place == null)
            {
                var now = EditorGUI.Foldout(new Rect(x, r.y, 14, r.height), isOpen, GUIContent.none, true);
                if (now != isOpen)
                {
                    var key = n.Motions == 0 ? "-" + n.Key : n.Key;
                    if (!open.Remove(key)) open.Add(key);
                }
            }
            x += 14;
            EditorGUI.showMixedValue = !isOff && AnyMarked(n);
            EditorGUI.BeginChangeCheck();
            EditorGUI.Toggle(new Rect(x, r.y + 2, 18, 18), !isOff);
            var hit = EditorGUI.EndChangeCheck();
            EditorGUI.showMixedValue = false;
            x += 20;
            var end = r.xMax - 4;
            if (n.Bits > 0) GUI.Label(new Rect(end - BitW, r.y, BitW, r.height), (isOff ? "−" : "") + n.Bits + " bit", right);
            end -= BitW;
            if (n.Motion != null)
            {
                var playing = MARebuildMotionPreview.Find(n.Motion) != null;
                if (GUI.Button(new Rect(r.xMax - 64, r.y + 2, 60, RowH - 4), playing ? "■ 停止" : "▶ 再生"))
                {
                    if (playing) MARebuildMotionPreview.Stop(n.Motion);
                    else message = MARebuildMotionPreview.Play(n.Motion, false);
                }
                end = r.xMax - 68;
            }
            else if (n.Motions > 0)
            {
                GUI.Label(new Rect(end - MotionW, r.y, MotionW, r.height), n.MotionsLeft + " / " + n.Motions, right);
                end -= MotionW;
            }
            var text = Label(n) + (n.Label != null && !n.Label.Contains(n.Name) ? "  <color=#8c8c8c>" + n.Name + "</color>" : "") + (place != null ? "  <color=#8c8c8c>" + place + "</color>" : "");
            if (GUI.Button(new Rect(x, r.y, Mathf.Max(20, end - x), r.height), new GUIContent(text, Label(n) + "\n" + n.Key.Replace("::", "/")), isOff ? off : name)) EditorGUIUtility.PingObject(n.T.gameObject);
            if (!hit) return;
            message = null;
            tree.Set(n, isOff);
            GUIUtility.ExitGUI();
        }

        void Found(string words)
        {
            var hits = tree.ByKey.Values.Where(n => n.Parent != null || n.Children.Count == 0)
                .Where(n => Has(n.Name, words) || Has(n.Label, words)).ToList();
            if (hits.Count == 0) MARebuildUI.Text("「" + words + "」は見つかりません。");
            foreach (var n in hits) Row(n, 0, false, n.Parent != null ? Label(n.Parent) + " の中" : "");
        }

        static bool Has(string s, string w) => s != null && s.IndexOf(w, System.StringComparison.OrdinalIgnoreCase) >= 0;
        static string Label(Node n) => n.Label ?? n.Name;

        static void Styles()
        {
            if (name != null) return;
            right = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
            name = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, richText = true, clipping = TextClipping.Clip };
            off = new GUIStyle(name);
            off.normal.textColor = off.hover.textColor = off.active.textColor = new Color(0.5f, 0.5f, 0.5f);
            head = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold, fontSize = 13, alignment = TextAnchor.MiddleLeft };
        }
    }

    /// <summary>「部品を選んで外す」プレハブの Inspector。</summary>
    [CustomEditor(typeof(MARebuildRemoverTool))]
    internal sealed class MARebuildRemoverToolEditor : UnityEditor.Editor
    {
        readonly MARebuildRemoverView view = new MARebuildRemoverView();

        void OnEnable() => view.Enable(Repaint);
        void OnDisable() => view.Disable(Repaint);
        public override bool RequiresConstantRepaint() => MARebuildMotionPreview.Items.Count > 0;

        public override void OnInspectorGUI()
        {
            var tool = (MARebuildRemoverTool)target;
            var d = tool.GetComponentInParent<VRCAvatarDescriptor>(true);
            if (d == null || !MARebuildRemoverView.IsTarget(d.gameObject))
            {
                EditorGUILayout.HelpBox(EditorUtility.IsPersistent(tool)
                    ? "シーンに置いたアバターの中で選ぶと、外す物の一覧が出ます。"
                    : "ReFrame MA Rebuild で組み直したアバターの中に入れてください。", MessageType.Info);
                return;
            }
            if (view.Avatar != d.gameObject) view.Use(d.gameObject);
            if (view.Ready()) view.Draw();
        }
    }

    [CustomEditor(typeof(MARebuildRemover))]
    internal sealed class MARebuildRemoverEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var r = (MARebuildRemover)target;
            MARebuildUI.Text(r.entries.Count == 0 ? "外した部品はありません。" : "外した所: " + string.Join("、", r.entries.Select(e => MARebuildLabels.Parts.TryGetValue(e.key, out var l) ? l : e.key.Replace("::", "/"))));
        }
    }
}
