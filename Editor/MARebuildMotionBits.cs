using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using VRC.SDKBase;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>残っているモーションの数に合わせて、番号を送る同期パラメーターのビット幅を縮める。</summary>
    internal static class MARebuildMotionBits
    {
        internal struct Param
        {
            /// <summary>メニューが書くパラメーターと、同期するパラメーター (同じこともある)。</summary>
            public string Menu, Synced, Label;
            public bool Int;
        }

        internal static readonly Param[] Params =
        {
            new Param { Menu = "paryi_change_Standing", Synced = "paryi_change_Standing_M", Label = "立ち姿勢" },
            new Param { Menu = "paryi_change_Crouching", Synced = "paryi_change_Crouching_M", Label = "しゃがみ姿勢" },
            new Param { Menu = "paryi_change_Prone", Synced = "paryi_change_Prone_M", Label = "伏せ姿勢" },
            new Param { Menu = "paryi_floating", Synced = "paryi_floating_M", Label = "浮遊" },
            new Param { Menu = "VRCEmote", Synced = "VRCEmote", Label = "エモート", Int = true },
            new Param { Menu = "paryi_chang_Loco", Synced = "paryi_chang_Loco", Label = "IKUSIA_Loco" },
            new Param { Menu = "hand_animation", Synced = "hand_animation", Label = "手の形", Int = true },
        };

        const float Eps = 1e-4f;
        /// <summary>検査用: 縮めないビルドと比べるときだけオンにする。</summary>
        internal static bool Skip;

        /// <summary>count 個の番号 (0 = 何もしないは数えない) を送れる一番少ないビット。</summary>
        internal static int Need(int count, bool isInt)
        {
            if (count <= 0) return 0;
            for (var b = 2; b < 8; b++) if (count <= Capacity(b, isInt)) return b;
            return 8;
        }

        /// <summary>Float の符号なしは 1/(2^b − 2) 刻み、Int は 2^b − 1 まで。</summary>
        internal static int Capacity(int b, bool isInt) => b <= 0 ? 0 : (1 << b) - (isInt ? 1 : 2);

        static int Round(float v) => Mathf.RoundToInt(v / Eps);

        /// <summary>「部品を選んで外す」用: メニュー項目が書く番号と、その項目。</summary>
        internal static Dictionary<string, List<(int value, Transform t)>> MenuValues(GameObject avatar)
        {
            var res = Params.ToDictionary(p => p.Synced, p => new List<(int, Transform)>());
            foreach (var m in avatar.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                var c = m.Control;
                if (c?.parameter == null || c.value <= 0f) continue;
                foreach (var p in Params)
                    if (c.parameter.name == p.Menu || c.parameter.name == p.Synced) res[p.Synced].Add((Round(c.value), m.transform));
            }
            return res;
        }

        internal static void Run(BuildContext ctx, AnimatorServicesContext asc)
        {
            if (Skip) return;
            foreach (var p in Params)
            {
                var why = Shrink(ctx, asc, p, out var done);
                if (why != null) Debug.LogWarning(MARebuildGenerator.Log + p.Label + " (" + p.Synced + ") のビット幅は変えません: " + why);
                else if (done != null) Debug.Log(MARebuildGenerator.Log + p.Label + ": " + done);
            }
        }

        /// <summary>戻り値は変えなかった理由 (縮まないだけのときと、縮めたときは null)。</summary>
        static string Shrink(BuildContext ctx, AnimatorServicesContext asc, Param param, out string done)
        {
            done = null;
#if REFRAME_MAR_VRCSDK_3_10_6_OR_NEWER
            var desc = ctx.AvatarDescriptor;
            var ep = desc.expressionParameters;
            if (ep == null || ep.parameters.All(x => x == null || x.name != param.Synced)) return null;
            var controllers = asc.ControllerContext.GetAllControllers().Where(c => c != null).Distinct().ToList();
            var nodes = controllers.Select(c => (c, list: c.AllReachableNodes().Distinct().ToList())).ToList();
            var drivers = nodes.SelectMany(x => x.list).SelectMany(Behaviours).Where(b => b != null).Distinct()
                .OfType<VRC_AvatarParameterDriver>().Where(d => d.parameters != null).ToList();

            var group = new HashSet<string> { param.Menu, param.Synced };
            for (var grew = true; grew;)
            {
                grew = false;
                foreach (var e in drivers.SelectMany(d => d.parameters).Where(e => e.type == VRC_AvatarParameterDriver.ChangeType.Copy))
                    if (!string.IsNullOrEmpty(e.name) && !string.IsNullOrEmpty(e.source) && group.Contains(e.name) != group.Contains(e.source))
                        grew |= group.Add(e.name) | group.Add(e.source);
            }

            var values = new SortedSet<int> { 0 };
            void Value(float v) { if (v > 0f) values.Add(Round(v)); }
            var controls = Controls(desc.expressionsMenu).ToList();
            foreach (var (menu, c) in controls)
            {
                if (c.subParameters != null && c.subParameters.Any(s => s != null && group.Contains(s.name ?? ""))) return "メニューのつまみ " + c.name + " が書いている";
                if (c.parameter == null || !group.Contains(c.parameter.name ?? "")) continue;
                if (EditorUtility.IsPersistent(menu) && !ctx.IsTemporaryAsset(menu)) return "メニュー " + menu.name + " がビルド用の写しではない";
                Value(c.value);
            }
            foreach (var d in drivers)
            foreach (var e in d.parameters)
            {
                if (!group.Contains(e.name ?? "")) continue;
                if (e.type == VRC_AvatarParameterDriver.ChangeType.Copy) { if (e.convertRange) return "Driver が値の範囲を変えて写している"; }
                else if (e.type != VRC_AvatarParameterDriver.ChangeType.Set) return "Driver の " + e.type + " が書いている";
                else
                {
                    if (e.value > 0f && EditorUtility.IsPersistent(d) && !ctx.IsTemporaryAsset(d)) return "Driver がビルド用の写しではない";
                    Value(e.value);
                }
            }
            var eps = ep.parameters.Where(x => x != null && group.Contains(x.name ?? "")).ToList();
            foreach (var x in eps)
            {
                if ((x.valueType == VRCExpressionParameters.ValueType.Int) != param.Int || x.valueType == VRCExpressionParameters.ValueType.Bool) return x.name + " の型が違う";
                Value(x.defaultValue);
            }
            foreach (var c in controllers)
            foreach (var x in c.Parameters.Values.Where(x => group.Contains(x.name)))
                Value(x.type == AnimatorControllerParameterType.Float ? x.defaultFloat : x.type == AnimatorControllerParameterType.Int ? x.defaultInt : 0f);
            if (ctx.AvatarRootObject.GetComponentsInChildren<ContactReceiver>(true).Any(r => group.Contains(r.parameter ?? ""))) return "コンタクトが書いている";

            var list = values.ToList();
            var bits = Need(list.Count - 1, param.Int);
            var synced = eps.Where(x => x.networkSynced).ToList();
            var before = synced.Sum(Width);
            if (synced.All(x => Width(x) <= bits)) return null;
            var step = param.Int ? 1f : 1f / Mathf.Max(1, Capacity(bits, false));
            float Map(float v) => v <= 0f ? v : list.IndexOf(Round(v)) * step;

            var edits = new List<Action>();
            foreach (var (c, all) in nodes)
            foreach (var n in all)
                switch (n)
                {
                    case VirtualTransitionBase t when t.Conditions.Any(x => group.Contains(x.parameter ?? "")):
                        var isInt = c.Parameters.TryGetValue(t.Conditions.First(x => group.Contains(x.parameter ?? "")).parameter, out var ap) && ap.type == AnimatorControllerParameterType.Int;
                        edits.Add(() => t.Conditions = t.Conditions.Select(x => group.Contains(x.parameter ?? "") ? Condition(x, list, step, isInt) : x).ToImmutableList());
                        break;
                    case VirtualState s when new[] { s.SpeedParameter, s.TimeParameter, s.CycleOffsetParameter, s.MirrorParameter }.Any(x => x != null && group.Contains(x)):
                        return "ステート " + s.Name + " が速さなどに使っている";
                    case VirtualBlendTree bt:
                        if (bt.BlendType == BlendTreeType.Direct)
                        {
                            if (bt.Children.Any(x => group.Contains(x.DirectBlendParameter ?? ""))) return "木 " + bt.Name + " が重みに使っている";
                            break;
                        }
                        if (bt.BlendType != BlendTreeType.Simple1D && group.Contains(bt.BlendParameterY ?? "")) return "木 " + bt.Name + " が 2 次元で使っている";
                        if (!group.Contains(bt.BlendParameter ?? "")) break;
                        if (bt.BlendType != BlendTreeType.Simple1D) return "木 " + bt.Name + " が 2 次元で使っている";
                        if (bt.Children.Count == 0) break;
                        var kids = Children(bt, list, step);
                        if (kids == null) return "木 " + bt.Name + " に、2 つのモーションの間になる番号がある";
                        edits.Add(() =>
                        {
                            bt.UseAutomaticThresholds = false;
                            bt.Children = kids;
                        });
                        break;
                    case VirtualClip clip when clip.GetFloatCurveBindings().Any(b => b.path == "" && b.type == typeof(Animator) && group.Contains(b.propertyName)):
                        return "クリップ " + clip.Name + " が書いている";
                }

            foreach (var e in edits) e();
            foreach (var (_, c) in controls)
                if (c.parameter != null && group.Contains(c.parameter.name ?? "")) c.value = Map(c.value);
            foreach (var e in drivers.SelectMany(d => d.parameters))
                if (group.Contains(e.name ?? "") && e.type == VRC_AvatarParameterDriver.ChangeType.Set && e.value > 0f) e.value = Map(e.value);
            foreach (var c in controllers)
            foreach (var x in c.Parameters.Values.Where(x => group.Contains(x.name) && (x.defaultFloat > 0f || x.defaultInt > 0)).ToList())
                c.Parameters = c.Parameters.SetItem(x.name, new AnimatorControllerParameter
                {
                    name = x.name, type = x.type, defaultBool = x.defaultBool,
                    defaultFloat = x.type == AnimatorControllerParameterType.Float ? Map(x.defaultFloat) : x.defaultFloat,
                    defaultInt = x.type == AnimatorControllerParameterType.Int ? Mathf.RoundToInt(Map(x.defaultInt)) : x.defaultInt,
                });
            if (EditorUtility.IsPersistent(ep) && !ctx.IsTemporaryAsset(ep)) desc.expressionParameters = ep = Object.Instantiate(ep);
            foreach (var x in ep.parameters.Where(x => x != null && group.Contains(x.name ?? "")))
            {
                x.defaultValue = Map(x.defaultValue);
                if (!x.networkSynced) continue;
                if (bits == 0) { x.networkSynced = false; continue; }
                x.bitWidth = (byte)bits;
                x.flippedRepresentation = !param.Int;
            }
            EditorUtility.SetDirty(ep);
            done = "モーション " + (list.Count - 1) + " 個 → " + before + " bit を " + bits * synced.Count + " bit に";
#endif
            return null;
        }

#if REFRAME_MAR_VRCSDK_3_10_6_OR_NEWER
        static int Width(VRCExpressionParameters.Parameter p) => p.bitWidth == 0 ? 8 : p.bitWidth;
#endif

        /// <summary>同じ番号が当たる境目へ。</summary>
        static AnimatorCondition Condition(AnimatorCondition c, List<int> values, float step, bool isInt)
        {
            if (c.mode == AnimatorConditionMode.Equals || c.mode == AnimatorConditionMode.NotEqual)
            {
                if (c.threshold <= 0f) return c;
                var i = values.IndexOf(Round(c.threshold));
                c.threshold = i >= 0 ? i : -999;
                return c;
            }
            if (c.threshold < 0f || (c.mode != AnimatorConditionMode.Greater && c.mode != AnimatorConditionMode.Less)) return c;
            if (c.mode == AnimatorConditionMode.Greater)
            {
                var k = values.Count(v => v * Eps <= c.threshold + Eps * 0.1f);
                c.threshold = isInt ? k - 1 : (k - 0.5f) * step;
            }
            else
            {
                var k = values.Count(v => v * Eps < c.threshold - Eps * 0.1f);
                c.threshold = isInt ? k : (k - 0.5f) * step;
            }
            return c;
        }

        /// <summary>番号ごとに今出るモーションを、詰めた後のしきい値に並べる。</summary>
        static ImmutableList<VirtualBlendTree.VirtualChildMotion> Children(VirtualBlendTree bt, List<int> values, float step)
        {
            var kids = bt.Children.OrderBy(x => x.Threshold).ToList();
            var res = ImmutableList.CreateBuilder<VirtualBlendTree.VirtualChildMotion>();
            for (var i = 0; i < values.Count; i++)
            {
                var v = values[i] * Eps;
                var k = kids.FirstOrDefault(x => Mathf.Abs(x.Threshold - v) <= Eps * 1.5f)
                        ?? (v < kids[0].Threshold ? kids[0] : v > kids[kids.Count - 1].Threshold ? kids[kids.Count - 1] : null);
                if (k == null) return null;
                res.Add(new VirtualBlendTree.VirtualChildMotion
                {
                    Motion = k.Motion, CycleOffset = k.CycleOffset, DirectBlendParameter = k.DirectBlendParameter, Mirror = k.Mirror,
                    Position = k.Position, TimeScale = k.TimeScale, Threshold = i * step,
                });
            }
            return res.ToImmutable();
        }

        static IEnumerable<StateMachineBehaviour> Behaviours(VirtualNode n) =>
            n is VirtualState s ? s.Behaviours : n is VirtualStateMachine m ? (IEnumerable<StateMachineBehaviour>)m.Behaviours : Enumerable.Empty<StateMachineBehaviour>();

        static IEnumerable<(VRCExpressionsMenu menu, VRCExpressionsMenu.Control c)> Controls(VRCExpressionsMenu root)
        {
            var seen = new HashSet<VRCExpressionsMenu>();
            var todo = new Stack<VRCExpressionsMenu>();
            if (root != null) todo.Push(root);
            while (todo.Count > 0)
            {
                var m = todo.Pop();
                if (!seen.Add(m)) continue;
                foreach (var c in m.controls)
                {
                    if (c == null) continue;
                    yield return (m, c);
                    if (c.subMenu != null) todo.Push(c.subMenu);
                }
            }
        }
    }
}
