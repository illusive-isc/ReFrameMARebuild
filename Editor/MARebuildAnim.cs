using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>アニメーターと BlendTree を調べる・組み替える道具。</summary>
    internal static class MARebuildAnim
    {
        public static IEnumerable<AnimatorState> StatesIn(AnimatorStateMachine sm)
        {
            foreach (var c in sm.states) yield return c.state;
            foreach (var c in sm.stateMachines)
            foreach (var st in StatesIn(c.stateMachine))
                yield return st;
        }

        public static IEnumerable<AnimatorStateTransition> TransitionsIn(AnimatorStateMachine sm)
        {
            foreach (var t in sm.anyStateTransitions) yield return t;
            foreach (var c in sm.states)
            foreach (var t in c.state.transitions)
                yield return t;
            foreach (var c in sm.stateMachines)
            foreach (var t in TransitionsIn(c.stateMachine))
                yield return t;
        }

        public static IEnumerable<AnimationClip> ClipsIn(Motion m)
        {
            if (m is AnimationClip c)
            {
                yield return c;
                yield break;
            }
            if (!(m is BlendTree bt)) yield break;
            foreach (var ch in bt.children)
            foreach (var x in ClipsIn(ch.motion))
                yield return x;
        }

        public static IEnumerable<AnimationClip> ClipsIn(AnimatorStateMachine sm) =>
            StatesIn(sm).SelectMany(st => ClipsIn(st.motion)).Distinct();

        public static IEnumerable<EditorCurveBinding> BindingsOf(AnimationClip clip) =>
            AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip));

        public static string Key(EditorCurveBinding b) =>
            b.path + "|" + (b.type != null ? b.type.FullName : "") + "|" + b.propertyName;

        public static IEnumerable<string> KeysOf(AnimationClip clip) => BindingsOf(clip).Select(Key);

        public static HashSet<string> KeysIn(Motion m) => new HashSet<string>(ClipsIn(m).SelectMany(KeysOf));

        public static HashSet<string> KeysIn(AnimatorControllerLayer layer) =>
            new HashSet<string>(ClipsIn(layer.stateMachine).SelectMany(KeysOf));

        public static HashSet<string> ParamsIn(Motion m)
        {
            var s = new HashSet<string>();
            if (!(m is BlendTree bt)) return s;
            if (bt.blendType == BlendTreeType.Direct)
                foreach (var c in bt.children) s.Add(c.directBlendParameter);
            else
            {
                s.Add(bt.blendParameter);
                if (bt.blendType != BlendTreeType.Simple1D) s.Add(bt.blendParameterY);
            }
            foreach (var c in bt.children) s.UnionWith(ParamsIn(c.motion));
            s.Remove("");
            return s;
        }

        /// <summary>レイヤーが読むパラメーター (遷移条件・BlendTree・速さ/時間) と、Driver が書くパラメーター。</summary>
        public static void LayerParams(AnimatorControllerLayer layer, HashSet<string> reads, HashSet<string> writes)
        {
            foreach (var t in TransitionsIn(layer.stateMachine))
            foreach (var c in t.conditions)
                reads.Add(c.parameter);
            foreach (var t in layer.stateMachine.entryTransitions)
            foreach (var c in t.conditions)
                reads.Add(c.parameter);
            foreach (var st in StatesIn(layer.stateMachine))
            {
                reads.UnionWith(ParamsIn(st.motion));
                if (st.speedParameterActive) reads.Add(st.speedParameter);
                if (st.timeParameterActive) reads.Add(st.timeParameter);
                if (st.mirrorParameterActive) reads.Add(st.mirrorParameter);
                if (st.cycleOffsetParameterActive) reads.Add(st.cycleOffsetParameter);
                foreach (var bh in st.behaviours)
                {
                    if (bh == null || !bh.GetType().Name.Contains("ParameterDriver")) continue;
                    var so = new SerializedObject(bh);
                    var pr = so.FindProperty("parameters");
                    if (pr == null) continue;
                    for (var i = 0; i < pr.arraySize; i++)
                    {
                        writes.Add(pr.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue);
                        var src = pr.GetArrayElementAtIndex(i).FindPropertyRelative("source").stringValue;
                        if (!string.IsNullOrEmpty(src)) reads.Add(src);
                    }
                }
            }
            reads.Remove("");
            writes.Remove("");
        }

        public static bool IsParallel(BlendTree bt, string constantParam)
        {
            if (bt.blendType != BlendTreeType.Simple1D || bt.blendParameter != constantParam) return false;
            var ch = bt.children;
            return ch.All(c => c.threshold == ch[0].threshold);
        }

        public static List<BlendTree> TreesIn(Motion m)
        {
            var list = new List<BlendTree>();
            void Walk(Motion x)
            {
                if (!(x is BlendTree bt)) return;
                list.Add(bt);
                foreach (var c in bt.children) Walk(c.motion);
            }
            Walk(m);
            return list;
        }

        public const string EmptyPath = "__ReFrameMARebuild_Empty";

        /// <summary>中身の無い枝を埋めるクリップ (null は 1D の重みの計算から外れて割合が変わるので、届かない 1 本だけのカーブを持たせる)。</summary>
        public static AnimationClip NewEmptyClip()
        {
            var c = new AnimationClip { name = "ReFrame MA Rebuild (empty)" };
            AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve(EmptyPath, typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0f, 1f / 60f, 0f));
            c.hideFlags = HideFlags.HideInHierarchy;
            return c;
        }

        /// <summary>m と同じ形 (子の数・しきい値) で、keep が真のカーブだけを残した複製。</summary>
        public static Motion Filter(Motion m, Func<EditorCurveBinding, bool> keep, List<BlendTree> nodes, List<AnimationClip> clips)
        {
            AnimationClip empty = null;
            Motion Walk(Motion x)
            {
                if (x == null) return null;
                if (x is AnimationClip c)
                {
                    var fb = AnimationUtility.GetCurveBindings(c);
                    var rb = AnimationUtility.GetObjectReferenceCurveBindings(c);
                    var dropF = fb.Where(b => !keep(b)).ToArray();
                    var dropR = rb.Where(b => !keep(b)).ToArray();
                    if (dropF.Length + dropR.Length == 0) return c;
                    if (dropF.Length == fb.Length && dropR.Length == rb.Length)
                    {
                        if (empty == null) clips.Add(empty = NewEmptyClip());
                        return empty;
                    }
                    var copy = new AnimationClip();
                    EditorUtility.CopySerialized(c, copy);
                    foreach (var b in dropF) AnimationUtility.SetEditorCurve(copy, b, null);
                    foreach (var b in dropR) AnimationUtility.SetObjectReferenceCurve(copy, b, null);
                    copy.name = c.name;
                    copy.hideFlags = HideFlags.HideInHierarchy;
                    clips.Add(copy);
                    return copy;
                }
                if (!(x is BlendTree bt)) return x;
                var ch = bt.children;
                for (var i = 0; i < ch.Length; i++) ch[i].motion = Walk(ch[i].motion);
                var n = new BlendTree();
                EditorUtility.CopySerialized(bt, n);
                n.children = ch;
                nodes.Add(n);
                return n;
            }
            return Walk(m);
        }

        /// <summary>木の中の、まだ保存していない節 (根を除く) とクリップ (保存するときに同じアセットへ入れる物)。</summary>
        public static List<Object> UnsavedIn(Motion root)
        {
            var list = new List<Object>();
            foreach (var n in TreesIn(root))
                if (n != root && !EditorUtility.IsPersistent(n)) list.Add(n);
            foreach (var c in ClipsIn(root).Distinct())
                if (c != null && !EditorUtility.IsPersistent(c)) list.Add(c);
            return list;
        }

        public static BlendTree Container(string name, string constantParam, IEnumerable<Motion> motions) =>
            new BlendTree
            {
                name = name,
                blendType = BlendTreeType.Simple1D,
                blendParameter = constantParam,
                useAutomaticThresholds = false,
                children = motions.Select(m => new ChildMotion
                {
                    motion = m, threshold = 1, timeScale = 1, directBlendParameter = constantParam,
                }).ToArray(),
            };

        /// <summary>2 つのステートの木を突き合わせ、違う所を param の 1D (0 = a / 1 = b) にした複製を作る。</summary>
        public static Motion Merge(Motion a, Motion b, string param, List<BlendTree> nodes, List<string> splits, string trail)
        {
            if (a is BlendTree ta && b is BlendTree tb && SameShape(ta, tb))
            {
                var n = new BlendTree();
                EditorUtility.CopySerialized(ta, n);
                var ca = ta.children;
                var cb = tb.children;
                var ch = n.children;
                for (var i = 0; i < ch.Length; i++)
                    ch[i].motion = Merge(ca[i].motion, cb[i].motion, param, nodes, splits,
                        trail + "/" + (ca[i].motion != null ? ca[i].motion.name : "null"));
                n.children = ch;
                nodes.Add(n);
                return n;
            }
            if (a == b) return a;
            splits.Add(trail);
            var split = new BlendTree
            {
                name = param,
                blendType = BlendTreeType.Simple1D,
                blendParameter = param,
                useAutomaticThresholds = false,
            };
            split.children = new[]
            {
                new ChildMotion { motion = CloneOrSelf(a, param, nodes, splits, trail), threshold = 0, timeScale = 1, directBlendParameter = param },
                new ChildMotion { motion = CloneOrSelf(b, param, nodes, splits, trail), threshold = 1, timeScale = 1, directBlendParameter = param },
            };
            nodes.Add(split);
            return split;
        }

        static Motion CloneOrSelf(Motion m, string param, List<BlendTree> nodes, List<string> splits, string trail) =>
            m is BlendTree t ? Merge(t, t, param, nodes, splits, trail) : m;

        static bool SameShape(BlendTree a, BlendTree b)
        {
            if (a.blendType != b.blendType || a.blendParameter != b.blendParameter || a.blendParameterY != b.blendParameterY) return false;
            var ca = a.children;
            var cb = b.children;
            if (ca.Length != cb.Length) return false;
            for (var i = 0; i < ca.Length; i++)
            {
                if (ca[i].threshold != cb[i].threshold || ca[i].position != cb[i].position ||
                    ca[i].directBlendParameter != cb[i].directBlendParameter || ca[i].timeScale != cb[i].timeScale ||
                    ca[i].mirror != cb[i].mirror || ca[i].cycleOffset != cb[i].cycleOffset) return false;
            }
            return true;
        }

        /// <summary>メインのレイヤーを「others と同じプロパティを書く枝」だけに削る (重なりが無ければレイヤーごと外す)。</summary>
        public static string PruneMainLayer(AnimatorController c, string mainLayer, HashSet<string> others, bool stripBehaviours,
            Dictionary<AnimationClip, AnimationClip> remap = null)
        {
            var idx = Array.FindIndex(c.layers, l => l.name == mainLayer);
            if (idx < 0) return "なし";
            var main = c.layers[idx];
            var overlap = KeysIn(main);
            overlap.IntersectWith(others);
            if (overlap.Count == 0)
            {
                c.RemoveLayer(idx);
                return "重なりなし (外した)";
            }
            var oldTrees = new List<BlendTree>();
            foreach (var st in StatesIn(main.stateMachine)) oldTrees.AddRange(TreesIn(st.motion));
            AnimationClip emptyClip = null;
            AnimationClip Empty()
            {
                if (emptyClip != null) return emptyClip;
                emptyClip = new AnimationClip { name = "ReFrame MA Rebuild (empty)" };
                AnimationUtility.SetEditorCurve(emptyClip,
                    EditorCurveBinding.FloatCurve("__ReFrameMARebuild_Empty", typeof(GameObject), "m_IsActive"),
                    AnimationCurve.Constant(0f, 1f / 60f, 0f));
                emptyClip.hideFlags = HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(emptyClip, c);
                return emptyClip;
            }
            Motion Prune(Motion m, out bool has)
            {
                has = false;
                if (m == null) return null;
                if (m is AnimationClip clip)
                {
                    has = KeysOf(clip).Any(overlap.Contains);
                    if (!has) return Empty();
                    return remap != null && remap.TryGetValue(clip, out var r) ? r : clip;
                }
                if (!(m is BlendTree bt)) return Empty();
                var src = bt.children;
                var ch = new ChildMotion[src.Length];
                for (var i = 0; i < src.Length; i++)
                {
                    ch[i] = src[i];
                    ch[i].motion = Prune(src[i].motion, out var h);
                    has |= h;
                }
                if (!has) return Empty();
                var n = new BlendTree();
                EditorUtility.CopySerialized(bt, n);
                n.children = ch;
                n.hideFlags = HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(n, c);
                return n;
            }
            foreach (var st in StatesIn(main.stateMachine))
            {
                st.motion = Prune(st.motion, out _);
                if (stripBehaviours) st.behaviours = new StateMachineBehaviour[0];
                EditorUtility.SetDirty(st);
            }
            foreach (var bt in oldTrees.Distinct()) Object.DestroyImmediate(bt, true);
            return string.Join(", ", overlap.OrderBy(x => x));
        }
    }
}
