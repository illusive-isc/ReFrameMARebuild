using System;
using System.Collections.Generic;
using System.Linq;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>外せる物の木と、外す・戻すの操作 (<see cref="MARebuildRemover"/>)。</summary>
    internal sealed class MARebuildRemoverTree
    {
        internal const string EditorOnly = "EditorOnly";

        internal sealed class Node
        {
            public string Key, Name, Label;
            public Transform T;
            public MARebuildMotion Motion;
            public Node Parent;
            public readonly List<Node> Children = new List<Node>();
            /// <summary>この下 (自分を含む) のモーションの数と、外していない数。</summary>
            public int Motions, MotionsLeft;
            /// <summary>この下にしか無い、同期するパラメーターの量。</summary>
            public int Bits;
        }

        internal readonly GameObject Avatar;
        internal readonly List<Node> Tops = new List<Node>();
        internal readonly Dictionary<string, Node> ByKey = new Dictionary<string, Node>();
        /// <summary>今の使用量と、何も外していないときの使用量。</summary>
        internal int Used, Full;
        /// <summary>外した部品・モーションの数 (親ごと外した分も数える)。</summary>
        internal int RemovedParts, RemovedMotions;
        /// <summary>番号で選ぶモーションの、残りの数と今のビット数 (<see cref="MARebuildMotionBits"/>)。</summary>
        internal readonly List<(MARebuildMotionBits.Param param, int left, int bits)> Numbers = new List<(MARebuildMotionBits.Param, int, int)>();

        internal MARebuildRemover Remover => Avatar != null ? Avatar.GetComponent<MARebuildRemover>() : null;

        internal MARebuildRemoverTree(GameObject avatar)
        {
            Avatar = avatar;
            var show = new HashSet<Transform>();
            foreach (var s in avatar.GetComponentsInChildren<MARebuildMenuSource>(true)) show.Add(s.transform);
            foreach (var m in avatar.GetComponentsInChildren<MARebuildMotion>(true))
                for (var t = m.transform; t != null && t != avatar.transform && show.Add(t); t = t.parent) { }
            foreach (Transform c in avatar.transform) Visit(c, null, show);
        }

        void Visit(Transform t, Node parent, HashSet<Transform> show)
        {
            var node = parent;
            var source = t.GetComponent<MARebuildMenuSource>();
            if (show.Contains(t) && (source != null || parent != null))
            {
                node = new Node { T = t, Parent = parent, Motion = t.GetComponent<MARebuildMotion>() };
                if (source != null && !string.IsNullOrEmpty(source.key))
                {
                    node.Key = source.key;
                    node.Name = source.key.Substring(source.key.LastIndexOf('/') + 1);
                }
                else
                {
                    node.Key = parent.Key + (parent.Key.Contains("::") ? "/" : "::") + t.name;
                    node.Name = t.name;
                }
                for (var n = 2; ByKey.ContainsKey(node.Key); n++)
                    if (!ByKey.ContainsKey(node.Key + "#" + n)) node.Key += "#" + n;
                MARebuildLabels.Parts.TryGetValue(node.Key, out node.Label);
                ByKey[node.Key] = node;
                (parent != null ? parent.Children : Tops).Add(node);
            }
            foreach (Transform c in t) Visit(c, node, show);
        }

        internal bool IsMarked(Node n) => Find(n.Key) != null;

        MARebuildRemover.Entry Find(string key)
        {
            var r = Remover;
            return r != null ? r.entries.FirstOrDefault(e => e.key == key) : null;
        }

        /// <summary>自分か親が外してある。</summary>
        internal bool IsOff(Node n)
        {
            for (; n != null; n = n.Parent) if (IsMarked(n)) return true;
            return false;
        }

        /// <summary>数と使用量を数え直す (外す・戻す・階層が変わったとき)。</summary>
        internal void Measure()
        {
            RemovedParts = RemovedMotions = 0;
            foreach (var n in Tops) Count(n, false);
            var sources = new Dictionary<string, (int bits, HashSet<Transform> from)>();
            void Collect(GameObject go)
            {
                foreach (var p in ParameterInfo.ForUI.GetParametersForObject(go))
                {
                    if (p.BitUsage == 0 || p.Source == null) continue;
                    if (!sources.TryGetValue(p.EffectiveName, out var x)) x = (0, new HashSet<Transform>());
                    x.from.Add(p.Source.transform);
                    sources[p.EffectiveName] = (Math.Max(x.bits, p.BitUsage), x.from);
                }
            }
            var marked = ByKey.Values.Where(IsMarked).ToList();
            Collect(Avatar);
            var alive = new HashSet<string>(sources.Keys);
            foreach (var n in marked) Collect(n.T.gameObject);

            var numbers = MARebuildMotionBits.Params.Where(p => sources.ContainsKey(p.Synced)).ToList();
            var menu = MARebuildMotionBits.MenuValues(Avatar).ToDictionary(x => x.Key,
                x => x.Value.Select(v => (v.value, v.t, off: marked.Any(m => v.t.IsChildOf(m.T)))).ToList());
            int Bits(MARebuildMotionBits.Param p, IEnumerable<int> values, out int left)
            {
                left = values.Distinct().Count();
                return Math.Min(sources[p.Synced].bits, MARebuildMotionBits.Need(left, p.Int));
            }
            Numbers.Clear();
            var names = new HashSet<string>(numbers.Select(p => p.Synced));
            Used = sources.Where(x => alive.Contains(x.Key) && !names.Contains(x.Key)).Sum(x => x.Value.bits);
            Full = sources.Where(x => !names.Contains(x.Key)).Sum(x => x.Value.bits) + numbers.Sum(p => Bits(p, menu[p.Synced].Select(x => x.value), out var _));
            foreach (var p in numbers)
            {
                var b = Bits(p, menu[p.Synced].Where(x => !x.off).Select(x => x.value), out var left);
                if (!alive.Contains(p.Synced)) b = 0;
                Numbers.Add((p, left, b));
                Used += b;
            }
            foreach (var n in ByKey.Values)
            {
                n.Bits = sources.Where(x => !names.Contains(x.Key) && x.Value.from.All(f => f.IsChildOf(n.T))).Sum(x => x.Value.bits);
                var off = IsOff(n);
                foreach (var (p, _, now) in Numbers)
                {
                    var whole = sources[p.Synced].from.All(f => f.IsChildOf(n.T));
                    var mine = menu[p.Synced].Select(x => x.t.IsChildOf(n.T)).ToList();
                    if (!whole && !mine.Contains(true)) continue;
                    if (off) n.Bits += Math.Max(0, Bits(p, menu[p.Synced].Where((x, i) => mine[i] || !x.off).Select(x => x.value), out var _) - now);
                    else n.Bits += whole ? now : now - Math.Min(now, Bits(p, menu[p.Synced].Where((x, i) => !mine[i] && !x.off).Select(x => x.value), out var _));
                }
            }
        }

        void Count(Node n, bool off)
        {
            off |= IsMarked(n);
            n.Motions = n.Motion != null ? 1 : 0;
            n.MotionsLeft = n.Motion != null && !off ? 1 : 0;
            if (off && n.Motion != null) RemovedMotions++;
            else if (off && !n.Key.Contains("::")) RemovedParts++;
            foreach (var c in n.Children)
            {
                Count(c, off);
                n.Motions += c.Motions;
                n.MotionsLeft += c.MotionsLeft;
            }
        }

        internal void Set(Node n, bool on)
        {
            Edit(on ? "部品を戻す" : "部品を外す", r =>
            {
                if (!on) { Mark(r, n); return; }
                Unmark(r, n);
                for (var c = n; c.Parent != null; c = c.Parent)
                {
                    if (!IsOff(c.Parent)) break;
                    foreach (var s in c.Parent.Children.Where(s => s != c)) Mark(r, s);
                    Unmark(r, c.Parent);
                }
            });
        }

        /// <summary>この下で外した物を全部戻す。</summary>
        internal void RestoreAll(Node top)
        {
            Edit("部品を全部戻す", r =>
            {
                foreach (var n in ByKey.Values.Where(IsMarked).ToList())
                {
                    var x = n;
                    while (x != null && x != top) x = x.Parent;
                    if (top == null || x == top) Unmark(r, n);
                }
                if (top == null) r.entries.Clear();
            });
        }

        void Edit(string name, Action<MARebuildRemover> act)
        {
            MARebuildMotionPreview.StopAll();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(name);
            var group = Undo.GetCurrentGroup();
            var r = Remover != null ? Remover : Undo.AddComponent<MARebuildRemover>(Avatar);
            Undo.RegisterCompleteObjectUndo(r, name);
            act(r);
            EditorUtility.SetDirty(r);
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            Undo.CollapseUndoOperations(group);
            Measure();
        }

        static void Mark(MARebuildRemover r, Node n)
        {
            if (r.entries.Any(e => e.key == n.Key)) return;
            var go = n.T.gameObject;
            r.entries.Add(new MARebuildRemover.Entry { key = n.Key, wasActive = go.activeSelf, tag = go.CompareTag(EditorOnly) ? "Untagged" : go.tag });
            Write(go, false, EditorOnly, true);
        }

        static void Unmark(MARebuildRemover r, Node n)
        {
            var e = r.entries.FirstOrDefault(x => x.key == n.Key);
            if (e == null) return;
            r.entries.Remove(e);
            Write(n.T.gameObject, e.wasActive, e.tag, true);
        }

        static void Write(GameObject go, bool active, string tag, bool undo)
        {
            if (undo) Undo.RegisterCompleteObjectUndo(go, "部品を外す・戻す");
            go.tag = tag;
            go.SetActive(active);
            EditorUtility.SetDirty(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        }

        /// <summary>Variant を作り直して新しくなった物に、外した印を付け直す。</summary>
        internal void Reapply()
        {
            var r = Remover;
            if (r == null) return;
            foreach (var e in r.entries)
            {
                if (!ByKey.TryGetValue(e.key, out var n) || n.T.CompareTag(EditorOnly)) continue;
                Write(n.T.gameObject, false, EditorOnly, false);
            }
        }

        internal static void ReapplyAll()
        {
            foreach (var r in Object.FindObjectsOfType<MARebuildRemover>(true)) new MARebuildRemoverTree(r.gameObject).Reapply();
        }

        /// <summary>ビルドの一番初め: 外した物を本当に消す (Hierarchy で消したときと同じ形になる)。</summary>
        internal static void Build(GameObject root)
        {
            foreach (var t in root.GetComponentsInChildren<MARebuildRemoverTool>(true))
            {
                var bare = t.transform != root.transform && t.transform.childCount == 0 && t.GetComponents<Component>().Length == 2;
                Object.DestroyImmediate(bare ? (Object)t.gameObject : t);
            }
            var r = root.GetComponent<MARebuildRemover>();
            if (r == null) return;
            if (r.entries.Count > 0)
            {
                var tree = new MARebuildRemoverTree(root);
                var gone = r.entries.Where(e => tree.ByKey.ContainsKey(e.key)).Select(e => tree.ByKey[e.key]).ToList();
                foreach (var n in gone) if (n.T != null) Object.DestroyImmediate(n.T.gameObject);
                Debug.Log(MARebuildGenerator.Log + "外した部品を消しました: " + string.Join(", ", gone.Select(n => n.Key)));
            }
            Object.DestroyImmediate(r);
        }
    }
}
