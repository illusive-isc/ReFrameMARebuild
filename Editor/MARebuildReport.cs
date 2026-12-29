using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>組み直しの報告。</summary>
    internal static class MARebuildReport
    {
        static void J(StringBuilder sb, object o)
        {
            switch (o)
            {
                case null: sb.Append("null"); return;
                case string s:
                    sb.Append('"');
                    foreach (var ch in s)
                    {
                        if (ch == '"') sb.Append("\\\"");
                        else if (ch == '\\') sb.Append("\\\\");
                        else if (ch == '\n') sb.Append("\\n");
                        else if (ch == '\r') sb.Append("\\r");
                        else if (ch == '\t') sb.Append("\\t");
                        else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                    }
                    sb.Append('"');
                    return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case float f:
                    if (float.IsNaN(f) || float.IsInfinity(f)) sb.Append("null");
                    else sb.Append(f.ToString("0.#####", CultureInfo.InvariantCulture));
                    return;
                case double d: sb.Append(d.ToString("0.#####", CultureInfo.InvariantCulture)); return;
                case IDictionary<string, object> dict:
                    sb.Append('{');
                    var first = true;
                    foreach (var kv in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        J(sb, kv.Key);
                        sb.Append(':');
                        J(sb, kv.Value);
                    }
                    sb.Append('}');
                    return;
                case IEnumerable e:
                    sb.Append('[');
                    var f2 = true;
                    foreach (var x in e)
                    {
                        if (!f2) sb.Append(',');
                        f2 = false;
                        J(sb, x);
                    }
                    sb.Append(']');
                    return;
            }
            J(sb, o.ToString());
        }

        static Dictionary<string, object> D(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (var i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        static string AssetOf(Object o)
        {
            if (o == null) return "";
            var p = AssetDatabase.GetAssetPath(o);
            return string.IsNullOrEmpty(p) ? "(作業中のコピー)" : p;
        }

        static string Short(Type t) => t == null ? "" : t.Name;

        static string Gen(MARebuildAvatarDef def, string slot) => MARebuildGuid.PathOf(MARebuildGuid.Make(def.Key, slot));

        static readonly string[] GestureNames = { "なし", "グー", "パー", "指さし", "ピース", "ロックンロール", "ハンドガン", "サムズアップ" };

        static IEnumerable<MARebuildUnit> Flatten(MARebuildUnit u)
        {
            yield return u;
            foreach (var c in u.Children)
            foreach (var x in Flatten(c))
                yield return x;
        }

        public static string BuildJson(MARebuildAvatarDef def)
        {
            var prefabPath = MARebuildGuid.PathOf(def.PrefabGuid);
            var fxPath = MARebuildGuid.PathOf(def.FxGuid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var fx = AssetDatabase.LoadAssetAtPath<AnimatorController>(fxPath);
            var plan = MARebuildPlan.Build(def, prefab, fx);
            try
            {
                return new Builder(def, prefab, fx, fxPath, plan).Run();
            }
            finally
            {
                foreach (var n in plan.MergedNodes)
                    if (n != null && !EditorUtility.IsPersistent(n)) Object.DestroyImmediate(n);
            }
        }

        sealed class Leaf
        {
            public AnimationClip Clip;
            public string Raw;
            public List<string> Conds;
        }

        sealed class Builder
        {
            readonly MARebuildAvatarDef def;
            readonly GameObject prefab;
            readonly VRCAvatarDescriptor desc;
            readonly AnimatorController fx;
            readonly string fxName;
            readonly MARebuildPlan plan;
            readonly Dictionary<string, string> objOwner = new Dictionary<string, string>();
            readonly Dictionary<string, string> strip = new Dictionary<string, string>();
            readonly Dictionary<string, VRCExpressionParameters.Parameter> ep;
            readonly Dictionary<string, List<(string path, VRCExpressionsMenu.Control.ControlType type, float value)>> items =
                new Dictionary<string, List<(string, VRCExpressionsMenu.Control.ControlType, float)>>();
            /// <summary>元の MainCtrlTree の中でクリップがあった場所。</summary>
            readonly Dictionary<AnimationClip, List<string>> origins = new Dictionary<AnimationClip, List<string>>();

            public Builder(MARebuildAvatarDef def, GameObject prefab, AnimatorController fx, string fxPath, MARebuildPlan plan)
            {
                this.def = def;
                this.prefab = prefab;
                this.fx = fx;
                this.plan = plan;
                desc = prefab.GetComponent<VRCAvatarDescriptor>();
                fxName = System.IO.Path.GetFileName(fxPath);
                foreach (var u in plan.AllUnits)
                foreach (var o in u.Objects)
                    objOwner[o] = u.Path;
                foreach (var r in def.ShapeRules) strip[r.Mesh + "|blendShape." + r.Shape] = "MA Shape Changer";
                foreach (var s in def.SyncRules)
                foreach (var t in s.Targets)
                foreach (var sh in s.Shapes)
                    strip[t + "|blendShape." + sh] = "MA Blendshape Sync (" + s.Source + " に合わせる)";
                ep = desc.expressionParameters.parameters.Where(p => !string.IsNullOrEmpty(p.name)).GroupBy(p => p.name).ToDictionary(g => g.Key, g => g.First());
                CollectItems(desc.expressionsMenu, "", new HashSet<VRCExpressionsMenu>());
                var main = fx.layers.First(l => l.name == def.MainLayer);
                foreach (var st in MARebuildAnim.StatesIn(main.stateMachine)) RawLeaves(st.motion, def.MainLayer + " › ステート「" + st.name + "」");
            }

            void CollectItems(VRCExpressionsMenu m, string trail, HashSet<VRCExpressionsMenu> seen)
            {
                if (m == null || !seen.Add(m)) return;
                foreach (var c in m.controls)
                {
                    var here = (trail.Length > 0 ? trail + " › " : "") + c.name.Replace("\n", " ");
                    void Add(string p)
                    {
                        if (string.IsNullOrEmpty(p)) return;
                        if (!items.TryGetValue(p, out var l)) items[p] = l = new List<(string, VRCExpressionsMenu.Control.ControlType, float)>();
                        l.Add((here, c.type, c.value));
                    }
                    if (c.parameter != null) Add(c.parameter.name);
                    if (c.subParameters != null)
                        foreach (var sp in c.subParameters)
                            if (sp != null) Add(sp.name);
                    if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu) CollectItems(c.subMenu, here, seen);
                }
            }

            void RawLeaves(Motion m, string trail)
            {
                if (m == null) return;
                if (m is AnimationClip c)
                {
                    if (!origins.TryGetValue(c, out var l)) origins[c] = l = new List<string>();
                    l.Add(trail);
                    return;
                }
                if (!(m is BlendTree bt)) return;
                trail += " › " + (string.IsNullOrEmpty(bt.name) ? "(名前なし)" : bt.name);
                var ch = bt.children;
                for (var i = 0; i < ch.Length; i++) RawLeaves(ch[i].motion, trail + " [" + Step(bt, ch[i], false) + "]");
            }

            bool IsBool(string p) => ep.TryGetValue(p, out var e) && e.valueType == VRCExpressionParameters.ValueType.Bool;

            static bool IsToggle(VRCExpressionsMenu.Control.ControlType t) =>
                t == VRCExpressionsMenu.Control.ControlType.Toggle || t == VRCExpressionsMenu.Control.ControlType.Button;

            static string ItemName(string path) => "「" + path + "」";

            /// <summary>p = v のときの説明 (メニュー項目の名前に直す)。</summary>
            string Eq(string p, float v)
            {
                if (p == def.SplitParameter) return v >= 0.5f ? "VR のとき" : "デスクトップのとき";
                if (p == "GestureLeft" || p == "GestureRight")
                {
                    var i = Mathf.RoundToInt(v);
                    return (p == "GestureLeft" ? "左手" : "右手") + "が" + (i >= 0 && i < GestureNames.Length ? GestureNames[i] : F(v));
                }
                if (items.TryGetValue(p, out var l))
                {
                    if (IsBool(p))
                    {
                        var on = l.Where(x => IsToggle(x.type)).ToList();
                        if (on.Count > 0) return string.Join(" / ", on.Select(x => ItemName(x.path)).Distinct()) + (v >= 0.5f ? " がオン" : " がオフ");
                    }
                    var hit = l.Where(x => IsToggle(x.type) && Mathf.Approximately(x.value, v)).ToList();
                    if (hit.Count > 0) return string.Join(" / ", hit.Select(x => ItemName(x.path)).Distinct()) + " がオン (" + p + " = " + F(v) + ")";
                    if (Mathf.Approximately(v, 0f) && l.Any(x => IsToggle(x.type))) return p + " = 0 (どの項目もオフ)";
                    var puppet = l.Where(x => !IsToggle(x.type) && x.type != VRCExpressionsMenu.Control.ControlType.SubMenu).ToList();
                    if (puppet.Count > 0) return string.Join(" / ", puppet.Select(x => ItemName(x.path)).Distinct()) + " の値が " + F(v);
                }
                return p + " = " + F(v);
            }

            string Cond(AnimatorCondition c)
            {
                switch (c.mode)
                {
                    case AnimatorConditionMode.If: return Eq(c.parameter, 1);
                    case AnimatorConditionMode.IfNot: return Eq(c.parameter, 0);
                    case AnimatorConditionMode.Equals: return Eq(c.parameter, c.threshold);
                    case AnimatorConditionMode.NotEqual: return c.parameter + " ≠ " + F(c.threshold);
                    case AnimatorConditionMode.Greater:
                        if (c.parameter == def.SplitParameter && c.threshold < 1) return "VR のとき";
                        if (IsBool(c.parameter) && c.threshold >= 0 && c.threshold < 1) return Eq(c.parameter, 1);
                        return c.parameter + " > " + F(c.threshold);
                    case AnimatorConditionMode.Less:
                        if (c.parameter == def.SplitParameter && c.threshold <= 1) return "デスクトップのとき";
                        if (IsBool(c.parameter) && c.threshold > 0 && c.threshold <= 1) return Eq(c.parameter, 0);
                        return c.parameter + " < " + F(c.threshold);
                }
                return c.parameter + " ?";
            }

            string CondText(IEnumerable<AnimatorCondition> cs)
            {
                var l = cs.Select(Cond).ToList();
                return l.Count == 0 ? "(条件なし)" : string.Join(" かつ ", l);
            }

            string Step(BlendTree bt, ChildMotion ch, bool human)
            {
                if (bt.blendType == BlendTreeType.Direct) return human ? ch.directBlendParameter + " の重みで" : "Direct " + ch.directBlendParameter;
                if (bt.blendType == BlendTreeType.Simple1D)
                {
                    if (bt.blendParameter == "Float1") return human ? null : "並列";
                    return human ? Eq(bt.blendParameter, ch.threshold) : bt.blendParameter + " = " + F(ch.threshold);
                }
                return bt.blendParameter + "/" + bt.blendParameterY + " (" + F(ch.position.x) + ", " + F(ch.position.y) + ")";
            }

            void Leaves(Motion m, string raw, List<string> conds, List<Leaf> into)
            {
                if (m == null) return;
                if (m is AnimationClip c)
                {
                    into.Add(new Leaf { Clip = c, Raw = raw, Conds = conds });
                    return;
                }
                if (!(m is BlendTree bt)) return;
                var ch = bt.children;
                for (var i = 0; i < ch.Length; i++)
                {
                    var h = Step(bt, ch[i], true);
                    var nc = h == null ? conds : conds.Concat(new[] { h }).ToList();
                    Leaves(ch[i].motion, raw + (raw.Length > 0 ? " › " : "") + Step(bt, ch[i], false), nc, into);
                }
            }

            string OwnerOfPath(string p)
            {
                foreach (var kv in objOwner)
                    if (p == kv.Key || p.StartsWith(kv.Key + "/"))
                        return kv.Value;
                return null;
            }

            object Binding(EditorCurveBinding b, string unitPath, AnimationClip clip)
            {
                var key = b.path + "|" + b.propertyName;
                var owner = OwnerOfPath(b.path);
                string target, mode;
                if (strip.TryGetValue(key, out var how))
                {
                    target = owner != null ? (owner == unitPath ? "この部品の物" : "部品 " + owner + " の物") : "部品にしていない物";
                    mode = "アニメーションから外し " + how + " で表す";
                }
                else if (owner == null)
                {
                    target = b.path.StartsWith("Armature") ? "骨 (動かさない)" : b.path.StartsWith("Advanced") ? "Advanced の物 (動かさない)" : "部品にしていない物";
                    mode = "絶対パス";
                }
                else if (owner == unitPath)
                {
                    target = "この部品の物";
                    mode = "相対パス (部品の下)";
                }
                else
                {
                    target = "ほかの部品 " + owner + " の物";
                    mode = "絶対パス (部品をまたぐ)";
                }
                var val = "";
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve != null && curve.length > 0)
                {
                    var vs = curve.keys.Select(k => k.value).Distinct().ToList();
                    val = vs.Count == 1 ? F(vs[0]) : F(vs.Min()) + "〜" + F(vs.Max()) + " (" + curve.length + " キー)";
                }
                else
                {
                    var rk = AnimationUtility.GetObjectReferenceCurve(clip, b);
                    if (rk != null && rk.Length > 0) val = string.Join(", ", rk.Select(k => k.value != null ? k.value.name : "None").Distinct());
                }
                var baseVal = "";
                if (curve != null && AnimationUtility.GetFloatValue(prefab, b, out var bv)) baseVal = F(bv);
                return D("path", b.path == "" ? "(ルート)" : b.path, "component", Short(b.type), "property", b.propertyName,
                    "value", val, "base", baseVal, "target", target, "mode", mode);
            }

            object ClipInfo(Leaf x, string unitPath)
            {
                var src = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(x.Clip));
                var copy = string.IsNullOrEmpty(src) ? null : Gen(def, "clip/" + src + "/" + x.Clip.name);
                return D("clip", x.Clip.name, "asset", AssetOf(x.Clip), "copy", copy,
                    "when", x.Conds.Count == 0 ? "(いつも)" : string.Join(" かつ ", x.Conds),
                    "where", x.Raw,
                    "origin", origins.TryGetValue(x.Clip, out var o) ? (object)o.Distinct().ToList() : new List<string>(),
                    "bindings", MARebuildAnim.BindingsOf(x.Clip).OrderBy(b => b.path).ThenBy(b => b.propertyName).Select(b => Binding(b, unitPath, x.Clip)).ToList());
            }

            static readonly HashSet<string> Builtin = new HashSet<string>
            {
                "VRMode", "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight", "Voice", "Grounded", "VelocityX", "VelocityY",
                "VelocityZ", "VelocityMagnitude", "AFK", "InStation", "Seated", "Upright", "AngularY", "Viseme", "IsLocal", "TrackingType", "MuteSelf",
                "IsOnFriendsList", "IsAnimatorEnabled", "Earmuffs", "ScaleModified", "ScaleFactor", "EyeHeightAsMeters", "EyeHeightAsPercent",
            };

            object ParamInfo(string p) => D("param", p,
                "type", ep.TryGetValue(p, out var e) ? e.valueType.ToString() : Builtin.Contains(p) ? "VRChat 組み込み" : "アニメーターの中だけ",
                "items", items.TryGetValue(p, out var l)
                    ? (object)l.Select(x => x.path + " (" + x.type + (IsToggle(x.type) ? " = " + F(x.value) : "") + ")").Distinct().ToList()
                    : new List<string>());

            object Branch(Motion b, string unitPath)
            {
                var leaves = new List<Leaf>();
                Leaves(b, "", new List<string>(), leaves);
                var ps = b is BlendTree ? MARebuildAnim.ParamsIn(b) : new HashSet<string>();
                return D("branch", b.name,
                    "location", fxName + " › " + def.MainLayer + " › " + b.name,
                    "params", ps.Where(p => p != "Float1").OrderBy(p => p).Select(ParamInfo).ToList(),
                    "clips", leaves.Select(x => ClipInfo(x, unitPath)).ToList());
            }

            public object FxLayer(AnimatorController c, string ctrlName, string layerName, string unitPath)
            {
                var layer = c.layers.FirstOrDefault(l => l.name == layerName);
                if (layer == null) return D("layer", layerName, "missing", true);
                var reads = new HashSet<string>();
                var writes = new HashSet<string>();
                MARebuildAnim.LayerParams(layer, reads, writes);
                var sm = layer.stateMachine;
                var incoming = new Dictionary<AnimatorState, List<string>>();
                void In(AnimatorState to, string from, IEnumerable<AnimatorCondition> cs, bool exitTime)
                {
                    if (to == null) return;
                    if (!incoming.TryGetValue(to, out var l)) incoming[to] = l = new List<string>();
                    l.Add(from + " から: " + CondText(cs) + (exitTime ? " (再生が終わったら)" : ""));
                }
                void Walk(AnimatorStateMachine m)
                {
                    foreach (var t in m.anyStateTransitions) In(t.destinationState, "Any State", t.conditions, t.hasExitTime);
                    foreach (var t in m.entryTransitions) In(t.destinationState, "Entry", t.conditions, false);
                    if (m.defaultState != null) In(m.defaultState, "最初", new AnimatorCondition[0], false);
                    foreach (var s in m.states)
                    foreach (var t in s.state.transitions)
                        In(t.destinationState, "「" + s.state.name + "」", t.conditions, t.hasExitTime);
                    foreach (var s in m.stateMachines) Walk(s.stateMachine);
                }
                Walk(sm);
                var states = MARebuildAnim.StatesIn(sm).Select(st =>
                {
                    var leaves = new List<Leaf>();
                    Leaves(st.motion, "", new List<string>(), leaves);
                    return (object)D("state", st.name, "motion", st.motion != null ? st.motion.name : "(なし)",
                        "enter", incoming.TryGetValue(st, out var inc) ? (object)inc : new List<string>(),
                        "behaviours", st.behaviours.Where(x => x != null).Select(x => (object)Short(x.GetType())).ToList(),
                        "clips", leaves.Select(x => ClipInfo(x, unitPath)).ToList());
                }).ToList();
                return D("layer", layerName, "location", ctrlName + " › " + layerName,
                    "reads", reads.OrderBy(x => x).Select(ParamInfo).ToList(),
                    "writes", writes.OrderBy(x => x).ToList(),
                    "states", states);
            }

            object Motion1(Motion m)
            {
                var leaves = new List<Leaf>();
                Leaves(m, "", new List<string>(), leaves);
                return D("motion", m != null ? m.name : "(なし)", "asset", AssetOf(m),
                    "clips", leaves.Select(x => (object)D("clip", x.Clip.name, "asset", AssetOf(x.Clip),
                        "when", x.Conds.Count == 0 ? "" : string.Join(" かつ ", x.Conds),
                        "muscles", AnimationUtility.GetCurveBindings(x.Clip).Count(b => b.type == typeof(Animator)),
                        "other", MARebuildAnim.BindingsOf(x.Clip).Where(b => b.type != typeof(Animator))
                            .Select(b => (object)((b.path == "" ? "(ルート)" : b.path) + " " + Short(b.type) + "." + b.propertyName)).ToList())).ToList());
            }

            public string Run()
            {
                AnimatorController Of(VRCAvatarDescriptor.AnimLayerType t) => desc.baseAnimationLayers.Concat(desc.specialAnimationLayers)
                    .Where(l => l.type == t && !l.isDefault).Select(l => l.animatorController as AnimatorController).FirstOrDefault(c => c != null);
                var gesture = Of(VRCAvatarDescriptor.AnimLayerType.Gesture);
                var action = Of(VRCAvatarDescriptor.AnimLayerType.Action);
                var log = new StringBuilder();
                var gSplits = def.SplitGesture && gesture != null ? MARebuildSplit.AnalyzeAnyLayers(gesture, plan.Owners, log) : new List<MARebuildSplit.AnyLayerSplit>();
                var aSplit = def.SplitAction && (def.ActionChunks == null || def.ActionChunks.Length == 0) && action != null ? MARebuildSplit.AnalyzeChain(action, def.ActionLayer, plan.Owners, def, log) : null;
                var gName = gesture != null ? System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(gesture)) : "";
                var aName = action != null ? System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(action)) : "";

                object AnyT(AnimatorStateTransition t, int i) => D(
                    "order", i + 1, "condition", CondText(t.conditions), "to", t.destinationState != null ? t.destinationState.name : "?",
                    "motion", t.destinationState != null ? Motion1(t.destinationState.motion) : null);

                List<object> GestureOf(string unit)
                {
                    var res = new List<object>();
                    foreach (var s in gSplits)
                    {
                        if (!s.UnitAny.TryGetValue(unit, out var idx)) continue;
                        var layer = gesture.layers[s.LayerIndex];
                        var any = layer.stateMachine.anyStateTransitions;
                        res.Add(D("layer", s.LayerName, "location", gName + " › " + s.LayerName + " (上から " + (s.LayerIndex + 1) + " 枚目)",
                            "mask", layer.avatarMask != null ? layer.avatarMask.name : "(なし)",
                            "transitions", idx.Select(i => AnyT(any[i], i)).ToList()));
                    }
                    return res;
                }

                var aSm = aSplit != null ? action.layers[aSplit.LayerIndex].stateMachine : null;
                var aAll = aSm != null ? MARebuildSplit.States(aSm).ToList() : new List<(string key, AnimatorState state, AnimatorStateMachine owner)>();
                object ActionState((string key, AnimatorState state, AnimatorStateMachine owner) x, string kind) => D(
                    "state", x.key, "kind", kind,
                    "behaviours", x.state.behaviours.Where(b => b != null).Select(b => (object)Short(b.GetType())).ToList(),
                    "motion", Motion1(x.state.motion),
                    "next", x.state.transitions.Select(t => (object)((t.isExit ? "(Exit)" : t.destinationState != null ? t.destinationState.name : "?") + " ← " + CondText(t.conditions) +
                                                                      (t.hasExitTime ? " (再生の " + Math.Round(t.exitTime * 100) + "% で)" : ""))).ToList());
                object ActionOf(string unit)
                {
                    if (aSplit == null) return null;
                    var mine = aSplit.StateUnit.Where(kv => kv.Value == unit).Select(kv => kv.Key).ToList();
                    var replace = aSplit.Replace.TryGetValue(unit, out var rl) ? rl : new List<string>();
                    var remove = aSplit.Remove.TryGetValue(unit, out var dl) ? dl : new List<string>();
                    var trans = aSplit.TransUnit.Where(kv => kv.Value == unit).Select(kv =>
                    {
                        var st = aAll.First(x => x.key == kv.Key.Item1).state;
                        var t = st.transitions[kv.Key.Item2];
                        return (object)D("from", kv.Key.Item1, "order", kv.Key.Item2 + 1, "to", t.isExit ? "(Exit)" : t.destinationState != null ? t.destinationState.name : "?", "condition", CondText(t.conditions));
                    }).ToList();
                    var anyT = aSplit.AnyUnit.Where(kv => kv.Value == unit).Select(kv =>
                    {
                        var t = aSm.anyStateTransitions[kv.Key];
                        return (object)D("from", "Any State", "order", kv.Key + 1, "to", t.destinationState != null ? t.destinationState.name : "?", "condition", CondText(t.conditions));
                    }).ToList();
                    if (mine.Count == 0 && trans.Count == 0 && anyT.Count == 0 && replace.Count == 0) return null;
                    return D("layer", aSplit.LayerName, "location", aName + " › " + aSplit.LayerName,
                        "entries", trans.Concat(anyT).ToList(),
                        "states", aAll.Where(x => mine.Contains(x.key) || replace.Contains(x.key))
                            .Select(x => ActionState(x, replace.Contains(x.key) ? "置き換え (土台には VRChat 標準の同じ名前のステート)" : "足す")).ToList(),
                        "remove", remove);
                }

                var clipsByCurve = new Dictionary<string, HashSet<string>>();
                foreach (var l in fx.layers)
                foreach (var c in MARebuildAnim.ClipsIn(l.stateMachine))
                foreach (var b in AnimationUtility.GetCurveBindings(c))
                {
                    var k = b.path + "|" + b.propertyName;
                    if (!clipsByCurve.TryGetValue(k, out var set)) clipsByCurve[k] = set = new HashSet<string>();
                    set.Add(c.name + " (" + AssetOf(c) + ")");
                }
                string ItemFor(string param, out string unit)
                {
                    unit = null;
                    foreach (var u in plan.AllUnits)
                    foreach (var c in u.Menu.controls)
                        if (c.parameter != null && c.parameter.name == param && c.type == VRCExpressionsMenu.Control.ControlType.Toggle)
                        {
                            unit = u.Path;
                            return u.Path + " › " + c.name;
                        }
                    return "(見つからない)";
                }
                float MeshDefault(string mesh, string shape)
                {
                    var t = prefab.transform.Find(mesh);
                    var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr == null || smr.sharedMesh == null) return float.NaN;
                    var i = smr.sharedMesh.GetBlendShapeIndex(shape);
                    return i < 0 ? float.NaN : smr.GetBlendShapeWeight(i);
                }
                var shapeRows = new List<(string unit, object row)>();
                foreach (var r in def.ShapeRules)
                foreach (var op in r.Ops)
                {
                    var item = ItemFor(op.Param, out var unit);
                    var k = r.Mesh + "|blendShape." + r.Shape;
                    shapeRows.Add((unit, D("item", item, "param", op.Param, "mesh", r.Mesh, "meshUnit", OwnerOfPath(r.Mesh) ?? "(部品にしていない物)", "shape", r.Shape,
                        "change", op.Delete ? "Delete (頂点を消す)" : "Set " + F(op.Value),
                        "when", op.Inverted ? "項目がオフのとき (反転)" : "項目がオンのとき",
                        "default", r.Default, "meshDefault", MeshDefault(r.Mesh, r.Shape),
                        "from", clipsByCurve.TryGetValue(k, out var set) ? (object)set.OrderBy(x => x).ToList() : new List<string>())));
                }
                var syncRows = new List<object>();
                foreach (var s in def.SyncRules)
                foreach (var t in s.Targets)
                    syncRows.Add(D("target", t, "targetUnit", OwnerOfPath(t) ?? "(部品にしていない物)", "source", s.Source, "shapes", s.Shapes.ToList(),
                        "from", s.Shapes.SelectMany(sh => clipsByCurve.TryGetValue(t + "|blendShape." + sh, out var set) ? set : new HashSet<string>()).Distinct().OrderBy(x => x).ToList()));

                var parts = new List<object>();
                foreach (var u in plan.Roots.SelectMany(Flatten))
                {
                    var menu = u.Menu.controls.Select(c => (object)D("name", c.name.Replace("\n", " "), "type", c.type.ToString(),
                        "param", c.parameter != null ? c.parameter.name : "",
                        "value", IsToggle(c.type) ? F(c.value) : "",
                        "sub", c.subParameters != null ? string.Join(", ", c.subParameters.Where(p => p != null && !string.IsNullOrEmpty(p.name)).Select(p => p.name)) : "")).ToList();
                    var ps = u.Params.Select(p => (object)D("name", p,
                        "type", ep.TryGetValue(p, out var e) ? e.valueType.ToString() : "(パラメーターの一覧に無い)",
                        "sync", ep.TryGetValue(p, out var e2) && e2.networkSynced, "saved", ep.TryGetValue(p, out var e3) && e3.saved,
                        "default", ep.TryGetValue(p, out var e4) ? e4.defaultValue : 0f,
                        "items", items.TryGetValue(p, out var il) ? (object)il.Select(x => x.path).Distinct().ToList() : new List<string>())).ToList();
                    var gen = new List<object>();
                    void G(string what, string file)
                    {
                        if (!string.IsNullOrEmpty(file)) gen.Add(D("what", what, "file", file));
                    }
                    var isPrefab = u.Parent == null || def.PrefabUnits.Contains(u.Path);
                    if (isPrefab) G("部品のプレハブ", Gen(def, "part/" + (u.Parent == null ? u.Control.name : u.Path)));
                    G("MA Merge Motion・相対パス (部品の物を指すカーブ)", Gen(def, "unit/" + u.Path + "/tree_relative"));
                    G(u.Objects.Count > 0 ? "MA Merge Motion・絶対パス (骨・Advanced・ほかの部品を指すカーブ)" : "MA Merge Motion・絶対パス", Gen(def, "unit/" + u.Path + "/tree"));
                    G("MA Merge Animator・FX (レイヤーごと移す)", Gen(def, "unit/" + u.Path + "/fx"));
                    foreach (var s in gSplits) G("Gesture の差分 (" + s.LayerName + ")", Gen(def, "unit/" + u.Path + "/gesture/" + s.LayerIndex));
                    G("Action の差分", Gen(def, "unit/" + u.Path + "/action"));
                    var gest = GestureOf(u.Path);
                    var act = ActionOf(u.Path);
                    var shapes = shapeRows.Where(x => x.unit == u.Path).Select(x => x.row).ToList();
                    parts.Add(D("path", u.Path, "name", u.Name, "depth", u.Path.Count(ch => ch == '/'),
                        "kind", u.Parent == null ? "大項目 (アバター直下のプレハブ)" : def.PrefabUnits.Contains(u.Path) ? "プレハブ (大項目の中に入れ子)" : "部品の中の GameObject",
                        "menuOnly", u.Objects.Count == 0 && u.Branches.Count == 0 && u.Layers.Count == 0 && gest.Count == 0 && act == null && shapes.Count == 0 && u.Params.Count == 0,
                        "fxScope", u.FxScope,
                        "menu", menu, "params", ps,
                        "objects", u.Objects.Select(o => (object)D("original", o, "now", u.Path + "/" + o.Substring(o.LastIndexOf('/') + 1))).ToList(),
                        "branches", u.Branches.Select(b => Branch(b, u.Path)).ToList(),
                        "layers", u.Layers.Select(l => FxLayer(fx, fxName, l, u.Path)).ToList(),
                        "shapes", shapes,
                        "gesture", gest,
                        "action", act,
                        "generated", gen));
                }

                var cross = new List<object>();
                foreach (var u in plan.AllUnits)
                {
                    var clips = new List<(string from, AnimationClip c)>();
                    foreach (var b in u.Branches)
                    {
                        var lv = new List<Leaf>();
                        Leaves(b, "", new List<string>(), lv);
                        clips.AddRange(lv.Select(x => ("FX の木の枝「" + b.name + "」", x.Clip)));
                    }
                    foreach (var l in u.Layers)
                    {
                        var layer = fx.layers.FirstOrDefault(x => x.name == l);
                        if (layer != null) clips.AddRange(MARebuildAnim.ClipsIn(layer.stateMachine).Select(c => ("FX のレイヤー「" + l + "」", c)));
                    }
                    foreach (var (from, c) in clips.Distinct())
                    foreach (var b in MARebuildAnim.BindingsOf(c))
                    {
                        var o = OwnerOfPath(b.path);
                        if (o == null || o == u.Path) continue;
                        var stripped = strip.TryGetValue(b.path + "|" + b.propertyName, out var how);
                        var bv = AnimationUtility.GetFloatValue(prefab, b, out var v) ? F(v) : "";
                        cross.Add(D("source", u.Path, "via", from, "clip", c.name, "asset", AssetOf(c), "target", b.path, "property", Short(b.type) + "." + b.propertyName, "targetUnit", o,
                            "stripped", stripped,
                            "removeTarget", stripped ? "宛先の物ごと " + how + " も消える (問題なし)" : "当たる物が無いカーブになるだけ (エラーなし)",
                            "removeSource", stripped ? how + " は宛先の物に付いていて、元のメッシュに合わせ続ける" : "このカーブが無くなり、" + b.path + " の " + b.propertyName + " はプレハブの値" + (bv == "" ? " (マテリアルの値)" : " " + bv) + " のまま"));
                    }
                }

                var baseLayers = plan.BaseLayers.Select(l =>
                {
                    var note = plan.Notes.FirstOrDefault(n => n.StartsWith("レイヤー " + l + " "));
                    var reason = note != null && note.Contains("(") ? note.Substring(note.IndexOf('(') + 1).TrimEnd(')') : "";
                    var info = (Dictionary<string, object>)FxLayer(fx, fxName, l, null);
                    info["reason"] = reason;
                    return (object)info;
                }).ToList();
                var fxLayers = fx.layers.Select((l, i) =>
                {
                    var unit = plan.AllUnits.FirstOrDefault(u => u.Layers.Contains(l.name));
                    var dest = l.name == def.MainLayer ? "木を枝に分けて部品の Merge Motion と「" + def.CommonName + "」へ"
                        : unit != null ? "部品 " + unit.Path + " の Merge Animator へ"
                        : plan.BaseLayers.Contains(l.name) ? "土台の FX に残す"
                        : "(行き先なし)";
                    return (object)D("index", i + 1, "layer", l.name, "dest", dest, "unit", unit != null ? unit.Path : "");
                }).ToList();

                var main = fx.layers.First(l => l.name == def.MainLayer);
                var origClips = new HashSet<AnimationClip>(MARebuildAnim.ClipsIn(main.stateMachine));
                var reported = new HashSet<AnimationClip>(plan.AllUnits.SelectMany(u => u.Branches).Concat(plan.CommonBranches).SelectMany(MARebuildAnim.ClipsIn));
                var mainCheck = D("original", origClips.Count, "reported", reported.Count,
                    "missing", origClips.Where(c => !reported.Contains(c)).Select(c => (object)(c.name + " (" + AssetOf(c) + ")")).ToList(),
                    "extra", reported.Where(c => !origClips.Contains(c)).Select(c => (object)c.name).ToList());

                var gBase = new List<object>();
                if (gesture != null)
                    for (var i = 0; i < gesture.layers.Length; i++)
                    {
                        var layer = gesture.layers[i];
                        var split = gSplits.FirstOrDefault(s => s.LayerIndex == i);
                        var moved = split != null ? new HashSet<int>(split.UnitAny.Values.SelectMany(v => v)) : new HashSet<int>();
                        var any = layer.stateMachine.anyStateTransitions;
                        gBase.Add(D("layer", layer.name, "location", gName + " › " + layer.name + " (上から " + (i + 1) + " 枚目)",
                            "split", split != null,
                            "moved", split != null ? split.UnitAny.Select(kv => (object)(kv.Key + " へ " + kv.Value.Count + " 本")).ToList() : new List<object>(),
                            "kept", Enumerable.Range(0, any.Length).Where(k => !moved.Contains(k)).Select(k => AnyT(any[k], k)).ToList(),
                            "states", split == null ? MARebuildAnim.StatesIn(layer.stateMachine).Select(st => (object)(st.name + " ← " + (st.motion != null ? st.motion.name : "(なし)"))).ToList() : new List<object>()));
                    }
                object aBase = null;
                if (aSplit != null)
                {
                    var owned = new HashSet<string>(aSplit.StateUnit.Keys);
                    var replaced = new HashSet<string>(aSplit.Replace.Values.SelectMany(v => v));
                    aBase = D("layer", aSplit.LayerName, "location", aName + " › " + aSplit.LayerName,
                        "kept", aAll.Where(x => !owned.Contains(x.key) && !replaced.Contains(x.key)).Select(x => ActionState(x, "土台に残す")).ToList(),
                        "replaced", replaced.ToList(),
                        "standard", AssetDatabase.GUIDToAssetPath(def.StandardActionGuid));
                }

                var usage = new SortedDictionary<string, object>(StringComparer.Ordinal);
                foreach (var pl in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
                {
                    if (pl.isDefault || !(pl.animatorController is AnimatorController c)) continue;
                    var cn = System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(c));
                    foreach (var layer in c.layers)
                    {
                        var reads = new HashSet<string>();
                        var writes = new HashSet<string>();
                        MARebuildAnim.LayerParams(layer, reads, writes);
                        foreach (var p in reads)
                        {
                            if (!usage.TryGetValue(p, out var l)) usage[p] = l = new List<string>();
                            ((List<string>)l).Add(pl.type + ": " + cn + " › " + layer.name);
                        }
                        foreach (var p in writes)
                        {
                            if (!usage.TryGetValue(p, out var l)) usage[p] = l = new List<string>();
                            ((List<string>)l).Add(pl.type + ": " + cn + " › " + layer.name + " (Driver で書く)");
                        }
                    }
                }

                var root = D(
                    "avatar", def.Label + " (" + def.Key + ")",
                    "paramUsage", usage,
                    "paramTypes", ep.ToDictionary(kv => kv.Key, kv => (object)kv.Value.valueType.ToString()),
                    "prefab", AssetDatabase.GetAssetPath(prefab),
                    "fx", AssetDatabase.GetAssetPath(fx), "gesture", AssetOf(gesture), "action", AssetOf(action),
                    "variant", MARebuildGuid.PathOf(def.TemplateVariantGuid),
                    "generatedAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    "parts", parts,
                    "shapes", shapeRows.Select(x => x.row).ToList(),
                    "syncs", syncRows,
                    "cross", cross,
                    "common", plan.CommonBranches.Select(b => Branch(b, null)).ToList(),
                    "commonPrefab", Gen(def, "part/" + def.CommonName),
                    "baseLayers", baseLayers,
                    "fxLayers", fxLayers,
                    "mainCheck", mainCheck,
                    "gestureBase", gBase,
                    "actionBase", aBase,
                    "notes", plan.Notes.Concat(log.ToString().Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0)).ToList());
                var sb = new StringBuilder();
                J(sb, root);
                return sb.ToString();
            }
        }
    }
}
