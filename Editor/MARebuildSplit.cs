using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>Gesture / Action のアニメーターを、メニュー項目 (部品) ごとに分ける。</summary>
    internal static class MARebuildSplit
    {
        internal sealed class Owners
        {
            public readonly Dictionary<string, Dictionary<float, string>> Values = new Dictionary<string, Dictionary<float, string>>();
            public readonly Dictionary<string, string> ParamUnit = new Dictionary<string, string>();
            public readonly Dictionary<string, string> AnyValue = new Dictionary<string, string>();
            /// <summary>プレハブにする部品のパス (大項目と def.PrefabUnits)。</summary>
            public readonly HashSet<string> Parts = new HashSet<string>();
        }

        internal struct Own
        {
            public string Unit;
            public bool ParamLevel;
        }

        static bool Sat(float v, AnimatorCondition c)
        {
            switch (c.mode)
            {
                case AnimatorConditionMode.If: return v != 0f;
                case AnimatorConditionMode.IfNot: return v == 0f;
                case AnimatorConditionMode.Greater: return v > c.threshold;
                case AnimatorConditionMode.Less: return v < c.threshold;
                case AnimatorConditionMode.Equals: return Mathf.Approximately(v, c.threshold);
                case AnimatorConditionMode.NotEqual: return !Mathf.Approximately(v, c.threshold);
            }
            return false;
        }

        internal static string Lca(IEnumerable<string> units)
        {
            string r = null;
            foreach (var u in units)
            {
                if (u == null) return null;
                if (r == null) { r = u; continue; }
                while (!(u == r || u.StartsWith(r + "/")))
                {
                    var i = r.LastIndexOf('/');
                    if (i < 0) return null;
                    r = r.Substring(0, i);
                }
            }
            return r;
        }

        /// <summary>遷移の条件の持ち主。</summary>
        internal static Own? OwnerOf(IEnumerable<AnimatorCondition> conds, Owners o)
        {
            var units = new List<string>();
            var paramLevel = true;
            foreach (var g in conds.GroupBy(c => c.parameter))
            {
                var p = g.Key;
                var hasValues = o.Values.TryGetValue(p, out var vals);
                var hasAny = o.AnyValue.TryGetValue(p, out var anyUnit);
                if (!hasValues && !hasAny) continue;
                if (g.All(c => Sat(0f, c))) continue;
                if (o.ParamUnit.TryGetValue(p, out var pu))
                {
                    units.Add(pu);
                    continue;
                }
                if (hasAny) { units.Add(anyUnit); continue; }
                var sat = vals.Where(kv => g.All(c => Sat(kv.Key, c))).Select(kv => kv.Value).Distinct().ToList();
                if (sat.Count == 0) continue;
                paramLevel = false;
                units.AddRange(sat);
            }
            if (units.Count == 0) return null;
            var l = Lca(units);
            return new Own { Unit = l, ParamLevel = paramLevel };
        }

        /// <summary>同じレイヤーの中で、値ごとに決まった持ち主 (ParamLevel = false) を大項目ごとにまとめる(例: ハンドアニメーションの 1〜56 はサブメニューが 7 つに分かれているが、1 つの部品の層にする)。</summary>
        static Dictionary<T, string> Normalize<T>(List<(T item, Own own)> items, Owners o)
        {
            string Group(string unit)
            {
                for (var u = unit; !string.IsNullOrEmpty(u); u = u.Contains("/") ? u.Substring(0, u.LastIndexOf('/')) : null)
                    if (o.Parts.Contains(u)) return u;
                return unit.Split('/')[0];
            }
            var res = new Dictionary<T, string>();
            var valueLevel = items.Where(x => !x.own.ParamLevel && x.own.Unit != null).ToList();
            var byGroup = valueLevel.GroupBy(x => Group(x.own.Unit)).ToDictionary(g => g.Key, g => Lca(g.Select(x => x.own.Unit)));
            foreach (var (item, own) in items)
            {
                if (own.Unit == null) continue;
                res[item] = own.ParamLevel ? own.Unit : byGroup[Group(own.Unit)];
            }
            return res;
        }

        internal static IEnumerable<(string key, AnimatorState state, AnimatorStateMachine owner)> States(AnimatorStateMachine sm, string prefix = "")
        {
            foreach (var c in sm.states) yield return (prefix + c.state.name, c.state, sm);
            foreach (var c in sm.stateMachines)
            foreach (var x in States(c.stateMachine, prefix + c.stateMachine.name + "/"))
                yield return x;
        }

        /// <summary>遷移に「#番号」(並び順) の名前を付ける。</summary>
        internal static void NameTransitions(AnimatorController c)
        {
            foreach (var l in c.layers)
            {
                void Sm(AnimatorStateMachine sm)
                {
                    var a = sm.anyStateTransitions;
                    for (var i = 0; i < a.Length; i++) a[i].name = "#" + i.ToString("000");
                    foreach (var cs in sm.states)
                    {
                        var t = cs.state.transitions;
                        for (var i = 0; i < t.Length; i++) t[i].name = "#" + i.ToString("000");
                    }
                    foreach (var cs in sm.stateMachines) Sm(cs.stateMachine);
                }
                Sm(l.stateMachine);
            }
        }

        /// <summary>ステートを外す。</summary>
        internal static void RemoveState(AnimatorStateMachine root, AnimatorState s)
        {
            foreach (var (_, _, owner) in States(root).Where(x => x.state == s).ToList()) owner.states = owner.states.Where(x => x.state != s).ToArray();
        }

        /// <summary>この番号のレイヤーだけを残す (RemoveLayer は上と同じ理由で使わない)。</summary>
        internal static void KeepLayer(AnimatorController c, int index) => c.layers = new[] { c.layers[index] };

        internal sealed class AnyLayerSplit
        {
            public int LayerIndex;
            public string LayerName;
            public readonly Dictionary<string, List<int>> UnitAny = new Dictionary<string, List<int>>();
            public float BaseDuration = 0.1f;
        }

        /// <summary>Any State から入るレイヤーで、部品の遷移を探す (サブステートマシンのあるレイヤー・遷移がつながったレイヤーは分けない)。</summary>
        internal static List<AnyLayerSplit> AnalyzeAnyLayers(AnimatorController c, Owners o, StringBuilder log)
        {
            var res = new List<AnyLayerSplit>();
            for (var li = 0; li < c.layers.Length; li++)
            {
                var sm = c.layers[li].stateMachine;
                if (sm.stateMachines.Length > 0 || sm.anyStateTransitions.Length == 0) continue;
                var items = new List<(int, Own)>();
                var any = sm.anyStateTransitions;
                for (var i = 0; i < any.Length; i++)
                {
                    var own = OwnerOf(any[i].conditions, o);
                    if (own == null) continue;
                    if (own.Value.Unit == null) { log.AppendLine("・" + c.layers[li].name + " の遷移 → " + any[i].destinationState?.name + " は大項目をまたぐので土台に残す"); continue; }
                    items.Add((i, own.Value));
                }
                if (items.Count == 0) continue;
                var split = new AnyLayerSplit { LayerIndex = li, LayerName = c.layers[li].name };
                foreach (var kv in Normalize(items, o))
                {
                    if (!split.UnitAny.TryGetValue(kv.Value, out var l)) split.UnitAny[kv.Value] = l = new List<int>();
                    l.Add(kv.Key);
                }
                var baseDest = new HashSet<AnimatorState>(any.Where((t, i) => !items.Any(x => x.Item1 == i)).Select(t => t.destinationState));
                foreach (var u in split.UnitAny.Keys.ToList())
                {
                    var shared = split.UnitAny[u].Where(i => baseDest.Contains(any[i].destinationState)).ToList();
                    foreach (var i in shared) split.UnitAny[u].Remove(i);
                    if (shared.Count > 0) log.AppendLine("・" + split.LayerName + " の " + string.Join(",", shared.Select(i => any[i].destinationState.name)) + " は土台と共有なので土台に残す");
                    if (split.UnitAny[u].Count == 0) split.UnitAny.Remove(u);
                }
                var baseT = any.Where((t, i) => !items.Any(x => x.Item1 == i)).FirstOrDefault();
                if (baseT != null) split.BaseDuration = baseT.duration;
                else split.BaseDuration = any[items[0].Item1].duration;
                if (split.UnitAny.Count > 0) res.Add(split);
            }
            return res;
        }

        static HashSet<AnimatorState> Reach(IEnumerable<AnimatorState> start)
        {
            var seen = new HashSet<AnimatorState>();
            var q = new Queue<AnimatorState>(start.Where(s => s != null));
            while (q.Count > 0)
            {
                var s = q.Dequeue();
                if (!seen.Add(s)) continue;
                foreach (var t in s.transitions) if (t.destinationState != null) q.Enqueue(t.destinationState);
            }
            return seen;
        }

        /// <summary>土台: 部品の遷移と、部品だけが使うステートを外す。</summary>
        internal static void StripAnyLayers(AnimatorController c, List<AnyLayerSplit> splits)
        {
            foreach (var s in splits)
            {
                var sm = c.layers[s.LayerIndex].stateMachine;
                var any = sm.anyStateTransitions;
                var gone = new HashSet<int>(s.UnitAny.Values.SelectMany(x => x));
                var keep = any.Where((t, i) => !gone.Contains(i)).ToArray();
                var unitStates = Reach(gone.Select(i => any[i].destinationState));
                var baseStates = Reach(keep.Select(t => t.destinationState).Append(sm.defaultState));
                sm.anyStateTransitions = keep;
                foreach (var st in unitStates.Where(x => !baseStates.Contains(x)).ToList()) RemoveState(sm, st);
            }
        }

        /// <summary>否定 (成り立たないとき) を条件のリストで。</summary>
        static IEnumerable<AnimatorCondition> Negate(AnimatorCondition c, AnimatorControllerParameterType type)
        {
            var isInt = type == AnimatorControllerParameterType.Int;
            switch (c.mode)
            {
                case AnimatorConditionMode.If: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.IfNot }; break;
                case AnimatorConditionMode.IfNot: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.If }; break;
                case AnimatorConditionMode.Equals: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.NotEqual, threshold = c.threshold }; break;
                case AnimatorConditionMode.NotEqual: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.Equals, threshold = c.threshold }; break;
                case AnimatorConditionMode.Greater: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.Less, threshold = isInt ? Mathf.Floor(c.threshold) + 1 : c.threshold }; break;
                case AnimatorConditionMode.Less: yield return new AnimatorCondition { parameter = c.parameter, mode = AnimatorConditionMode.Greater, threshold = isInt ? Mathf.Ceil(c.threshold) - 1 : c.threshold }; break;
            }
        }

        static bool Contradicts(List<AnimatorCondition> term)
        {
            foreach (var g in term.GroupBy(c => c.parameter))
            {
                var ok = false;
                for (var v = -2f; v <= 260f && !ok; v += 0.5f) ok = g.All(c => Sat(v, c));
                if (!ok) return true;
            }
            return false;
        }

        static string Sig(AnimatorCondition c) => c.parameter + "|" + c.mode + "|" + c.threshold;

        static Dictionary<string, AnimatorControllerParameterType> TypesOf(AnimatorController c) =>
            c.parameters.GroupBy(p => p.name).ToDictionary(g => g.Key, g => g.First().type);

        /// <summary>「どの遷移の条件も成り立たない」を、遷移 (かつ) の並び (または) に直す。</summary>
        internal static List<List<AnimatorCondition>> NoneOf(IEnumerable<AnimatorCondition[]> conjs, Dictionary<string, AnimatorControllerParameterType> types, int cap = 64)
        {
            var terms = new List<List<AnimatorCondition>> { new List<AnimatorCondition>() };
            foreach (var conj in conjs)
            {
                var lits = conj.SelectMany(c => Negate(c, types.TryGetValue(c.parameter, out var ty) ? ty : AnimatorControllerParameterType.Float)).ToList();
                if (lits.Count == 0) return null;
                var next = new List<List<AnimatorCondition>>();
                foreach (var t in terms)
                foreach (var l in lits)
                {
                    var n = t.Where(x => Sig(x) != Sig(l)).ToList();
                    n.Add(l);
                    if (Contradicts(n)) continue;
                    next.Add(n);
                }
                next = next.GroupBy(t => string.Join("&", t.Select(Sig).OrderBy(s => s))).Select(g => g.First()).ToList();
                next = next.Where(t => !next.Any(o => o != t && o.Count < t.Count && o.All(x => t.Any(y => Sig(y) == Sig(x))))).ToList();
                if (next.Count > cap) return null;
                terms = next;
            }
            return terms;
        }

        /// <summary>部品の差分 (Gesture): 元を写した c を、layerIndex のレイヤーの「部品の Any State 遷移とその先のステート」だけにする。</summary>
        internal static void BuildAnyPatch(AnimatorController c, AnyLayerSplit s, string unit, StringBuilder log)
        {
            KeepLayer(c, s.LayerIndex);
            var sm = c.layers[0].stateMachine;
            var any = sm.anyStateTransitions;
            var keep = s.UnitAny[unit].Select(i => any[i]).ToArray();
            var used = Reach(keep.Select(t => t.destinationState));
            sm.anyStateTransitions = keep;
            foreach (var st in States(sm).Select(x => x.state).Where(x => !used.Contains(x)).ToList()) RemoveState(sm, st);
            sm.entryTransitions = new AnimatorTransition[0];
            log.AppendLine("・差分 " + s.LayerName + " / " + unit + ": ステート " + used.Count + "・遷移 " + keep.Length);
        }

        /// <summary>部品の上書きの層 (元のコントローラーを写した c の中で、layerIndex のレイヤーだけを残して作り直す)。</summary>
        internal static bool BuildOverrideLayer(AnimatorController c, AnyLayerSplit s, string unit, StringBuilder log)
        {
            KeepLayer(c, s.LayerIndex);
            var layers = c.layers;
            var layer = layers[0];
            var sm = layer.stateMachine;
            var any = sm.anyStateTransitions;
            var mine = s.UnitAny[unit];
            var keep = mine.Select(i => any[i]).ToArray();
            var types = TypesOf(c);
            var none = NoneOf(keep.Select(t => t.conditions), types);
            if (none == null)
            {
                log.AppendLine("・" + s.LayerName + " の " + unit + " は「成り立たないとき」を作れないので分けない");
                return false;
            }
            var used = Reach(keep.Select(t => t.destinationState));
            sm.anyStateTransitions = keep;
            foreach (var st in States(sm).Select(x => x.state).Where(x => !used.Contains(x)).ToList()) RemoveState(sm, st);
            var empty = sm.AddState("(なし)", new Vector3(30, -120, 0));
            empty.writeDefaultValues = false;
            empty.motion = null;
            sm.defaultState = empty;
            foreach (var term in none)
            {
                var t = sm.AddAnyStateTransition(empty);
                t.conditions = term.ToArray();
                t.canTransitionToSelf = false;
                t.hasExitTime = false;
                t.duration = s.BaseDuration;
                t.name = "(なし)";
            }
            layer.name = s.LayerName + " (" + unit.Substring(unit.LastIndexOf('/') + 1) + ")";
            layers[0] = layer;
            c.layers = layers;
            return true;
        }

        internal sealed class ChainSplit
        {
            public int LayerIndex;
            public string LayerName;
            /// <summary>ステートの持ち主 (土台は入れない)。</summary>
            public readonly Dictionary<string, string> StateUnit = new Dictionary<string, string>();
            public readonly Dictionary<(string, int), string> TransUnit = new Dictionary<(string, int), string>();
            public readonly Dictionary<int, string> AnyUnit = new Dictionary<int, string>();
            public readonly Dictionary<string, List<string>> Replace = new Dictionary<string, List<string>>();
            public readonly Dictionary<string, List<string>> Remove = new Dictionary<string, List<string>>();
            public IEnumerable<string> Units => StateUnit.Values.Concat(TransUnit.Values).Concat(AnyUnit.Values).Distinct();
        }

        internal static ChainSplit AnalyzeChain(AnimatorController c, string layerName, Owners o, MARebuildAvatarDef def, StringBuilder log)
        {
            var li = Array.FindIndex(c.layers, l => l.name == layerName);
            if (li < 0) return null;
            var sm = c.layers[li].stateMachine;
            var all = States(sm).ToList();
            var keyOf = all.ToDictionary(x => x.state, x => x.key);
            var split = new ChainSplit { LayerIndex = li, LayerName = layerName };

            var items = new List<((string, int) id, Own own)>();
            foreach (var (key, st, _) in all)
                for (var i = 0; i < st.transitions.Length; i++)
                {
                    var own = OwnerOf(st.transitions[i].conditions, o);
                    if (own == null) continue;
                    if (own.Value.Unit == null) { log.AppendLine("・Action の " + key + " → " + st.transitions[i].destinationState?.name + " は大項目をまたぐので土台"); continue; }
                    items.Add(((key, i), own.Value));
                }
            var anyItems = new List<(int, Own)>();
            for (var i = 0; i < sm.anyStateTransitions.Length; i++)
            {
                var own = OwnerOf(sm.anyStateTransitions[i].conditions, o);
                if (own != null && own.Value.Unit != null) anyItems.Add((i, own.Value));
            }
            var tOwn = Normalize(items, o);
            var aOwn = Normalize(anyItems, o);

            bool IsUnitT(AnimatorState st, int i) => tOwn.ContainsKey((keyOf[st], i));
            var baseSet = new HashSet<AnimatorState>();
            var q = new Queue<AnimatorState>();
            q.Enqueue(sm.defaultState);
            for (var i = 0; i < sm.anyStateTransitions.Length; i++) if (!aOwn.ContainsKey(i)) q.Enqueue(sm.anyStateTransitions[i].destinationState);
            while (q.Count > 0)
            {
                var s = q.Dequeue();
                if (s == null || !baseSet.Add(s)) continue;
                for (var i = 0; i < s.transitions.Length; i++)
                    if (!IsUnitT(s, i) && s.transitions[i].destinationState != null) q.Enqueue(s.transitions[i].destinationState);
            }
            var reach = new Dictionary<AnimatorState, HashSet<string>>();
            void Spread(AnimatorState start, string unit)
            {
                var qq = new Queue<AnimatorState>(); qq.Enqueue(start);
                while (qq.Count > 0)
                {
                    var s = qq.Dequeue();
                    if (s == null || baseSet.Contains(s)) continue;
                    if (!reach.TryGetValue(s, out var us)) reach[s] = us = new HashSet<string>();
                    if (!us.Add(unit)) continue;
                    foreach (var t in s.transitions) qq.Enqueue(t.destinationState);
                }
            }
            foreach (var kv in tOwn)
            {
                var st = all.First(x => x.key == kv.Key.Item1).state;
                Spread(st.transitions[kv.Key.Item2].destinationState, kv.Value);
            }
            foreach (var kv in aOwn) Spread(sm.anyStateTransitions[kv.Key].destinationState, kv.Value);
            foreach (var kv in reach)
            {
                var u = Lca(kv.Value);
                if (u == null) { log.AppendLine("・Action の " + keyOf[kv.Key] + " は複数の大項目から来るので土台"); continue; }
                split.StateUnit[keyOf[kv.Key]] = u;
            }
            foreach (var kv in tOwn) if (baseSet.Contains(all.First(x => x.key == kv.Key.Item1).state)) split.TransUnit[kv.Key] = kv.Value;
            foreach (var kv in aOwn) split.AnyUnit[kv.Key] = kv.Value;

            if (!string.IsNullOrEmpty(def.CustomAfkUnit))
            {
                var entry = all.FirstOrDefault(x => x.key == def.AfkEntryState).state;
                if (entry != null)
                {
                    var stop = new HashSet<string>(def.AfkStopStates);
                    var chain = new List<AnimatorState>();
                    var qq = new Queue<AnimatorState>(); qq.Enqueue(entry);
                    while (qq.Count > 0)
                    {
                        var s = qq.Dequeue();
                        if (s == null || chain.Contains(s) || stop.Contains(keyOf[s])) continue;
                        chain.Add(s);
                        foreach (var t in s.transitions) qq.Enqueue(t.destinationState);
                    }
                    split.Replace[def.CustomAfkUnit] = new List<string> { def.AfkEntryState };
                    split.Remove[def.CustomAfkUnit] = new List<string> { def.StandardAfkLoopState };
                    foreach (var s in chain.Skip(1)) split.StateUnit[keyOf[s]] = def.CustomAfkUnit;
                    log.AppendLine("・独自の AFK (" + string.Join(", ", chain.Select(s => keyOf[s])) + ") を " + def.CustomAfkUnit + " へ、土台は標準の AFK");
                }
            }
            return split;
        }

        static void CopyBehaviours(AnimatorState from, AnimatorState to, Object container)
        {
            var list = new List<StateMachineBehaviour>();
            foreach (var b in from.behaviours)
            {
                if (b == null) continue;
                var nb = (StateMachineBehaviour)ScriptableObject.CreateInstance(b.GetType());
                EditorUtility.CopySerialized(b, nb);
                nb.hideFlags = HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(nb, container);
                list.Add(nb);
            }
            to.behaviours = list.ToArray();
        }

        /// <summary>土台の Action: 部品のステートと遷移を外し、独自の AFK を標準の AFK にする。</summary>
        internal static void StripChain(AnimatorController c, ChainSplit s, MARebuildAvatarDef def, AnimatorController standard, StringBuilder log)
        {
            var sm = c.layers[s.LayerIndex].stateMachine;
            var all = States(sm).ToList();
            var byKey = all.ToDictionary(x => x.key, x => x.state);
            foreach (var (key, st, _) in all)
            {
                var t = st.transitions;
                var keep = t.Where((tr, i) => !s.TransUnit.ContainsKey((key, i))).ToArray();
                if (keep.Length != t.Length) st.transitions = keep;
            }
            sm.anyStateTransitions = sm.anyStateTransitions.Where((tr, i) => !s.AnyUnit.ContainsKey(i)).ToArray();
            foreach (var kv in s.StateUnit) if (byKey.TryGetValue(kv.Key, out var st)) RemoveState(sm, st);
            void Prune(AnimatorStateMachine m)
            {
                foreach (var cs in m.stateMachines.ToList())
                {
                    Prune(cs.stateMachine);
                    if (cs.stateMachine.states.Length == 0 && cs.stateMachine.stateMachines.Length == 0) m.RemoveStateMachine(cs.stateMachine);
                }
            }
            Prune(sm);
            if (!string.IsNullOrEmpty(def.CustomAfkUnit) && byKey.TryGetValue(def.AfkEntryState, out var entry) && standard != null)
            {
                var ssm = standard.layers[0].stateMachine;
                var sEntry = ssm.states.FirstOrDefault(x => x.state.name == def.AfkEntryState).state;
                var sLoop = ssm.states.FirstOrDefault(x => x.state.name == def.StandardAfkLoopState).state;
                if (sEntry != null && sLoop != null)
                {
                    entry.motion = sEntry.motion;
                    CopyBehaviours(sEntry, entry, c);
                    var loop = sm.AddState(def.StandardAfkLoopState, new Vector3(600, 400, 0));
                    loop.motion = sLoop.motion;
                    loop.writeDefaultValues = entry.writeDefaultValues;
                    CopyBehaviours(sLoop, loop, c);
                    entry.transitions = new AnimatorStateTransition[0];
                    var t1 = entry.AddTransition(loop);
                    var st1 = sEntry.transitions[0];
                    t1.hasExitTime = st1.hasExitTime; t1.exitTime = st1.exitTime; t1.duration = st1.duration; t1.hasFixedDuration = st1.hasFixedDuration;
                    t1.name = "#000";
                    var blendOut = byKey.TryGetValue(def.AfkStopStates[0], out var bo) ? bo : null;
                    if (blendOut != null)
                    {
                        var st2 = sLoop.transitions[0];
                        var t2 = loop.AddTransition(blendOut);
                        t2.conditions = st2.conditions;
                        t2.hasExitTime = st2.hasExitTime; t2.exitTime = st2.exitTime; t2.duration = st2.duration; t2.hasFixedDuration = st2.hasFixedDuration;
                        t2.name = "#000";
                    }
                    log.AppendLine("・土台の AFK を標準 (" + sEntry.motion?.name + ") にした");
                }
            }
        }

        /// <summary>部品の差分の Action (元を写した c を、部品のステート + つなぎ目だけにする)。</summary>
        internal static void BuildPatch(AnimatorController c, ChainSplit s, string unit, StringBuilder log)
        {
            KeepLayer(c, s.LayerIndex);
            var sm = c.layers[0].stateMachine;
            var all = States(sm).ToList();
            var keyOf = all.ToDictionary(x => x.state, x => x.key);
            var mine = new HashSet<string>(s.StateUnit.Where(kv => kv.Value == unit).Select(kv => kv.Key));
            var replace = s.Replace.TryGetValue(unit, out var rl) ? new HashSet<string>(rl) : new HashSet<string>();
            mine.UnionWith(replace);
            var anchors = new HashSet<string>();
            foreach (var (key, st, _) in all)
            {
                if (mine.Contains(key))
                {
                    foreach (var t in st.transitions) if (t.destinationState != null && !mine.Contains(keyOf[t.destinationState])) anchors.Add(keyOf[t.destinationState]);
                    continue;
                }
                for (var i = 0; i < st.transitions.Length; i++)
                    if (s.TransUnit.TryGetValue((key, i), out var u) && u == unit) anchors.Add(key);
            }
            foreach (var kv in s.AnyUnit.Where(kv => kv.Value == unit))
            {
                var d = sm.anyStateTransitions[kv.Key].destinationState;
                if (d != null && !mine.Contains(keyOf[d])) anchors.Add(keyOf[d]);
            }
            foreach (var (key, st, _) in all)
            {
                if (mine.Contains(key)) continue;
                if (!anchors.Contains(key)) continue;
                st.motion = null;
                st.behaviours = new StateMachineBehaviour[0];
                var t = st.transitions;
                st.transitions = t.Where((tr, i) => s.TransUnit.TryGetValue((key, i), out var u) && u == unit).ToArray();
            }
            sm.anyStateTransitions = sm.anyStateTransitions.Where((tr, i) => s.AnyUnit.TryGetValue(i, out var u) && u == unit).ToArray();
            foreach (var (key, st, _) in all) if (!mine.Contains(key) && !anchors.Contains(key)) RemoveState(sm, st);
            void Prune(AnimatorStateMachine m)
            {
                foreach (var cs in m.stateMachines.ToList())
                {
                    Prune(cs.stateMachine);
                    if (cs.stateMachine.states.Length == 0 && cs.stateMachine.stateMachines.Length == 0) m.RemoveStateMachine(cs.stateMachine);
                }
            }
            Prune(sm);
            sm.entryTransitions = new AnimatorTransition[0];
            log.AppendLine("・Action の差分 " + unit + ": ステート " + mine.Count + " (置き換え " + replace.Count + ")・つなぎ目 " + anchors.Count + " (" + string.Join(", ", anchors.OrderBy(x => x)) + ")");
        }
    }
}
