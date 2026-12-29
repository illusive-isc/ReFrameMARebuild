using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using jp.illusive_isc.ReFrame.MARebuild.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.util;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

[assembly: ExportsPlugin(typeof(MARebuildPatchPlugin))]

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary><see cref="MARebuildAnimatorPatch"/> を当てる。</summary>
    public sealed class MARebuildPatchPlugin : Plugin<MARebuildPatchPlugin>
    {
        public override string QualifiedName => "jp.illusive-isc.reframe-ma-rebuild.patch";
        public override string DisplayName => "ReFrame MA Rebuild: Animator Patch";

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .WithRequiredExtension(typeof(AnimatorServicesContext), seq =>
                {
                    seq.Run("ReFrame MA Rebuild: Animator Patch", ctx =>
                    {
                        var all = ctx.AvatarRootTransform.GetComponentsInChildren<Component>(true)
                            .Where(c => c is MARebuildAnimatorPatch || c is MARebuildActionEntry).ToList();
                        var asc = ctx.Extension<AnimatorServicesContext>();
                        if (ctx.AvatarRootTransform.GetComponentInChildren<MARebuildLayerSockets>(true) != null &&
                            asc.ControllerContext.Controllers.TryGetValue(VRCAvatarDescriptor.AnimLayerType.FX, out var fx) && fx != null &&
                            fx.Parameters.TryGetValue(MARebuildGenerator.ConstantParam, out var one) && one.type == AnimatorControllerParameterType.Float)
                            fx.Parameters = fx.Parameters.SetItem(one.name, new AnimatorControllerParameter { name = one.name, type = one.type, defaultFloat = 1f });
                        var itemStates = new List<(VRCAvatarDescriptor.AnimLayerType type, string layer, string state)>();
                        foreach (var c in all.Select((x, i) => (x, i)).OrderBy(x => Data.Of(x.x).order).ThenBy(x => x.i).Select(x => x.x).ToList())
                        {
                            var d = Data.Of(c);
                            if (c.gameObject.activeInHierarchy && ((Behaviour)c).enabled && d.patch != null)
                            {
                                Apply(asc, d);
                                itemStates.AddRange((d.itemStates ?? new List<string>()).Select(s => (d.layerType, d.layerName, s)));
                            }
                            Object.DestroyImmediate(c);
                        }
                        foreach (var h in ctx.AvatarRootTransform.GetComponentsInChildren<MARebuildActionHost>(true)) Object.DestroyImmediate(h);
                        FillMotions(asc, ctx.AvatarRootTransform.GetComponentsInChildren<MARebuildMotion>(true), itemStates);
                        var owners = ctx.AvatarRootTransform.GetComponentsInChildren<MARebuildStateOwner>(true);
                        var owned = new HashSet<string>(owners.Where(o => o.gameObject.activeInHierarchy).SelectMany(o => o.stateNames.Select(n => o.layerType + "/" + n)));
                        foreach (var o in owners) Object.DestroyImmediate(o);
                        var rebuilt = ctx.AvatarRootTransform.GetComponentInChildren<MARebuildLayerSockets>(true) != null;
                        foreach (var s in ctx.AvatarRootTransform.GetComponentsInChildren<MARebuildLayerSockets>(true))
                        {
                            if (asc.ControllerContext.Controllers.TryGetValue(s.layerType, out var vc) && vc != null)
                                vc.RemoveLayers(l => s.layerNames.Contains(l.Name) && (l.StateMachine == null || States(l.StateMachine, "").All(x => x.state.Name == MARebuildLayerSockets.Placeholder)));
                            foreach (var g in s.stateNames.Where(n => !owned.Contains(s.layerType + "/" + n)).GroupBy(n => n.Substring(0, n.IndexOf('/'))))
                            {
                                var sm = vc?.Layers.FirstOrDefault(l => l.Name == g.Key)?.StateMachine;
                                if (sm != null) Merge(sm, VirtualStateMachine.Create(asc.ControllerContext.CloneContext, "x"), new HashSet<string>(),
                                    new HashSet<string>(g.Select(n => n.Substring(g.Key.Length + 1))), asc.ControllerContext.CloneContext);
                            }
                            Object.DestroyImmediate(s);
                        }
                        if (all.Count > 0) asc.HarmonizeParameterTypes();
                        if (rebuilt) MARebuildMotionBits.Run(ctx, asc);
                        MARebuildLayerOrderPass.Sort(asc, ctx.AvatarRootTransform);
                    });
                });
        }

        /// <summary>項目ごとのモーション (<see cref="MARebuildMotion"/>) を、元のブレンドツリーの同じ番号の位置へ入れる。</summary>
        static void FillMotions(AnimatorServicesContext asc, MARebuildMotion[] motions, List<(VRCAvatarDescriptor.AnimLayerType type, string layer, string state)> itemStates)
        {
            var cc = asc.ControllerContext;
            VirtualStateMachine Layer(VRCAvatarDescriptor.AnimLayerType type, string name) =>
                cc.Controllers.TryGetValue(type, out var c) && c != null ? c.Layers.FirstOrDefault(l => l.Name == name)?.StateMachine : null;
            var filled = new HashSet<(VRCAvatarDescriptor.AnimLayerType, string, string)>();
            foreach (var g in motions.Where(m => m.gameObject.activeInHierarchy && m.enabled).SelectMany(m => m.entries.Select(e => (m, e)))
                         .Where(x => x.e.wholeState && x.e.motion != null).GroupBy(x => (x.e.layerType, x.e.layerName)))
            {
                var sm = Layer(g.Key.layerType, g.Key.layerName);
                var states = sm == null ? new Dictionary<string, VirtualState>() : States(sm, "").GroupBy(x => x.key).ToDictionary(x => x.Key, x => x.First().state);
                foreach (var (m, e) in g)
                {
                    if (!states.TryGetValue(e.state, out var st))
                    {
                        Debug.LogWarning(MARebuildGenerator.Log + m.name + ": " + e.layerType + " に " + e.layerName + "/" + e.state + " がないので、モーションを入れません。");
                        continue;
                    }
                    st.Motion = cc.CloneContext.Clone(e.motion);
                    filled.Add((e.layerType, e.layerName, e.state));
                }
            }
            foreach (var g in itemStates.Where(x => !filled.Contains(x)).GroupBy(x => (x.type, x.layer)))
            {
                var sm = Layer(g.Key.type, g.Key.layer);
                if (sm != null) Merge(sm, VirtualStateMachine.Create(cc.CloneContext, "x"), new HashSet<string>(), new HashSet<string>(g.Select(x => x.state)), cc.CloneContext);
            }
            foreach (var g in motions.Where(m => m.gameObject.activeInHierarchy && m.enabled).SelectMany(m => m.entries.Select(e => (m, e)))
                         .Where(x => !x.e.wholeState && x.e.motion != null).GroupBy(x => (x.e.layerType, x.e.layerName, x.e.state)))
            {
                var sm = Layer(g.Key.layerType, g.Key.layerName);
                var tree = sm == null ? null : States(sm, "").Where(x => x.key == g.Key.state).Select(x => x.state.Motion).FirstOrDefault() as VirtualBlendTree;
                if (tree == null)
                {
                    Debug.LogWarning(MARebuildGenerator.Log + g.First().m.name + ": " + g.Key.layerType + " に " + g.Key.layerName + "/" + g.Key.state + " の木がないので、モーションを入れません。");
                    continue;
                }
                var list = tree.Children.ToList();
                foreach (var (_, e) in g)
                {
                    if (list.Any(c => Mathf.Abs(c.Threshold - e.threshold) < 1e-5f)) continue;
                    list.Add(new VirtualBlendTree.VirtualChildMotion
                    {
                        Motion = cc.CloneContext.Clone(e.motion), Threshold = e.threshold, TimeScale = e.timeScale, CycleOffset = e.cycleOffset, Mirror = e.childMirror,
                    });
                }
                tree.UseAutomaticThresholds = false;
                tree.Children = list.OrderBy(c => c.Threshold).ToImmutableList();
            }
            foreach (var m in motions) Object.DestroyImmediate(m);
        }

        /// <summary>差分と Action への登録の共通の中身。</summary>
        internal sealed class Data
        {
            public string name;
            public VRCAvatarDescriptor.AnimLayerType layerType;
            public string layerName;
            public RuntimeAnimatorController patch;
            public int order;
            public List<string> replaceStates, removeStates, replaceContentStates, removeTransitions, itemStates;
            public bool keepTargetOrder, wholeLayers;
            public int writeDefaults;

            public static Data Of(Component c)
            {
                if (c is MARebuildActionEntry e)
                    return new Data
                    {
                        name = e.name + (string.IsNullOrEmpty(e.entryName) ? "" : " (" + e.entryName + ")"),
                        layerType = VRCAvatarDescriptor.AnimLayerType.Action, layerName = e.layerName, patch = e.patch, order = e.order,
                        replaceStates = e.replaceStates, removeStates = e.removeStates, replaceContentStates = e.replaceContentStates,
                        removeTransitions = e.removeTransitions, keepTargetOrder = e.keepTargetOrder, writeDefaults = e.writeDefaults, itemStates = e.itemStates,
                    };
                var p = (MARebuildAnimatorPatch)c;
                return new Data
                {
                    name = p.name, layerType = p.layerType, layerName = p.layerName, patch = p.patch, order = p.order,
                    replaceStates = p.replaceStates, removeStates = p.removeStates, replaceContentStates = p.replaceContentStates,
                    removeTransitions = p.removeTransitions, keepTargetOrder = p.keepTargetOrder, writeDefaults = p.writeDefaults, wholeLayers = p.wholeLayers, itemStates = p.itemStates,
                };
            }
        }

        static void Apply(AnimatorServicesContext asc, Data p)
        {
            var cc = asc.ControllerContext;
            if (!cc.Controllers.TryGetValue(p.layerType, out var target) || target == null)
            {
                Debug.LogWarning(MARebuildGenerator.Log + p.name + ": " + p.layerType + " のアニメーターがありません。");
                return;
            }
            if (p.wholeLayers)
            {
                ApplyWhole(cc.Clone(p.patch), target, p);
                return;
            }
            var layer = string.IsNullOrEmpty(p.layerName) ? target.Layers.FirstOrDefault() : target.Layers.FirstOrDefault(l => l.Name == p.layerName);
            if (layer?.StateMachine == null)
            {
                Debug.LogWarning(MARebuildGenerator.Log + p.name + ": " + p.layerType + " に " + p.layerName + " レイヤーがありません。");
                return;
            }
            var src = cc.Clone(p.patch);
            var srcLayer = src?.Layers.FirstOrDefault();
            if (srcLayer?.StateMachine == null) return;
            var opts = new MergeOptions
            {
                ReplaceContent = new HashSet<string>(p.replaceContentStates ?? new List<string>()),
                RemoveTransitions = p.removeTransitions ?? new List<string>(),
                KeepTargetOrder = p.keepTargetOrder,
                WriteDefaults = p.writeDefaults,
                Name = p.name,
            };
            var report = Merge(layer.StateMachine, srcLayer.StateMachine, new HashSet<string>(p.replaceStates ?? new List<string>()), new HashSet<string>(p.removeStates ?? new List<string>()), cc.CloneContext, opts);
            foreach (var kv in src.Parameters)
                if (!target.Parameters.ContainsKey(kv.Key)) target.Parameters = target.Parameters.Add(kv.Key, kv.Value);
            FixConditionTypes(layer.StateMachine, target.Parameters);
            Debug.Log(MARebuildGenerator.Log + p.name + " → " + p.layerType + "/" + layer.Name + ": " + report);
        }

        /// <summary>差分の全部の層を、同じ名前の層へ丸ごと入れる。</summary>
        static void ApplyWhole(VirtualAnimatorController src, VirtualAnimatorController target, Data p)
        {
            if (src == null) return;
            foreach (var kv in src.Parameters)
                if (!target.Parameters.ContainsKey(kv.Key)) target.Parameters = target.Parameters.Add(kv.Key, kv.Value);
            var n = 0;
            foreach (var sl in src.Layers.ToList())
            {
                var tl = target.Layers.FirstOrDefault(l => l.Name == sl.Name);
                if (tl == null)
                {
                    Debug.LogWarning(MARebuildGenerator.Log + p.name + ": " + p.layerType + " に " + sl.Name + " レイヤーがありません。");
                    continue;
                }
                tl.StateMachine = sl.StateMachine;
                if (tl.StateMachine != null) FixConditionTypes(tl.StateMachine, target.Parameters);
                n++;
            }
            Debug.Log(MARebuildGenerator.Log + p.name + " → " + p.layerType + ": 層 " + n + " 枚を丸ごと");
        }

        /// <summary>Float / Int のパラメーターに残った If / IfNot を、NDMF と同じ書き方 (Greater 0.5 / Less 0.5、Int は NotEqual 0 / Equals 0) に直す。</summary>
        static void FixConditionTypes(VirtualStateMachine sm, ImmutableDictionary<string, AnimatorControllerParameter> ps)
        {
            AnimatorCondition Fix(AnimatorCondition c)
            {
                if (c.mode != AnimatorConditionMode.If && c.mode != AnimatorConditionMode.IfNot) return c;
                if (!ps.TryGetValue(c.parameter, out var p)) return c;
                var on = c.mode == AnimatorConditionMode.If;
                if (p.type == AnimatorControllerParameterType.Float)
                    return new AnimatorCondition { parameter = c.parameter, mode = on ? AnimatorConditionMode.Greater : AnimatorConditionMode.Less, threshold = 0.5f };
                if (p.type == AnimatorControllerParameterType.Int)
                    return new AnimatorCondition { parameter = c.parameter, mode = on ? AnimatorConditionMode.NotEqual : AnimatorConditionMode.Equals, threshold = 0f };
                return c;
            }
            void T(VirtualTransitionBase t) => t.Conditions = t.Conditions.Select(Fix).ToImmutableList();
            foreach (var t in sm.AnyStateTransitions) T(t);
            foreach (var t in sm.EntryTransitions) T(t);
            foreach (var c in sm.States) if (c.State != null) foreach (var t in c.State.Transitions) T(t);
            foreach (var c in sm.StateMachines) FixConditionTypes(c.StateMachine, ps);
        }

        static IEnumerable<(string key, VirtualState state, VirtualStateMachine owner)> States(VirtualStateMachine sm, string prefix)
        {
            foreach (var c in sm.States)
                if (c.State != null) yield return (prefix + c.State.Name, c.State, sm);
            foreach (var c in sm.StateMachines)
            foreach (var x in States(c.StateMachine, prefix + c.StateMachine.Name + "/"))
                yield return x;
        }

        static int Key(VirtualTransitionBase t)
        {
            var n = t.Name;
            return n != null && n.Length > 1 && n[0] == '#' && int.TryParse(n.Substring(1), out var k) ? k : int.MaxValue;
        }

        static ImmutableList<T> Sorted<T>(IEnumerable<T> ts) where T : VirtualTransitionBase =>
            ts.Select((t, i) => (t, i)).OrderBy(x => Key(x.t)).ThenBy(x => x.i).Select(x => x.t).ToImmutableList();

        /// <summary>足した操作 (MARebuildAnimatorPatch の同じ名前の項目)。</summary>
        internal sealed class MergeOptions
        {
            public HashSet<string> ReplaceContent = new HashSet<string>();
            public List<string> RemoveTransitions = new List<string>();
            public bool KeepTargetOrder;
            public int WriteDefaults = -1;
            public string Name = "";
        }

        /// <summary>遷移の見分け方「行き先|条件」(MARebuildActionDiff.Sig と同じ書き方)。</summary>
        internal static string Sig(VirtualTransitionBase t) =>
            (t.IsExit ? "Exit" : t.DestinationState != null ? t.DestinationState.Name : t.DestinationStateMachine != null ? "SM:" + t.DestinationStateMachine.Name : "?")
            + "|" + MARebuildActionDiff.CondSig(t.Conditions);

        /// <summary>差分 (src) を target へ。</summary>
        internal static string Merge(VirtualStateMachine target, VirtualStateMachine src, HashSet<string> replace, HashSet<string> remove, CloneContext clone, MergeOptions opts = null)
        {
            opts = opts ?? new MergeOptions();
            var tStates = States(target, "").GroupBy(x => x.key).ToDictionary(g => g.Key, g => g.First());
            if (opts.WriteDefaults >= 0)
                foreach (var x in tStates.Values) x.state.WriteDefaultValues = opts.WriteDefaults == 1;
            var contentReplaced = new List<(VirtualState src, VirtualState dst)>();
            int inPlace = 0, removedT = 0;
            var map = new Dictionary<VirtualState, VirtualState>();
            var anchors = new List<(VirtualState src, VirtualState dst)>();
            var replaced = new List<(VirtualState src, VirtualState dst)>();
            int added = 0, removedN = 0;

            void Walk(VirtualStateMachine s, VirtualStateMachine t, string prefix)
            {
                var keep = new List<VirtualStateMachine.VirtualChildState>();
                foreach (var c in s.States)
                {
                    if (c.State == null) continue;
                    var key = prefix + c.State.Name;
                    if (tStates.TryGetValue(key, out var hit))
                    {
                        map[c.State] = hit.state;
                        if (replace.Contains(key)) replaced.Add((c.State, hit.state));
                        else
                        {
                            if (opts.ReplaceContent.Contains(key)) contentReplaced.Add((c.State, hit.state));
                            anchors.Add((c.State, hit.state));
                        }
                    }
                    else
                    {
                        map[c.State] = c.State;
                        keep.Add(c);
                        added++;
                    }
                }
                if (keep.Count > 0) t.States = t.States.AddRange(keep);
                foreach (var cs in s.StateMachines)
                {
                    var name = cs.StateMachine.Name;
                    var existing = t.StateMachines.FirstOrDefault(x => x.StateMachine.Name == name).StateMachine;
                    if (existing == null)
                    {
                        var inner = States(cs.StateMachine, prefix + name + "/").ToList();
                        if (inner.All(x => !tStates.ContainsKey(x.key)))
                        {
                            foreach (var x in inner) { map[x.state] = x.state; added++; }
                            t.StateMachines = t.StateMachines.Add(cs);
                            continue;
                        }
                        var created = VirtualStateMachine.Create(clone, name);
                        t.StateMachines = t.StateMachines.Add(new VirtualStateMachine.VirtualChildStateMachine { StateMachine = created, Position = cs.Position });
                        existing = created;
                    }
                    Walk(cs.StateMachine, existing, prefix + name + "/");
                }
            }
            Walk(src, target, "");

            VirtualStateTransition Repoint(VirtualStateTransition tr)
            {
                if (tr.DestinationState != null && map.TryGetValue(tr.DestinationState, out var d)) tr.SetDestination(d);
                return tr;
            }

            foreach (var (s, d) in replaced)
            {
                d.Motion = s.Motion;
                d.Behaviours = s.Behaviours;
                d.WriteDefaultValues = s.WriteDefaultValues;
                d.Speed = s.Speed;
                d.SpeedParameter = s.SpeedParameter;
                d.CycleOffset = s.CycleOffset;
                d.CycleOffsetParameter = s.CycleOffsetParameter;
                d.Mirror = s.Mirror;
                d.MirrorParameter = s.MirrorParameter;
                d.IKOnFeet = s.IKOnFeet;
                d.Tag = s.Tag;
                d.TimeParameter = s.TimeParameter;
                d.Transitions = Sorted(s.Transitions.Select(Repoint));
            }
            foreach (var (s, d) in contentReplaced)
            {
                d.Motion = s.Motion;
                d.Behaviours = s.Behaviours;
                d.WriteDefaultValues = s.WriteDefaultValues;
                d.Speed = s.Speed;
                d.SpeedParameter = s.SpeedParameter;
                d.CycleOffset = s.CycleOffset;
                d.CycleOffsetParameter = s.CycleOffsetParameter;
                d.Mirror = s.Mirror;
                d.MirrorParameter = s.MirrorParameter;
                d.IKOnFeet = s.IKOnFeet;
                d.Tag = s.Tag;
                d.TimeParameter = s.TimeParameter;
            }
            ImmutableList<T> Keep<T>(ImmutableList<T> have, IEnumerable<T> add, string where) where T : VirtualTransitionBase
            {
                var list = have.ToList();
                var tail = new List<T>();
                foreach (var t in add)
                {
                    var n = t.Name ?? "";
                    if (n.StartsWith("~"))
                    {
                        var idx = list.FindIndex(x => Sig(x) == n.Substring(1));
                        if (idx >= 0) { list[idx] = t; inPlace++; continue; }
                        Debug.LogWarning(MARebuildGenerator.Log + opts.Name + ": " + where + " に置き換える遷移 " + n.Substring(1) + " がないので後ろに足します。");
                    }
                    tail.Add(t);
                }
                return list.Concat(Sorted(tail)).ToImmutableList();
            }
            var contentSet = new HashSet<VirtualState>(contentReplaced.Select(x => x.dst));
            foreach (var kv in map)
                if (kv.Key == kv.Value) kv.Value.Transitions = kv.Value.Transitions.Select(Repoint).ToImmutableList();
            foreach (var (s, d) in anchors)
            {
                if (opts.KeepTargetOrder)
                {
                    if (s.Transitions.Count > 0) d.Transitions = Keep(d.Transitions, s.Transitions.Select(Repoint), d.Name);
                    if (!contentSet.Contains(d) && s.Behaviours.Count > 0) d.Behaviours = d.Behaviours.AddRange(s.Behaviours);
                }
                else if (s.Transitions.Count > 0) d.Transitions = Sorted(d.Transitions.Concat(s.Transitions.Select(Repoint)));
            }
            if (src.AnyStateTransitions.Count > 0)
            {
                VirtualStateTransition RepointAny(VirtualStateTransition tr) => Repoint(tr);
                target.AnyStateTransitions = opts.KeepTargetOrder
                    ? Keep(target.AnyStateTransitions, src.AnyStateTransitions.Select(RepointAny), "Any State")
                    : Sorted(target.AnyStateTransitions.Concat(src.AnyStateTransitions.Select(Repoint)));
            }

            foreach (var r in opts.RemoveTransitions)
            {
                var bar = r.IndexOf('|');
                if (bar < 0) continue;
                var from = r.Substring(0, bar);
                var sig = r.Substring(bar + 1);
                if (from == "Any")
                {
                    var before = target.AnyStateTransitions.Count;
                    var i = target.AnyStateTransitions.FindIndex(t => Sig(t) == sig);
                    if (i >= 0) { target.AnyStateTransitions = target.AnyStateTransitions.RemoveAt(i); removedT++; }
                    else Debug.LogWarning(MARebuildGenerator.Log + opts.Name + ": 消す遷移 " + r + " がありません。");
                    continue;
                }
                var st = States(target, "").FirstOrDefault(x => x.key == from).state;
                var j = st == null ? -1 : st.Transitions.FindIndex(t => Sig(t) == sig);
                if (j >= 0) { st.Transitions = st.Transitions.RemoveAt(j); removedT++; }
                else Debug.LogWarning(MARebuildGenerator.Log + opts.Name + ": 消す遷移 " + r + " がありません。");
            }

            if (remove.Count > 0)
            {
                var gone = new HashSet<VirtualState>(States(target, "").Where(x => remove.Contains(x.key)).Select(x => x.state));
                void Strip(VirtualStateMachine sm)
                {
                    var before = sm.States.Count;
                    sm.States = sm.States.Where(c => c.State == null || !gone.Contains(c.State)).ToImmutableList();
                    removedN += before - sm.States.Count;
                    sm.AnyStateTransitions = sm.AnyStateTransitions.Where(t => t.DestinationState == null || !gone.Contains(t.DestinationState)).ToImmutableList();
                    sm.EntryTransitions = sm.EntryTransitions.Where(t => t.DestinationState == null || !gone.Contains(t.DestinationState)).ToImmutableList();
                    if (sm.DefaultState != null && gone.Contains(sm.DefaultState)) sm.DefaultState = sm.States.Select(c => c.State).FirstOrDefault(s => s != null);
                    foreach (var c in sm.States)
                        if (c.State != null)
                            c.State.Transitions = c.State.Transitions.Where(t => t.DestinationState == null || !gone.Contains(t.DestinationState)).ToImmutableList();
                    foreach (var c in sm.StateMachines) Strip(c.StateMachine);
                }
                Strip(target);
            }
            return "足す " + added + " / 置き換え " + replaced.Count + " / 中身だけ置き換え " + contentReplaced.Count + " / つなぎ目 " + anchors.Count
                + " / 遷移の置き換え " + inPlace + " / 遷移を消す " + removedT + " / 消す " + removedN;
        }
    }
}
