using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>同期パラメーターのビット幅を、使われ方から決める。</summary>
    internal static class MARebuildBits
    {
        internal struct Choice
        {
            public int BitWidth;
            public bool Flipped;
            public string Why;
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

        /// <summary>Float を b ビットで送ったときの値 (flipped: 符号なし [0,1])。</summary>
        internal static float Quantize(float v, int b, bool flipped)
        {
            double n = flipped ? (1 << b) - 2 : (1 << (b - 1)) - 1;
            var lo = flipped ? 0 : -n;
            return (float)(Math.Max(lo, Math.Min(n, Math.Round(v * n, MidpointRounding.AwayFromZero))) / n);
        }

        static bool OnHalf(float v, int b, bool flipped)
        {
            double n = flipped ? (1 << b) - 2 : (1 << (b - 1)) - 1;
            var x = Math.Abs(v * n);
            return Math.Abs(x - Math.Floor(x) - 0.5) < 1e-4;
        }

        /// <summary>元のアバターの使われ方から、ビット幅を変える同期パラメーターを決める (変えない物は入れない)。</summary>
        internal static Dictionary<string, Choice> Plan(GameObject prefab, VRCAvatarDescriptor desc, StringBuilder log)
        {
            var res = new Dictionary<string, Choice>();
            var ep = desc.expressionParameters;
            if (ep == null) return res;
            var vals = new Dictionary<string, HashSet<float>>();
            var cont = new Dictionary<string, string>();
            var copies = new Dictionary<string, HashSet<string>>();
            var conds = new Dictionary<string, List<AnimatorCondition>>();
            var direct = new HashSet<string>();
            var neg = new HashSet<string>();
            var copyEdges = new List<(string dst, string src, bool localOnly, bool range)>();
            var synced = new HashSet<string>(ep.parameters.Where(p => p != null && p.networkSynced && !string.IsNullOrEmpty(p.name)).Select(p => p.name));
            void Val(string p, float v)
            {
                if (!vals.TryGetValue(p, out var s)) vals[p] = s = new HashSet<float>();
                s.Add(v);
            }
            void Cont(string p, string why)
            {
                if (!string.IsNullOrEmpty(p) && !cont.ContainsKey(p)) cont[p] = why;
            }
            foreach (var p in ep.parameters.Where(p => p != null && !string.IsNullOrEmpty(p.name))) Val(p.name, p.defaultValue);

            var menus = new List<VRCExpressionsMenu> { desc.expressionsMenu };
            var seen = new HashSet<VRCExpressionsMenu>();
            while (menus.Count > 0)
            {
                var m = menus[0];
                menus.RemoveAt(0);
                if (m == null || !seen.Add(m)) continue;
                foreach (var c in m.controls)
                {
                    var pn = c.parameter?.name;
                    var isValue = c.type == VRCExpressionsMenu.Control.ControlType.Toggle || c.type == VRCExpressionsMenu.Control.ControlType.Button;
                    if (!string.IsNullOrEmpty(pn))
                    {
                        Val(pn, c.value);
                        if (isValue) Val(pn, 0);
                    }
                    if (!isValue && c.type != VRCExpressionsMenu.Control.ControlType.SubMenu && c.subParameters != null)
                        foreach (var sp in c.subParameters.Where(sp => sp != null))
                        {
                            Cont(sp.name, "パペット");
                            if (c.type == VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet && !string.IsNullOrEmpty(sp.name)) neg.Add(sp.name);
                        }
                    if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu != null) menus.Add(c.subMenu);
                }
            }

            var ctrls = desc.baseAnimationLayers.Concat(desc.specialAnimationLayers)
                .Select(l => l.animatorController as AnimatorController).Where(c => c != null).Distinct().ToList();
            void Tree(Motion mo)
            {
                if (!(mo is BlendTree bt)) return;
                direct.Add(bt.blendParameter);
                direct.Add(bt.blendParameterY);
                foreach (var ch in bt.children)
                {
                    direct.Add(ch.directBlendParameter);
                    Tree(ch.motion);
                }
            }
            foreach (var ac in ctrls)
            {
                foreach (var clip in ac.animationClips.Where(c => c != null))
                foreach (var b in AnimationUtility.GetCurveBindings(clip).Where(b => b.type == typeof(Animator)))
                {
                    Cont(b.propertyName, "アニメーションで書く");
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.keys.Any(k => k.value < 0f)) neg.Add(b.propertyName);
                }
                foreach (var layer in ac.layers)
                {
                    var sms = new List<AnimatorStateMachine> { layer.stateMachine };
                    while (sms.Count > 0)
                    {
                        var sm = sms[0];
                        sms.RemoveAt(0);
                        if (sm == null) continue;
                        var trs = new List<AnimatorTransitionBase>(sm.anyStateTransitions);
                        trs.AddRange(sm.entryTransitions);
                        var behs = new List<StateMachineBehaviour>(sm.behaviours);
                        foreach (var cs in sm.states)
                        {
                            trs.AddRange(cs.state.transitions);
                            behs.AddRange(cs.state.behaviours);
                            Tree(cs.state.motion);
                            if (cs.state.speedParameterActive) direct.Add(cs.state.speedParameter);
                            if (cs.state.timeParameterActive) direct.Add(cs.state.timeParameter);
                            if (cs.state.mirrorParameterActive) direct.Add(cs.state.mirrorParameter);
                            if (cs.state.cycleOffsetParameterActive) direct.Add(cs.state.cycleOffsetParameter);
                        }
                        foreach (var csm in sm.stateMachines)
                        {
                            sms.Add(csm.stateMachine);
                            trs.AddRange(sm.GetStateMachineTransitions(csm.stateMachine));
                        }
                        foreach (var t in trs)
                        foreach (var c in t.conditions)
                        {
                            if (!conds.TryGetValue(c.parameter, out var l)) conds[c.parameter] = l = new List<AnimatorCondition>();
                            l.Add(c);
                        }
                        foreach (var drv in behs.OfType<VRCAvatarParameterDriver>())
                        foreach (var e in drv.parameters.Where(e => !string.IsNullOrEmpty(e.name)))
                        {
                            switch (e.type.ToString())
                            {
                                case "Set": Val(e.name, e.value); break;
                                case "Copy":
                                    if (e.convertRange)
                                    {
                                        Cont(e.name, "Driver の Copy (範囲変換)");
                                        if (e.destMin < 0f || e.destMax < 0f) neg.Add(e.name);
                                    }
                                    if (!copies.TryGetValue(e.name, out var src)) copies[e.name] = src = new HashSet<string>();
                                    src.Add(e.source);
                                    if (!string.IsNullOrEmpty(e.source)) copyEdges.Add((e.name, e.source, drv.localOnly, e.convertRange));
                                    break;
                                case "Random":
                                    Cont(e.name, "Driver の Random");
                                    if (e.valueMin < 0f) neg.Add(e.name);
                                    break;
                                default:
                                    Cont(e.name, "Driver の " + e.type);
                                    neg.Add(e.name);
                                    break;
                            }
                        }
                    }
                }
            }
            foreach (var r in prefab.GetComponentsInChildren<VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver>(true))
            {
                if (string.IsNullOrEmpty(r.parameter)) continue;
                if (r.receiverType.ToString() == "Proximity") Cont(r.parameter, "Contact の距離");
                else
                {
                    Val(r.parameter, 0);
                    Val(r.parameter, 1);
                }
            }
            foreach (var pb in prefab.GetComponentsInChildren<VRC.SDK3.Dynamics.PhysBone.Components.VRCPhysBone>(true))
                if (!string.IsNullOrEmpty(pb.parameter))
                    foreach (var suffix in new[] { "_Angle", "_Stretch", "_Squish" }) Cont(pb.parameter + suffix, "PhysBone");
            for (var i = 0; i < 5; i++)
                foreach (var kv in copies)
                foreach (var s in kv.Value)
                {
                    if (cont.ContainsKey(s)) Cont(kv.Key, "Copy 元が連続 (" + s + ")");
                    if (neg.Contains(s) && !copyEdges.Any(x => x.dst == kv.Key && x.src == s && x.range)) neg.Add(kv.Key);
                    if (vals.TryGetValue(s, out var sv)) foreach (var v in sv.ToList()) Val(kv.Key, v);
                }
            var condSeen = new HashSet<(string, AnimatorCondition)>();
            for (var i = 0; i < 5; i++)
                foreach (var x in copyEdges.Where(x => !x.localOnly && !synced.Contains(x.dst)))
                {
                    if (direct.Contains(x.dst) || (x.range && conds.ContainsKey(x.dst))) direct.Add(x.src);
                    if (x.range || !conds.TryGetValue(x.dst, out var dl)) continue;
                    if (!conds.TryGetValue(x.src, out var sl)) conds[x.src] = sl = new List<AnimatorCondition>();
                    foreach (var c in dl.ToList())
                        if (condSeen.Add((x.src, c))) sl.Add(c);
                }

            int before = 0, after = 0;
            foreach (var p in ep.parameters.Where(p => p != null && !string.IsNullOrEmpty(p.name) && p.networkSynced))
            {
                if (p.valueType == VRCExpressionParameters.ValueType.Bool)
                {
                    before++;
                    after++;
                    continue;
                }
                before += 8;
                var bits = 8;
                if (!cont.ContainsKey(p.name))
                {
                    var vs = vals.TryGetValue(p.name, out var set) ? set.OrderBy(v => v).ToList() : new List<float> { 0 };
                    if (p.valueType == VRCExpressionParameters.ValueType.Int)
                    {
                        var min = vs.First();
                        var max = vs.Last();
                        var signed = min < 0;
                        var b = 2;
                        while (b < 8 && (signed ? (-(1 << (b - 1)) > min || (1 << (b - 1)) - 1 < max) : (1 << b) - 1 < max)) b++;
                        if (b < 8 || signed)
                        {
                            bits = b;
                            res[p.name] = new Choice { BitWidth = b, Flipped = signed, Why = "Int " + min + "〜" + max };
                        }
                    }
                    else if (!direct.Contains(p.name))
                    {
                        var cs = conds.TryGetValue(p.name, out var cl) ? cl : new List<AnimatorCondition>();
                        for (var b = 2; b < 8 && bits == 8; b++)
                            foreach (var flipped in new[] { true, false })
                            {
                                if (flipped && vs.First() < 0) continue;
                                var ok = vs.All(v => !OnHalf(v, b, flipped) && cs.All(c => Sat(Quantize(v, b, flipped), c) == Sat(v, c)));
                                if (!ok) continue;
                                bits = b;
                                res[p.name] = new Choice
                                {
                                    BitWidth = b, Flipped = flipped,
                                    Why = "Float " + vs.Count + " 通り・条件 " + cs.Count + " (" + (flipped ? "符号なし" : "符号付き") + ")",
                                };
                                break;
                            }
                    }
                }
                if (bits == 8 && p.valueType == VRCExpressionParameters.ValueType.Float && (cont.ContainsKey(p.name) || direct.Contains(p.name)) &&
                    !neg.Contains(p.name) && (!vals.TryGetValue(p.name, out var vset) || vset.All(v => v >= 0f)))
                {
                    var cs = conds.TryGetValue(p.name, out var cl) ? cl : new List<AnimatorCondition>();
                    var vs = vals.TryGetValue(p.name, out var set) ? set.ToList() : new List<float> { 0 };
                    var ok = cont.ContainsKey(p.name) || cs.Count == 0 ||
                             vs.All(v => !OnHalf(v, 7, true) && cs.All(c => Sat(Quantize(v, 7, true), c) == Sat(v, c)));
                    if (ok)
                    {
                        bits = 7;
                        res[p.name] = new Choice
                        {
                            BitWidth = 7, Flipped = true,
                            Why = "0 以上だけ (" + (cont.TryGetValue(p.name, out var cw) ? cw : "木で読む") + ") → 符号なし 7 ビット",
                        };
                    }
                }
                after += bits;
            }
            if (res.Count > 0)
                log?.AppendLine("ビット幅 (同期 " + before + " → " + after + "): " +
                                string.Join(", ", res.Select(kv => kv.Key + " " + kv.Value.BitWidth + " ビット (" + kv.Value.Why + ")")));
            return res;
        }

        /// <summary>パラメーターに書き込まれる値 (メニューの値・Parameter Driver の Set・既定値)。</summary>
        internal static List<float> WrittenValues(VRCAvatarDescriptor desc, string param)
        {
            var res = new List<float>();
            var p0 = desc.expressionParameters?.parameters?.FirstOrDefault(p => p != null && p.name == param);
            if (p0 != null) res.Add(p0.defaultValue);
            var menus = new List<VRCExpressionsMenu> { desc.expressionsMenu };
            var seen = new HashSet<VRCExpressionsMenu>();
            while (menus.Count > 0)
            {
                var m = menus[0];
                menus.RemoveAt(0);
                if (m == null || !seen.Add(m)) continue;
                foreach (var c in m.controls)
                {
                    if (c.parameter?.name == param) res.Add(c.value);
                    if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu != null) menus.Add(c.subMenu);
                }
            }
            foreach (var ac in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers).Select(l => l.animatorController as AnimatorController).Where(c => c != null).Distinct())
            foreach (var layer in ac.layers)
            {
                var sms = new List<AnimatorStateMachine> { layer.stateMachine };
                while (sms.Count > 0)
                {
                    var sm = sms[0];
                    sms.RemoveAt(0);
                    if (sm == null) continue;
                    var behs = new List<StateMachineBehaviour>(sm.behaviours);
                    foreach (var cs in sm.states) behs.AddRange(cs.state.behaviours);
                    foreach (var csm in sm.stateMachines) sms.Add(csm.stateMachine);
                    foreach (var drv in behs.OfType<VRCAvatarParameterDriver>())
                    foreach (var e in drv.parameters.Where(e => e.name == param && e.type.ToString() == "Set"))
                        res.Add(e.value);
                }
            }
            return res;
        }
    }
}
