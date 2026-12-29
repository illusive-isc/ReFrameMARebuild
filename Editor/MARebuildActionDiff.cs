using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>Action を「VRChat SDK の見本 (vrc_AvatarV3ActionLayer) + 塊ごとの差分」に分ける。</summary>
    internal static class MARebuildActionDiff
    {
        internal static string CondSig(IEnumerable<AnimatorCondition> cs) =>
            string.Join("&", cs.Select(c => c.parameter + " " + c.mode + " " + c.threshold.ToString("R", CultureInfo.InvariantCulture)));

        static string DestName(AnimatorTransitionBase t) =>
            t.isExit ? "Exit" : t.destinationState != null ? t.destinationState.name : t.destinationStateMachine != null ? "SM:" + t.destinationStateMachine.name : "?";

        internal static string Sig(AnimatorTransitionBase t) => DestName(t) + "|" + CondSig(t.conditions);

        /// <summary>遷移の設定まで含めた中身 (同じかどうか)。</summary>
        static string Full(AnimatorStateTransition t) =>
            Sig(t) + "|et=" + (t.hasExitTime ? t.exitTime.ToString("R", CultureInfo.InvariantCulture) : "-") + "|dur=" + t.duration.ToString("R", CultureInfo.InvariantCulture)
            + (t.hasFixedDuration ? "s" : "n") + "|off=" + t.offset.ToString("R", CultureInfo.InvariantCulture) + "|int=" + t.interruptionSource + "|ord=" + t.orderedInterruption
            + "|self=" + t.canTransitionToSelf + "|mute=" + t.mute + "|solo=" + t.solo;

        static string Short(AnimatorStateTransition t) =>
            DestName(t) + " [" + (t.conditions.Length == 0 ? "条件なし" : CondSig(t.conditions)) + (t.hasExitTime ? ", 終わり " + t.exitTime.ToString("0.##", CultureInfo.InvariantCulture) : "")
            + ", " + t.duration.ToString("0.###", CultureInfo.InvariantCulture) + (t.hasFixedDuration ? "秒" : "") + "]";

        static string Dump(Object o)
        {
            var so = new SerializedObject(o);
            var it = so.GetIterator();
            var parts = new List<string> { o.GetType().Name };
            var enter = true;
            while (it.Next(enter))
            {
                enter = true;
                switch (it.name)
                {
                    case "m_Script": case "m_ObjectHideFlags": case "m_CorrespondingSourceObject": case "m_PrefabInstance": case "m_PrefabAsset":
                    case "m_Name": case "m_EditorHideFlags": case "m_EditorClassIdentifier": case "m_GameObject": case "m_Enabled": case "debugString":
                        enter = false; continue;
                }
                switch (it.propertyType)
                {
                    case SerializedPropertyType.Integer: case SerializedPropertyType.Enum: parts.Add(it.name + "=" + it.intValue); break;
                    case SerializedPropertyType.Boolean: parts.Add(it.name + "=" + (it.boolValue ? 1 : 0)); break;
                    case SerializedPropertyType.Float: parts.Add(it.name + "=" + it.floatValue.ToString("R", CultureInfo.InvariantCulture)); break;
                    case SerializedPropertyType.String: parts.Add(it.name + "=" + it.stringValue); break;
                }
            }
            return string.Join(" ", parts);
        }

        /// <summary>ビヘイビアが書く・読むパラメーター名 (文字の項目 name / source / parameter)。</summary>
        static HashSet<string> ParamsIn(Object o)
        {
            var res = new HashSet<string>();
            var it = new SerializedObject(o).GetIterator();
            while (it.Next(true))
                if (it.propertyType == SerializedPropertyType.String && (it.name == "name" || it.name == "source" || it.name == "parameter") && !string.IsNullOrEmpty(it.stringValue))
                    res.Add(it.stringValue);
            return res;
        }

        static string Settings(AnimatorState s, bool withWd) =>
            "motion=" + (s.motion != null ? AssetDatabase.GetAssetPath(s.motion) + ":" + s.motion.name : "-") + " speed=" + s.speed + "/" + (s.speedParameterActive ? s.speedParameter : "-")
            + " cycle=" + s.cycleOffset + "/" + (s.cycleOffsetParameterActive ? s.cycleOffsetParameter : "-") + " mirror=" + s.mirror + "/" + (s.mirrorParameterActive ? s.mirrorParameter : "-")
            + " ik=" + s.iKOnFeet + " tag=" + s.tag + " time=" + (s.timeParameterActive ? s.timeParameter : "-") + (withWd ? " wd=" + s.writeDefaultValues : "");

        static string SettingsNoMirror(AnimatorState s, bool withWd)
        {
            var m = s.mirror; var a = s.mirrorParameterActive; var n = s.mirrorParameter;
            var str = Settings(s, withWd);
            var tag = " mirror=" + m + "/" + (a ? n : "-");
            return str.Replace(tag, " mirror=?");
        }

        static List<(string key, AnimatorState st)> States(AnimatorStateMachine sm) =>
            MARebuildSplit.States(sm).Select(x => (x.key, x.state)).ToList();

        internal sealed class ChunkPlan
        {
            public ActionChunk Chunk;
            /// <summary>元から丸ごと持っていくステート (足すもの + 置き換えるもの)。</summary>
            public readonly HashSet<string> Own = new HashSet<string>();
            public readonly List<string> Replace = new List<string>();
            public readonly List<string> Remove = new List<string>();
            public readonly List<string> ReplaceContent = new List<string>();
            public readonly Dictionary<string, List<int>> AddT = new Dictionary<string, List<int>>();
            public readonly Dictionary<string, List<(int idx, string sig)>> ModT = new Dictionary<string, List<(int, string)>>();
            public readonly List<string> RemoveT = new List<string>();
            public readonly Dictionary<string, List<int>> AddB = new Dictionary<string, List<int>>();
            public int WriteDefaults = -1;
            public readonly List<string> Lines = new List<string>();

            public bool IsEmpty => Own.Count == 0 && Remove.Count == 0 && ReplaceContent.Count == 0 && AddT.Count == 0 && ModT.Count == 0 && RemoveT.Count == 0 && AddB.Count == 0 && WriteDefaults < 0;

            internal void Add<T>(Dictionary<string, List<T>> d, string k, T v)
            {
                if (!d.TryGetValue(k, out var l)) d[k] = l = new List<T>();
                l.Add(v);
            }
        }

        internal sealed class Result
        {
            public int LayerIndex;
            public string LayerName;
            public AnimatorController Original, Sample;
            public readonly List<ChunkPlan> Plans = new List<ChunkPlan>();
            public readonly List<string> Same = new List<string>();
            public readonly List<string> Warnings = new List<string>();
            public string Report;
        }

        internal static Result Analyze(AnimatorController orig, string layerName, AnimatorController sample, ActionChunk[] chunks)
        {
            var r = new Result { Original = orig, Sample = sample, LayerName = layerName };
            r.LayerIndex = System.Array.FindIndex(orig.layers, l => l.name == layerName);
            if (r.LayerIndex < 0) { r.Report = "元の Action に " + layerName + " レイヤーがありません。"; return r; }
            var sLi = System.Array.FindIndex(sample.layers, l => l.name == layerName);
            if (sLi < 0) sLi = 0;
            var oSm = orig.layers[r.LayerIndex].stateMachine;
            var sSm = sample.layers[sLi].stateMachine;
            var oAll = States(oSm);
            var sAll = States(sSm);
            var oBy = oAll.GroupBy(x => x.key).ToDictionary(g => g.Key, g => g.First().st);
            var sBy = sAll.GroupBy(x => x.key).ToDictionary(g => g.Key, g => g.First().st);
            var oKey = oAll.ToDictionary(x => x.st, x => x.key);

            var ordered = chunks.OrderBy(c => c.Order).ToList();
            foreach (var c in ordered) r.Plans.Add(new ChunkPlan { Chunk = c });
            var def = r.Plans.FirstOrDefault(p => p.Chunk.Default) ?? r.Plans.FirstOrDefault();
            if (def == null) { r.Report = "塊がありません。"; return r; }

            ChunkPlan ByParams(IEnumerable<string> ps)
            {
                var set = new HashSet<string>(ps);
                foreach (var p in r.Plans)
                    if (!p.Chunk.Default && p.Chunk.Params.Any(set.Contains)) return p;
                return null;
            }
            ChunkPlan ByConds(IEnumerable<AnimatorCondition> cs)
            {
                var list = cs.ToList();
                foreach (var p in r.Plans)
                    if (!p.Chunk.Default && p.Chunk.Values.Length > 0 && list.Any(c => c.parameter == p.Chunk.RangeParam
                        && (c.mode == AnimatorConditionMode.Equals || c.mode == AnimatorConditionMode.NotEqual)
                        && p.Chunk.Values.Any(v => Mathf.Approximately(v, c.threshold)))) return p;
                foreach (var p in r.Plans)
                {
                    if (p.Chunk.Default) continue;
                    if (list.Any(c => p.Chunk.Params.Contains(c.parameter))) return p;
                    if (!string.IsNullOrEmpty(p.Chunk.RangeParam) && p.Chunk.Values.Length == 0 &&
                        list.Any(c => c.parameter == p.Chunk.RangeParam && c.threshold >= p.Chunk.RangeMin - 1 && c.threshold <= p.Chunk.RangeMax)) return p;
                }
                return null;
            }

            var wdOwner = r.Plans.FirstOrDefault(p => p.Chunk.OwnsWriteDefaults);
            var oWd = oAll.Select(x => x.st.writeDefaultValues).Distinct().ToList();
            var ignoreWd = false;
            if (wdOwner != null && oWd.Count == 1 && sAll.Any(x => x.st.writeDefaultValues != oWd[0]))
            {
                wdOwner.WriteDefaults = oWd[0] ? 1 : 0;
                wdOwner.Lines.Add("Write Defaults を全部のステートで " + (oWd[0] ? "オン" : "オフ") + " にする (見本は " + string.Join("/", sAll.Select(x => x.st.writeDefaultValues ? "オン" : "オフ").Distinct()) + ")");
                ignoreWd = true;
            }

            var sOwner = new Dictionary<string, ChunkPlan>();
            foreach (var p in r.Plans)
                foreach (var root in p.Chunk.SampleRootStates)
                {
                    if (!sBy.TryGetValue(root, out var rs)) { r.Warnings.Add(p.Chunk.Name + " の根 " + root + " が見本にありません"); continue; }
                    var q = new Queue<AnimatorState>(); q.Enqueue(rs);
                    var sKey = sAll.ToDictionary(x => x.st, x => x.key);
                    while (q.Count > 0)
                    {
                        var s = q.Dequeue();
                        if (s == null || !sKey.TryGetValue(s, out var k) || sOwner.ContainsKey(k)) continue;
                        sOwner[k] = p;
                        foreach (var t in s.transitions) q.Enqueue(t.destinationState);
                    }
                }

            var removedStates = new HashSet<string>();
            var seeds = new List<(AnimatorState dest, ChunkPlan p)>();

            foreach (var (key, ss) in sAll)
            {
                var owner = sOwner.TryGetValue(key, out var ow) ? ow : null;
                if (!oBy.TryGetValue(key, out var os))
                {
                    var p = owner ?? def;
                    p.Remove.Add(key);
                    removedStates.Add(key);
                    p.Lines.Add("ステートを消す: " + key);
                    continue;
                }
                if (owner != null)
                {
                    var same = Settings(ss, !ignoreWd) == Settings(os, !ignoreWd)
                               && ss.behaviours.Select(Dump).SequenceEqual(os.behaviours.Select(Dump))
                               && ss.transitions.Select(Full).SequenceEqual(os.transitions.Select(Full));
                    if (same) { r.Same.Add(key); continue; }
                    owner.Replace.Add(key);
                    owner.Own.Add(key);
                    owner.Lines.Add("ステートを置き換える: " + key + " (モーション " + (ss.motion ? ss.motion.name : "なし") + " → " + (os.motion ? os.motion.name : "なし")
                                    + "、出ていく遷移 " + string.Join(" / ", os.transitions.Select(Short)) + ")");
                    foreach (var t in os.transitions) if (t.destinationState != null) seeds.Add((t.destinationState, owner));
                    continue;
                }

                var changed = false;
                var sb = ss.behaviours.Select(Dump).ToList();
                var ob = os.behaviours.Select(Dump).ToList();
                var unmatchedS = new List<string>(sb);
                var extra = new List<int>();
                for (var i = 0; i < ob.Count; i++)
                {
                    var j = unmatchedS.IndexOf(ob[i]);
                    if (j >= 0) unmatchedS.RemoveAt(j); else extra.Add(i);
                }
                var contentDiff = Settings(ss, !ignoreWd) != Settings(os, !ignoreWd) || unmatchedS.Count > 0;
                foreach (var i in extra)
                {
                    var p = ByParams(ParamsIn(os.behaviours[i]));
                    if (p == null) { contentDiff = true; continue; }
                    p.Add(p.AddB, key, i);
                    p.Lines.Add("ビヘイビアを足す: " + key + " に " + ob[i]);
                    changed = true;
                }
                var otherExtra = extra.Where(i => ByParams(ParamsIn(os.behaviours[i])) == null).ToList();
                if (contentDiff && unmatchedS.Count == 0 && otherExtra.Count == 0 && os.mirrorParameterActive
                    && SettingsNoMirror(ss, !ignoreWd) == SettingsNoMirror(os, !ignoreWd) && ByParams(new[] { os.mirrorParameter }) is ChunkPlan mp)
                {
                    mp.ReplaceContent.Add(key);
                    mp.Lines.Add("中身だけ置き換える: " + key + " (左右反転を " + (ss.mirrorParameterActive ? ss.mirrorParameter : ss.mirror ? "常にオン" : "なし") + " → " + os.mirrorParameter + ")");
                    contentDiff = false;
                    changed = true;
                }
                if (contentDiff)
                {
                    def.ReplaceContent.Add(key);
                    var why = new List<string>();
                    if (Settings(ss, !ignoreWd) != Settings(os, !ignoreWd)) why.Add("設定 " + Settings(ss, !ignoreWd) + " → " + Settings(os, !ignoreWd));
                    foreach (var u in unmatchedS) why.Add("見本の " + u);
                    foreach (var i in extra) if (ByParams(ParamsIn(os.behaviours[i])) == null) why.Add("元の " + ob[i]);
                    def.Lines.Add("中身だけ置き換える: " + key + " (" + string.Join("; ", why) + ")");
                    changed = true;
                }

                if (PairTransitions(r, key, ss.transitions, os.transitions, def, ByConds, removedStates, seeds)) changed = true;
                if (!changed) r.Same.Add(key);
            }
            PairTransitions(r, "Any", sSm.anyStateTransitions, oSm.anyStateTransitions, def, ByConds, removedStates, seeds);
            foreach (var p in r.Plans) p.RemoveT.RemoveAll(x => removedStates.Contains(x.Split('|')[1]));

            var newOwner = new Dictionary<AnimatorState, HashSet<ChunkPlan>>();
            void Spread(AnimatorState start, ChunkPlan p)
            {
                var q = new Queue<AnimatorState>(); q.Enqueue(start);
                while (q.Count > 0)
                {
                    var s = q.Dequeue();
                    if (s == null || !oKey.TryGetValue(s, out var k) || sBy.ContainsKey(k)) continue;
                    if (!newOwner.TryGetValue(s, out var set)) newOwner[s] = set = new HashSet<ChunkPlan>();
                    if (!set.Add(p)) continue;
                    foreach (var t in s.transitions) q.Enqueue(t.destinationState);
                }
            }
            foreach (var (d, p) in seeds) Spread(d, p);
            foreach (var (key, os) in oAll)
            {
                if (sBy.ContainsKey(key)) continue;
                ChunkPlan p;
                if (!newOwner.TryGetValue(os, out var set))
                {
                    p = def;
                    r.Warnings.Add("新しいステート " + key + " はどの遷移からも入らないので " + def.Chunk.Name + " へ");
                }
                else
                {
                    p = r.Plans.First(set.Contains);
                    if (set.Count > 1) r.Warnings.Add("新しいステート " + key + " は " + string.Join("・", set.Select(x => x.Chunk.Name)) + " から入るので " + p.Chunk.Name + " へ");
                }
                p.Own.Add(key);
                p.Lines.Add("ステートを足す: " + key + " (モーション " + (os.motion ? os.motion.name : "なし") + "、出ていく遷移 " + string.Join(" / ", os.transitions.Select(Short)) + ")");
            }

            CheckOrder(r, sSm, oSm, sBy, oBy, removedStates);
            r.Report = BuildReport(r);
            return r;
        }

        /// <summary>見本と元の遷移を突き合わせ、違いを塊へ。</summary>
        static bool PairTransitions(Result r, string key, AnimatorStateTransition[] st, AnimatorStateTransition[] ot, ChunkPlan def,
            System.Func<IEnumerable<AnimatorCondition>, ChunkPlan> byConds, HashSet<string> removedStates, List<(AnimatorState, ChunkPlan)> seeds)
        {
            var changed = false;
            var sLeft = Enumerable.Range(0, st.Length).ToList();
            var oLeft = Enumerable.Range(0, ot.Length).ToList();
            foreach (var i in oLeft.ToList())
            {
                var j = sLeft.Where(x => Full(st[x]) == Full(ot[i])).DefaultIfEmpty(-1).First();
                if (j >= 0) { sLeft.Remove(j); oLeft.Remove(i); }
            }
            foreach (var i in oLeft.ToList())
            {
                var j = sLeft.Where(x => DestName(st[x]) == DestName(ot[i])).DefaultIfEmpty(-1).First();
                if (j < 0) continue;
                sLeft.Remove(j); oLeft.Remove(i);
                var sc = st[j].conditions.Select(c => CondSig(new[] { c })).ToList();
                var oc = ot[i].conditions.Select(c => CondSig(new[] { c })).ToList();
                var diff = st[j].conditions.Where(c => !oc.Contains(CondSig(new[] { c }))).Concat(ot[i].conditions.Where(c => !sc.Contains(CondSig(new[] { c }))));
                var p = byConds(diff) ?? def;
                p.Add(p.ModT, key, (i, Sig(st[j])));
                p.Lines.Add("遷移を変える: " + key + " → " + Short(st[j]) + " を " + Short(ot[i]) + " に");
                if (ot[i].destinationState != null) seeds.Add((ot[i].destinationState, p));
                changed = true;
            }
            foreach (var j in sLeft)
            {
                var p = byConds(st[j].conditions) ?? def;
                p.RemoveT.Add(key + "|" + Sig(st[j]));
                if (!removedStates.Contains(DestName(st[j]))) p.Lines.Add("遷移を消す: " + key + " → " + Short(st[j]));
                changed = true;
            }
            foreach (var i in oLeft)
            {
                var p = byConds(ot[i].conditions) ?? def;
                p.Add(p.AddT, key, i);
                p.Lines.Add("遷移を足す: " + key + " → " + Short(ot[i]));
                if (ot[i].destinationState != null) seeds.Add((ot[i].destinationState, p));
                changed = true;
            }
            return changed;
        }

        /// <summary>見本に差分を順に当てたときの遷移の並びが、元と同じになるか (ずれたら警告)。</summary>
        static void CheckOrder(Result r, AnimatorStateMachine sSm, AnimatorStateMachine oSm, Dictionary<string, AnimatorState> sBy, Dictionary<string, AnimatorState> oBy, HashSet<string> removedStates)
        {
            var keys = sBy.Keys.Where(oBy.ContainsKey).Concat(new[] { "Any" });
            foreach (var key in keys)
            {
                var sts = key == "Any" ? sSm.anyStateTransitions : sBy[key].transitions;
                var ots = key == "Any" ? oSm.anyStateTransitions : oBy[key].transitions;
                if (r.Plans.Any(p => p.Replace.Contains(key))) continue;
                var list = sts.Select(t => (s: Sig(t), o: -1)).ToList();
                var oUsed = new HashSet<int>();
                for (var k = 0; k < list.Count; k++)
                {
                    var full = Full(sts[k]);
                    var i = Enumerable.Range(0, ots.Length).Where(x => !oUsed.Contains(x) && Full(ots[x]) == full).DefaultIfEmpty(-1).First();
                    if (i >= 0) { list[k] = (null, i); oUsed.Add(i); }
                }
                foreach (var p in r.Plans)
                {
                    if (p.ModT.TryGetValue(key, out var mods))
                        foreach (var (idx, sig) in mods)
                        {
                            var k = list.FindIndex(x => x.s == sig);
                            if (k >= 0) list[k] = (null, idx);
                        }
                    if (p.AddT.TryGetValue(key, out var adds))
                        foreach (var idx in adds.OrderBy(x => x)) list.Add((null, idx));
                    foreach (var rt in p.RemoveT.Where(x => x.StartsWith(key + "|")))
                    {
                        var k = list.FindIndex(x => x.s == rt.Substring(key.Length + 1));
                        if (k >= 0) list.RemoveAt(k);
                    }
                }
                list.RemoveAll(x => x.s != null && removedStates.Contains(x.s.Split('|')[0]));
                var got = list.Select(x => x.o).ToList();
                var want = Enumerable.Range(0, ots.Length).ToList();
                if (!got.SequenceEqual(want))
                    r.Warnings.Add("遷移の並びが元と変わる: " + key + " (当てた後 " + string.Join(",", got) + " / 元 " + string.Join(",", want) + ")");
            }
        }

        static string BuildReport(Result r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Action を見本と比べた結果");
            sb.AppendLine("元: " + AssetDatabase.GetAssetPath(r.Original) + " › " + r.LayerName);
            sb.AppendLine("見本: " + AssetDatabase.GetAssetPath(r.Sample));
            sb.AppendLine();
            sb.AppendLine("見本と同じステート (" + r.Same.Count + "): " + string.Join(", ", r.Same));
            foreach (var p in r.Plans)
            {
                sb.AppendLine();
                sb.AppendLine("== " + p.Chunk.Name + " (" + p.Chunk.Unit + "、当てる順 " + p.Chunk.Order + ")" + (p.IsEmpty ? " 違いなし" : ""));
                foreach (var l in p.Lines) sb.AppendLine("  " + l);
            }
            sb.AppendLine();
            if (r.Warnings.Count == 0) sb.AppendLine("注意: なし (当てた後の遷移の並びは全部元と同じ)");
            else foreach (var w in r.Warnings) sb.AppendLine("注意: " + w);
            return sb.ToString();
        }

        /// <summary>元を写した c を、塊 p の差分だけにする。</summary>
        internal static void BuildPatch(AnimatorController c, Result r, ChunkPlan p)
        {
            MARebuildSplit.KeepLayer(c, r.LayerIndex);
            MARebuildSplit.NameTransitions(c);
            var sm = c.layers[0].stateMachine;
            var all = States(sm);
            var keyOf = all.ToDictionary(x => x.st, x => x.key);
            var by = all.ToDictionary(x => x.key, x => x.st);
            var replaceContent = new HashSet<string>(p.ReplaceContent);

            var otherB = new Dictionary<string, HashSet<int>>();
            foreach (var x in r.Plans.Where(x => x != p))
                foreach (var kv in x.AddB)
                {
                    if (!otherB.TryGetValue(kv.Key, out var set)) otherB[kv.Key] = set = new HashSet<int>();
                    set.UnionWith(kv.Value);
                }

            var anchors = new HashSet<string>(p.AddT.Keys.Concat(p.ModT.Keys).Concat(p.AddB.Keys).Concat(replaceContent).Where(k => k != "Any" && !p.Own.Contains(k)));
            void Dest(AnimatorStateTransition t) { if (t.destinationState != null && !p.Own.Contains(keyOf[t.destinationState])) anchors.Add(keyOf[t.destinationState]); }
            foreach (var k in p.Own) foreach (var t in by[k].transitions) Dest(t);
            foreach (var kv in p.AddT) foreach (var i in kv.Value) Dest(kv.Key == "Any" ? sm.anyStateTransitions[i] : by[kv.Key].transitions[i]);
            foreach (var kv in p.ModT) foreach (var (i, _) in kv.Value) Dest(kv.Key == "Any" ? sm.anyStateTransitions[i] : by[kv.Key].transitions[i]);

            AnimatorStateTransition[] Pick(AnimatorStateTransition[] ts, string key)
            {
                var res = new List<AnimatorStateTransition>();
                var mods = p.ModT.TryGetValue(key, out var m) ? m : new List<(int idx, string sig)>();
                var adds = p.AddT.TryGetValue(key, out var a) ? a : new List<int>();
                for (var i = 0; i < ts.Length; i++)
                {
                    var mod = mods.FirstOrDefault(x => x.idx == i);
                    if (mod.sig != null) { ts[i].name = "~" + mod.sig; res.Add(ts[i]); }
                    else if (adds.Contains(i)) res.Add(ts[i]);
                }
                return res.ToArray();
            }

            foreach (var (key, st) in all)
            {
                if (p.Own.Contains(key)) continue;
                if (!anchors.Contains(key)) continue;
                if (replaceContent.Contains(key))
                {
                    if (otherB.TryGetValue(key, out var ob)) st.behaviours = st.behaviours.Where((b, i) => !ob.Contains(i)).ToArray();
                }
                else
                {
                    st.motion = null;
                    var mine = p.AddB.TryGetValue(key, out var bl) ? new HashSet<int>(bl) : new HashSet<int>();
                    st.behaviours = st.behaviours.Where((b, i) => mine.Contains(i)).ToArray();
                }
                st.transitions = Pick(st.transitions, key);
            }
            sm.anyStateTransitions = Pick(sm.anyStateTransitions, "Any");
            foreach (var (key, st) in all) if (!p.Own.Contains(key) && !anchors.Contains(key)) MARebuildSplit.RemoveState(sm, st);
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
        }

        internal static AnimatorController OriginalAction(MARebuildAvatarDef def)
        {
            var path = MARebuildGuid.PathOf(def.PrefabGuid);
            var go = path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
            var desc = go != null ? go.GetComponent<VRCAvatarDescriptor>() : null;
            if (desc == null) return null;
            return desc.baseAnimationLayers.Concat(desc.specialAnimationLayers)
                .Where(l => l.type == VRCAvatarDescriptor.AnimLayerType.Action && !l.isDefault)
                .Select(l => l.animatorController as AnimatorController).FirstOrDefault(c => c != null);
        }

        [MenuItem("Tools/ReFrame MA Rebuild/Action を見本と比べる")]
        static void Menu()
        {
            var sb = new StringBuilder();
            foreach (var def in MARebuildAvatars.All.Where(d => d.ActionChunks != null && d.ActionChunks.Length > 0))
            {
                var orig = OriginalAction(def);
                var sp = MARebuildGuid.PathOf(def.StandardActionGuid);
                var sample = sp != null ? AssetDatabase.LoadAssetAtPath<AnimatorController>(sp) : null;
                if (orig == null || sample == null) { sb.AppendLine(def.Label + ": 元の Action か見本がありません"); continue; }
                var r = Analyze(orig, def.ActionLayer, sample, def.ActionChunks);
                var dir = Path.Combine("Logs", "ReFrameMARebuild");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "Action差分_" + def.Key + ".txt");
                File.WriteAllText(file, r.Report, new UTF8Encoding(false));
                Debug.Log(MARebuildGenerator.Log + def.Label + " の Action を見本と比べました → " + Path.GetFullPath(file) + "\n" + r.Report);
                sb.AppendLine(def.Label + ": " + Path.GetFullPath(file) + (r.Warnings.Count > 0 ? " (注意 " + r.Warnings.Count + ")" : ""));
            }
            if (sb.Length == 0) sb.AppendLine("Action を塊に分けるアバターがありません。");
            EditorUtility.DisplayDialog("Action を見本と比べる", sb.ToString(), "OK");
        }
    }
}
