using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>「Action への登録」と「Action の登録先」の Inspector。</summary>
    internal static class MARebuildActionView
    {
        internal const string SampleGuid = "3e479eeb9db24704a828bffb15406520";

        internal sealed class Info
        {
            public MARebuildActionEntry Entry;
            public int Index;
            public List<(string from, string to, string cond, bool inPlace)> Links = new List<(string, string, string, bool)>();
            public List<string> Added = new List<string>(), Replaced = new List<string>(), ContentOnly = new List<string>();
            public List<string> Removed = new List<string>(), RemovedT = new List<string>();
        }

        internal sealed class Result
        {
            public VRCAvatarDescriptor Avatar;
            public MARebuildActionHost Host;
            public string BaseLabel = "";
            public Object BaseAsset;
            public List<Info> Infos = new List<Info>();
        }

        internal static Result Collect(Component from)
        {
            var r = new Result { Avatar = from.GetComponentInParent<VRCAvatarDescriptor>(true) };
            if (r.Avatar == null) return r;
            r.Host = r.Avatar.GetComponentsInChildren<MARebuildActionHost>(true).FirstOrDefault(h => h.gameObject.activeInHierarchy)
                     ?? r.Avatar.GetComponentsInChildren<MARebuildActionHost>(true).FirstOrDefault();

            AnimatorController baseCtrl = null;
            var ma = r.Avatar.GetComponentsInChildren<ModularAvatarMergeAnimator>(true)
                .LastOrDefault(m => m.gameObject.activeInHierarchy && m.layerType == VRCAvatarDescriptor.AnimLayerType.Action && m.mergeAnimatorMode == MergeAnimatorMode.Replace);
            if (ma != null && ma.animator is AnimatorController mac) { baseCtrl = mac; r.BaseLabel = mac.name + " (" + PathOf(r.Avatar.transform, ma.transform) + " が入れる)"; }
            else
            {
                var l = r.Avatar.baseAnimationLayers.FirstOrDefault(x => x.type == VRCAvatarDescriptor.AnimLayerType.Action);
                if (!l.isDefault && l.animatorController is AnimatorController dc) { baseCtrl = dc; r.BaseLabel = dc.name + " (アバター記述子)"; }
                else
                {
                    baseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(AssetDatabase.GUIDToAssetPath(SampleGuid));
                    r.BaseLabel = "SDK の既定の Action (登録先が無いので既定に当たる)";
                }
            }
            r.BaseAsset = baseCtrl;

            var have = new HashSet<string>();
            if (baseCtrl != null)
            {
                var bl = (baseCtrl.layers.FirstOrDefault(x => x.name == "Action") ?? baseCtrl.layers.FirstOrDefault())?.stateMachine;
                if (bl != null) foreach (var (k, _) in States(bl, "")) have.Add(k);
            }

            var entries = r.Avatar.GetComponentsInChildren<MARebuildActionEntry>(true)
                .Select((e, i) => (e, i)).OrderBy(x => x.e.order).ThenBy(x => x.i).Select(x => x.e).ToList();
            var n = 0;
            foreach (var e in entries)
            {
                var info = new Info { Entry = e, Index = ++n };
                r.Infos.Add(info);
                var active = e.gameObject.activeInHierarchy && e.enabled;
                var pc = e.patch as AnimatorController;
                if (pc == null || pc.layers.Length == 0) continue;
                var sm = pc.layers[0].stateMachine;
                var replace = new HashSet<string>(e.replaceStates ?? new List<string>());
                var content = new HashSet<string>(e.replaceContentStates ?? new List<string>());
                var addedHere = new List<string>();
                foreach (var (key, st) in States(sm, ""))
                {
                    if (have.Contains(key))
                    {
                        if (replace.Contains(key)) { info.Replaced.Add(key); continue; }
                        if (content.Contains(key)) info.ContentOnly.Add(key);
                        foreach (var t in st.transitions)
                            info.Links.Add((key, Dest(t), Cond(t.conditions), t.name != null && t.name.StartsWith("~")));
                    }
                    else { info.Added.Add(key); addedHere.Add(key); }
                }
                foreach (var t in sm.anyStateTransitions)
                    info.Links.Add(("Any State", Dest(t), Cond(t.conditions), t.name != null && t.name.StartsWith("~")));
                info.Removed.AddRange(e.removeStates ?? new List<string>());
                info.RemovedT.AddRange(e.removeTransitions ?? new List<string>());
                if (!active) continue;
                foreach (var k in addedHere) have.Add(k);
                foreach (var k in info.Removed) have.Remove(k);
            }
            return r;
        }

        static IEnumerable<(string key, AnimatorState state)> States(AnimatorStateMachine sm, string prefix)
        {
            foreach (var c in sm.states) if (c.state != null) yield return (prefix + c.state.name, c.state);
            foreach (var c in sm.stateMachines)
                foreach (var x in States(c.stateMachine, prefix + c.stateMachine.name + "/")) yield return x;
        }

        static string Dest(AnimatorTransitionBase t) =>
            t.isExit ? "Exit" : t.destinationState != null ? t.destinationState.name : t.destinationStateMachine != null ? t.destinationStateMachine.name + " (サブ)" : "?";

        static string Cond(AnimatorCondition[] cs)
        {
            if (cs == null || cs.Length == 0) return "";
            return string.Join(" かつ ", cs.Select(c =>
            {
                var v = c.threshold.ToString("0.###", CultureInfo.InvariantCulture);
                switch (c.mode)
                {
                    case AnimatorConditionMode.If: return c.parameter;
                    case AnimatorConditionMode.IfNot: return "!" + c.parameter;
                    case AnimatorConditionMode.Equals: return c.parameter + " = " + v;
                    case AnimatorConditionMode.NotEqual: return c.parameter + " ≠ " + v;
                    case AnimatorConditionMode.Greater: return c.parameter + " > " + v;
                    case AnimatorConditionMode.Less: return c.parameter + " < " + v;
                    default: return c.parameter;
                }
            }));
        }

        internal static string PathOf(Transform root, Transform t)
        {
            var names = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) names.Insert(0, x.name);
            return string.Join("/", names);
        }

        static readonly Dictionary<int, bool> Open = new Dictionary<int, bool>();

        internal static string Summary(Info i)
        {
            var parts = new List<string>();
            if (i.Links.Count > 0) parts.Add("つなぐ遷移 " + i.Links.Count);
            if (i.Added.Count > 0) parts.Add("足す " + i.Added.Count);
            if (i.Replaced.Count > 0) parts.Add("置き換え " + i.Replaced.Count);
            if (i.ContentOnly.Count > 0) parts.Add("中身だけ " + i.ContentOnly.Count);
            if (i.Removed.Count + i.RemovedT.Count > 0) parts.Add("消す " + (i.Removed.Count + i.RemovedT.Count));
            if (i.Entry.writeDefaults >= 0) parts.Add("Write Defaults を " + (i.Entry.writeDefaults == 1 ? "ON" : "OFF") + " にそろえる");
            return parts.Count > 0 ? string.Join("・", parts) : "差し込む物なし";
        }

        internal static void DrawDetail(Info i)
        {
            if (i.Entry.writeDefaults >= 0)
                MARebuildUI.Text("Action の全部のステートの Write Defaults を " + (i.Entry.writeDefaults == 1 ? "ON" : "OFF") + " にそろえる (先に当てる)", 14);
            if (i.Links.Count > 0)
            {
                MARebuildUI.Title("つなぎ目 (Action にあるステートから出す遷移)", 14);
                foreach (var g in i.Links.GroupBy(l => l.from))
                {
                    MARebuildUI.Text(g.Key, 22);
                    foreach (var l in g)
                        MARebuildUI.Text("→ " + l.to + (l.cond.Length > 0 ? "   <color=#888888>(" + l.cond + ")</color>" : "") +
                                                   (l.inPlace ? "   <color=#C08000>その場で置き換え</color>" : ""), 34);
                }
            }
            Names("中身だけ置き換える (遷移は Action 側のまま)", i.ContentOnly);
            Names("置き換える (中身と出ていく遷移)", i.Replaced);
            Names("足すステート", i.Added);
            Names("消すステート", i.Removed);
            Names("消す遷移 (ステート|行き先|条件)", i.RemovedT);
        }

        static void Names(string title, List<string> names)
        {
            if (names.Count == 0) return;
            MARebuildUI.Title(title + " " + names.Count, 14);
            MARebuildUI.Text(string.Join("、", names), 22);
        }

        /// <summary>登録の一覧 (当てる順)。</summary>
        internal static void DrawList(Result r, Object self, bool openSelf)
        {
            if (r.Infos.Count == 0) { EditorGUILayout.HelpBox("アバターの中に「Action への登録」がありません。", MessageType.Info); return; }
            foreach (var i in r.Infos)
            {
                var e = i.Entry;
                var isSelf = e == self || e.gameObject == (self as Component)?.gameObject;
                var off = !(e.gameObject.activeInHierarchy && e.enabled);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    var id = e.GetInstanceID();
                    if (!Open.TryGetValue(id, out var open)) open = isSelf && openSelf;
                    var title = i.Index + ". " + (string.IsNullOrEmpty(e.entryName) ? e.name : e.entryName) + (isSelf ? "  (この部品)" : "") + (off ? "  [止めている]" : "");
                    Open[id] = open = MARebuildUI.Foldout(open, title, isSelf, isSelf ? null : e.gameObject);
                    MARebuildUI.Small(PathOf(r.Avatar.transform, e.transform), 14);
                    MARebuildUI.Small("<color=#888888>" + Summary(i) + "</color>", 14);
                    if (open) DrawDetail(i);
                }
            }
        }
    }

    [CustomEditor(typeof(MARebuildActionHost))]
    internal sealed class MARebuildActionHostEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var host = (MARebuildActionHost)target;
            var r = MARebuildActionView.Collect(host);
            EditorGUILayout.LabelField("Action の登録先", EditorStyles.boldLabel);
            if (r.Avatar == null)
            {
                EditorGUILayout.HelpBox("アバターの中に置くと、ここへ登録される部品が並びます。", MessageType.Info);
                return;
            }
            EditorGUILayout.LabelField("土台の Action: " + r.BaseLabel, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("登録はアバターの中から自動で集めます (部品を外せば一覧からも消えます)。上から順にビルドで当てます。", EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();
            MARebuildActionView.DrawList(r, host, true);
        }
    }

    [CustomEditor(typeof(MARebuildActionEntry))]
    [CanEditMultipleObjects]
    internal sealed class MARebuildActionEntryEditor : UnityEditor.Editor
    {
        static bool _raw;

        public override void OnInspectorGUI()
        {
            var e = (MARebuildActionEntry)target;
            var r = MARebuildActionView.Collect(e);
            MARebuildUI.Title("Action への登録: " + (string.IsNullOrEmpty(e.entryName) ? e.name : e.entryName));
            if (r.Avatar == null)
            {
                EditorGUILayout.HelpBox("アバターの中に置くと、登録先とつながりが出ます。", MessageType.Info);
            }
            else
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (r.Host != null)
                    {
                        MARebuildUI.Text("登録先: " + MARebuildActionView.PathOf(r.Avatar.transform, r.Host.transform));
                        MARebuildUI.Select(r.Host.gameObject);
                    }
                    else EditorGUILayout.LabelField("登録先: なし (" + r.BaseLabel + ")", EditorStyles.wordWrappedLabel);
                }
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("同じ Action への登録 (当てる順)", EditorStyles.boldLabel);
                MARebuildActionView.DrawList(r, e, true);
            }
            EditorGUILayout.Space();
            _raw = EditorGUILayout.Foldout(_raw, "中身 (作り直しで自動で入る値)", true);
            if (_raw)
            {
                EditorGUI.indentLevel++;
                DrawDefaultInspector();
                EditorGUI.indentLevel--;
            }
        }
    }
}
