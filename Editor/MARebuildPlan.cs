using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>部品 1 つ (= サブメニュー 1 つ)。</summary>
    internal sealed class MARebuildUnit
    {
        public string Path;
        public string Name;
        public MARebuildUnit Parent;
        public VRCExpressionsMenu.Control Control;
        public VRCExpressionsMenu Menu;
        public readonly List<MARebuildUnit> Children = new List<MARebuildUnit>();
        public readonly List<string> Params = new List<string>();
        public readonly List<Motion> Branches = new List<Motion>();
        public readonly List<string> Layers = new List<string>();
        /// <summary>この部品だけが表示を切り替える物 (枝の割り振りの判断に使う)。</summary>
        public readonly List<string> OwnedObjects = new List<string>();
        /// <summary>そのうち部品の下へ移す物。</summary>
        public readonly List<string> Objects = new List<string>();
        /// <summary>FX を分ける大項目の中か (ExtraUnitMenus の部品は false)。</summary>
        public bool FxScope = true;
        /// <summary>項目の部品 (ItemUnits): 親のメニューの中でまとめた項目 (元の順)。</summary>
        public List<VRCExpressionsMenu.Control> Items;
        /// <summary>項目 1 つでサブメニューでない (部品の根がその項目そのもの)。</summary>
        public bool IsSingleItem => Items != null && Items.Count == 1 && Items[0].type != VRCExpressionsMenu.Control.ControlType.SubMenu;
    }

    /// <summary>メニュー (サブメニュー) を部品の単位にして、パラメーター・木の枝・FX のレイヤー・物を割り振る。</summary>
    internal sealed class MARebuildPlan
    {
        const string ConstantParam = "Float1";
        const string Viseme = "Viseme";
        static readonly HashSet<string> GestureParams = new HashSet<string>
            { "GestureLeft", "GestureRight", "GestureLeftWeight", "GestureRightWeight" };

        public readonly List<MARebuildUnit> Roots = new List<MARebuildUnit>();
        public readonly Dictionary<string, MARebuildUnit> Units = new Dictionary<string, MARebuildUnit>();
        public readonly Dictionary<string, string> ParamUnit = new Dictionary<string, string>();
        public readonly Dictionary<string, string> AllParamUnit = new Dictionary<string, string>();
        /// <summary>Gesture / Action を分けるための「どの値をどの部品の項目が入れるか」。</summary>
        public readonly MARebuildSplit.Owners Owners = new MARebuildSplit.Owners();
        public readonly List<Motion> CommonBranches = new List<Motion>();
        public readonly List<string> BaseLayers = new List<string>();
        public readonly List<string> Notes = new List<string>();
        public readonly List<BlendTree> MergedNodes = new List<BlendTree>();
        /// <summary>項目の部品の仮のメニュー (保存しない、作り終わったら消す)。</summary>
        public readonly List<VRCExpressionsMenu> TempMenus = new List<VRCExpressionsMenu>();
        public readonly List<string> Splits = new List<string>();
        /// <summary>共通の枝を持ち主ごとに分けたときに作ったクリップ (保存しなければ後で消す)。</summary>
        public readonly List<AnimationClip> TempClips = new List<AnimationClip>();
        /// <summary>土台の部品 (def.SharedPartName) の下へ移す、アバター直下の物。</summary>
        public readonly List<string> SharedObjects = new List<string>();
        /// <summary>土台の部品を表す名前 (部品のパスの代わり、MARebuildSlot.unitPath)。</summary>
        public const string SharedUnit = "(土台)";

        public IEnumerable<MARebuildUnit> AllUnits => Units.Values;

        /// <summary>部品の下へ移す物 (物のパス, 移す先の部品のパス)。</summary>
        public IEnumerable<(string obj, string unit)> MovedObjects =>
            Units.Values.SelectMany(u => u.Objects.Select(o => (o, u.Path))).Concat(SharedObjects.Select(o => (o, SharedUnit)));

        /// <summary>path を中に含む、移す物のうち一番深い物の移す先 (無ければ null)。</summary>
        public string MovedUnitOf(string path)
        {
            string best = null, unit = null;
            foreach (var (o, u) in MovedObjects)
                if ((path == o || path.StartsWith(o + "/")) && (best == null || o.Length > best.Length))
                {
                    best = o;
                    unit = u;
                }
            return unit;
        }

        /// <summary>path を中に含む、移す物のうち一番深い物 (無ければ null)。</summary>
        public string MovedObjectOf(string path) =>
            MovedObjects.Where(x => path == x.obj || path.StartsWith(x.obj + "/")).OrderByDescending(x => x.obj.Length)
                .Select(x => x.obj).FirstOrDefault();

        public static MARebuildPlan Build(MARebuildAvatarDef def, GameObject prefab, AnimatorController fx)
        {
            var plan = new MARebuildPlan();
            var desc = prefab.GetComponent<VRCAvatarDescriptor>();
            plan.CollectUnits(def, desc);
            plan.MergeTree(def, fx);
            plan.AssignLayers(def, desc, fx);
            plan.AssignObjects(def, prefab, desc, fx, false);
            plan.AssignFreeBranches(def, prefab);
            plan.AssignObjects(def, prefab, desc, fx, true);
            return plan;
        }

        static IEnumerable<string> ParamsOf(VRCExpressionsMenu.Control c)
        {
            if (c.parameter != null && !string.IsNullOrEmpty(c.parameter.name)) yield return c.parameter.name;
            if (c.subParameters == null) yield break;
            foreach (var p in c.subParameters)
                if (p != null && !string.IsNullOrEmpty(p.name)) yield return p.name;
        }

        static string Lca(IEnumerable<string> units)
        {
            string r = null;
            foreach (var u in units)
            {
                if (r == null)
                {
                    r = u;
                    continue;
                }
                while (!(u == r || u.StartsWith(r + "/")))
                {
                    var i = r.LastIndexOf('/');
                    if (i < 0) return null;
                    r = r.Substring(0, i);
                }
            }
            return r;
        }

        void CollectUnits(MARebuildAvatarDef def, VRCAvatarDescriptor desc)
        {
            var fxScope = new HashSet<string>(def.UnitMenus);
            var scope = new HashSet<string>(def.UnitMenus.Concat(def.ExtraUnitMenus ?? new string[0]));
            var ownersFx = new Dictionary<string, HashSet<string>>();
            var ownersAll = new Dictionary<string, HashSet<string>>();
            var baseParams = new HashSet<string>();
            var extraParams = new HashSet<string>();
            var seen = new HashSet<VRCExpressionsMenu>();

            void CollectBase(VRCExpressionsMenu.Control c)
            {
                baseParams.UnionWith(ParamsOf(c));
                if (c.subMenu == null || !seen.Add(c.subMenu)) return;
                foreach (var x in c.subMenu.controls) CollectBase(x);
            }

            void Own(Dictionary<string, HashSet<string>> d, string p, string unit)
            {
                if (!d.TryGetValue(p, out var s)) d[p] = s = new HashSet<string>();
                s.Add(unit);
            }

            MARebuildUnit CollectUnit(VRCExpressionsMenu.Control control, MARebuildUnit parent, bool inFx, ItemUnit? group = null)
            {
                var name = group?.Name ?? control.name;
                var path = parent == null ? name : parent.Path + "/" + name;
                while (Units.ContainsKey(path)) path += "_";
                var u = new MARebuildUnit { Name = name, Path = path, Parent = parent, Control = control, Menu = control?.subMenu, FxScope = inFx };
                if (group != null)
                {
                    var names = group.Value.Items;
                    u.Items = parent.Menu.controls.Where(c => names.Contains(c.name)).ToList();
                    u.Menu = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
                    u.Menu.hideFlags = HideFlags.DontSave;
                    u.Menu.name = name;
                    u.Menu.controls = new List<VRCExpressionsMenu.Control>(u.Items);
                    TempMenus.Add(u.Menu);
                    var missing = names.Where(n => !u.Items.Any(c => c.name == n)).ToList();
                    if (missing.Count > 0) Notes.Add("項目の部品 " + path + " の項目が見つからない: " + string.Join(", ", missing));
                }
                Units[path] = u;
                var groups = group == null ? (def.ItemUnits ?? new ItemUnit[0]).Where(g => g.Parent == path).ToList() : new List<ItemUnit>();
                var made = new HashSet<string>();
                foreach (var c in u.Menu.controls)
                {
                    var gi = groups.FindIndex(g => g.Items.Contains(c.name));
                    if (gi >= 0)
                    {
                        if (made.Add(groups[gi].Name)) u.Children.Add(CollectUnit(null, u, inFx, groups[gi]));
                        continue;
                    }
                    if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                    {
                        if (c.subMenu != null) u.Children.Add(CollectUnit(c, u, inFx));
                        continue;
                    }
                    foreach (var p in ParamsOf(c))
                    {
                        Own(ownersAll, p, u.Path);
                        if (inFx) Own(ownersFx, p, u.Path);
                        else extraParams.Add(p);
                    }
                    var isValue = c.type == VRCExpressionsMenu.Control.ControlType.Toggle || c.type == VRCExpressionsMenu.Control.ControlType.Button;
                    if (isValue && c.parameter != null && !string.IsNullOrEmpty(c.parameter.name))
                    {
                        if (!Owners.Values.TryGetValue(c.parameter.name, out var vals)) Owners.Values[c.parameter.name] = vals = new Dictionary<float, string>();
                        vals[c.value] = vals.TryGetValue(c.value, out var prev) ? MARebuildSplit.Lca(new[] { prev, u.Path }) : u.Path;
                    }
                    else if (!isValue)
                        foreach (var p in ParamsOf(c)) Owners.AnyValue[p] = Owners.AnyValue.TryGetValue(p, out var prev) ? MARebuildSplit.Lca(new[] { prev, u.Path }) : u.Path;
                }
                return u;
            }

            foreach (var c in desc.expressionsMenu.controls)
            {
                if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu != null && scope.Contains(c.name))
                    Roots.Add(CollectUnit(c, null, fxScope.Contains(c.name)));
                else
                    CollectBase(c);
            }
            foreach (var r in Roots) Owners.Parts.Add(r.Path);
            foreach (var p in def.PrefabUnits ?? new string[0]) Owners.Parts.Add(p);
            foreach (var kv in ownersFx)
            {
                if (baseParams.Contains(kv.Key) || extraParams.Contains(kv.Key)) continue;
                var l = Lca(kv.Value);
                if (l == null) continue;
                ParamUnit[kv.Key] = l;
            }
            foreach (var kv in ownersAll)
            {
                if (baseParams.Contains(kv.Key)) continue;
                var l = Lca(kv.Value);
                if (l == null) continue;
                AllParamUnit[kv.Key] = l;
                Owners.ParamUnit[kv.Key] = l;
                Units[l].Params.Add(kv.Key);
            }
            foreach (var kv in def.ExtraParamUnits)
            {
                if (baseParams.Contains(kv.Key) || AllParamUnit.ContainsKey(kv.Key) || !Units.TryGetValue(kv.Value, out var home)) continue;
                AllParamUnit[kv.Key] = kv.Value;
                home.Params.Add(kv.Key);
            }
            foreach (var p in baseParams)
            {
                Owners.Values.Remove(p);
                Owners.AnyValue.Remove(p);
            }
        }

        void MergeTree(MARebuildAvatarDef def, AnimatorController fx)
        {
            var main = fx.layers.First(l => l.name == def.MainLayer);
            var sm = main.stateMachine;
            var baseState = sm.defaultState;
            if (!(baseState != null && baseState.motion is BlendTree baseTree))
                throw new InvalidOperationException(def.MainLayer + " の既定ステートが BlendTree ではありません。");
            var others = MARebuildAnim.StatesIn(sm).Where(st => st != baseState && st.motion is BlendTree).ToList();
            if (others.Count > 1) throw new InvalidOperationException(def.MainLayer + " に BlendTree のステートが 3 つ以上あります。");
            var otherTree = baseTree;
            if (others.Count == 1)
            {
                var t = baseState.transitions.FirstOrDefault(tr => tr.destinationState == others[0]);
                if (t == null || t.conditions.Length != 1 || t.conditions[0].parameter != def.SplitParameter ||
                    t.conditions[0].mode != AnimatorConditionMode.Greater)
                    throw new InvalidOperationException(def.MainLayer + " の 2 つのステートの切り替えが " + def.SplitParameter + " だけではありません。");
                otherTree = (BlendTree)others[0].motion;
            }
            var root = (BlendTree)MARebuildAnim.Merge(baseTree, otherTree, def.SplitParameter, MergedNodes, Splits, baseTree.name);

            void Assign(Motion m)
            {
                if (m == null) return;
                var us = new HashSet<string>(MARebuildAnim.ParamsIn(m).Where(ParamUnit.ContainsKey).Select(p => ParamUnit[p]));
                if (us.Count == 0)
                {
                    pendingFree.Add(m);
                    return;
                }
                if (us.Count == 1)
                {
                    Units[us.First()].Branches.Add(m);
                    return;
                }
                if (m is BlendTree bt && MARebuildAnim.IsParallel(bt, ConstantParam))
                {
                    foreach (var c in bt.children) Assign(c.motion);
                    return;
                }
                var l = Lca(us);
                if (l != null) Units[l].Branches.Add(m);
                else
                {
                    CommonBranches.Add(m);
                    Notes.Add("複数の大項目にまたがる枝を共通へ: " + m.name);
                }
            }
            foreach (var c in root.children) Assign(c.motion);
            SplitByCurveOwners(def);
        }

        /// <summary>部品に割り振った枝のうち、def.CurveOwners で中の部品が持ち主と決めたカーブを、同じ形の枝に分けてその部品へ移す。</summary>
        void SplitByCurveOwners(MARebuildAvatarDef def)
        {
            if (def.CurveOwners.Count == 0) return;
            bool Under(string p, string top) => p == top || p.StartsWith(top + "/");
            var replaced = new HashSet<string>(def.ShapeRules.Select(r => r.Mesh + "|blendShape." + r.Shape));
            foreach (var u in Units.Values.ToList())
            foreach (var m in u.Branches.ToList())
            {
                string OwnerOf(EditorCurveBinding b) =>
                    def.CurveOwners.Where(kv => Under(b.path, kv.Key) && Units.ContainsKey(kv.Value) && kv.Value.StartsWith(u.Path + "/"))
                        .OrderByDescending(kv => kv.Key.Length).Select(kv => kv.Value).FirstOrDefault() ?? "";
                var all = MARebuildAnim.ClipsIn(m).Distinct().SelectMany(MARebuildAnim.BindingsOf).ToList();
                var owners = all.Select(OwnerOf).Where(o => o != "").Distinct().OrderBy(o => o).ToList();
                if (owners.Count == 0) continue;
                foreach (var o in owners)
                    Units[o].Branches.Add(MARebuildAnim.Filter(m, b => OwnerOf(b) == o, MergedNodes, TempClips));
                var at = u.Branches.IndexOf(m);
                u.Branches.RemoveAt(at);
                if (all.Any(b => OwnerOf(b) == "" && !replaced.Contains(b.path + "|" + b.propertyName)))
                    u.Branches.Insert(at, MARebuildAnim.Filter(m, b => OwnerOf(b) == "", MergedNodes, TempClips));
                Notes.Add("枝 " + m.name + " (" + u.Path + ") のカーブを持ち主の部品へ分けた → " + string.Join(", ", owners));
            }
        }

        readonly List<Motion> pendingFree = new List<Motion>();

        void AssignLayers(MARebuildAvatarDef def, VRCAvatarDescriptor desc, AnimatorController fx)
        {
            var ep = new HashSet<string>(desc.expressionParameters.parameters.Where(p => !string.IsNullOrEmpty(p.name)).Select(p => p.name));
            foreach (var layer in fx.layers)
            {
                if (layer.name == def.MainLayer) continue;
                var reads = new HashSet<string>();
                var writes = new HashSet<string>();
                MARebuildAnim.LayerParams(layer, reads, writes);
                string dest = null;
                var why = "";
                if (reads.Contains(Viseme)) why = "口の動き (Viseme) を読む";
                else if (reads.Any(p => ep.Contains(p) && !ParamUnit.ContainsKey(p)))
                    why = "部品にしない項目のパラメーターを読む: " + string.Join(",", reads.Where(p => ep.Contains(p) && !ParamUnit.ContainsKey(p)));
                else
                {
                    var us = new HashSet<string>(reads.Concat(writes).Where(ParamUnit.ContainsKey).Select(p => ParamUnit[p]));
                    if (us.Count == 0) why = "部品のパラメーターを使わない";
                    else
                    {
                        var l = Lca(us);
                        if (l == null) why = "複数の大項目にまたがる";
                        else if (reads.Any(GestureParams.Contains) && !us.Contains(l)) why = "手のジェスチャーと複数の部品を読む";
                        else dest = l;
                    }
                }
                if (dest == null)
                {
                    BaseLayers.Add(layer.name);
                    Notes.Add("レイヤー " + layer.name + " は元の FX に残す (" + why + ")");
                }
                else Units[dest].Layers.Add(layer.name);
            }
        }

        /// <summary>物の持ち主の部品 (部品の下へ移す物) を決める。</summary>
        void AssignObjects(MARebuildAvatarDef def, GameObject prefab, VRCAvatarDescriptor desc, AnimatorController fx, bool final)
        {
            var root = prefab.transform;
            foreach (var u in Units.Values)
            {
                u.OwnedObjects.Clear();
                u.Objects.Clear();
            }
            SharedObjects.Clear();
            void Say(string s)
            {
                if (final) Notes.Add(s);
            }
            bool Under(string p, string top) => p == top || p.StartsWith(top + "/");
            string UnitLca(IEnumerable<string> us)
            {
                var l = Lca(us);
                return l != null && Units.ContainsKey(l) ? l : null;
            }

            var activeBy = new Dictionary<string, HashSet<string>>();
            var animBy = new Dictionary<string, HashSet<string>>();
            void Note(IEnumerable<AnimationClip> clips, string owner)
            {
                foreach (var b in clips.SelectMany(MARebuildAnim.BindingsOf))
                {
                    if (!animBy.TryGetValue(b.path, out var a)) animBy[b.path] = a = new HashSet<string>();
                    a.Add(owner);
                    if (b.type != typeof(GameObject) || b.propertyName != "m_IsActive") continue;
                    if (!activeBy.TryGetValue(b.path, out var s)) activeBy[b.path] = s = new HashSet<string>();
                    s.Add(owner);
                }
            }
            foreach (var u in Units.Values) Note(u.Branches.SelectMany(MARebuildAnim.ClipsIn), u.Path);
            Note(pendingFree.SelectMany(MARebuildAnim.ClipsIn), "(共通)");
            Note(CommonBranches.SelectMany(MARebuildAnim.ClipsIn), "(共通)");
            foreach (var cl in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
            {
                if (!(cl.animatorController is AnimatorController ac)) continue;
                var isFx = cl.type == VRCAvatarDescriptor.AnimLayerType.FX;
                foreach (var layer in ac.layers)
                {
                    if (isFx && layer.name == def.MainLayer) continue;
                    var owner = isFx ? Units.Values.FirstOrDefault(u => u.Layers.Contains(layer.name))?.Path : null;
                    Note(MARebuildAnim.ClipsIn(layer.stateMachine), owner ?? "(元:" + cl.type + "/" + layer.name + ")");
                }
            }

            string PathOf(Transform t)
            {
                var parts = new List<string>();
                while (t != null && t != root)
                {
                    parts.Add(t.name);
                    t = t.parent;
                }
                parts.Reverse();
                return string.Join("/", parts);
            }
            int Depth(string p) => p.Count(ch => ch == '/');

            var refsInto = new Dictionary<string, HashSet<string>>();
            foreach (var comp in prefab.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp is Transform) continue;
                var so = new SerializedObject(comp);
                var it = so.GetIterator();
                var src = PathOf(comp.transform);
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var o = it.objectReferenceValue;
                    var tt = o is GameObject g ? g.transform : (o as Component)?.transform;
                    if (tt == null || !tt.IsChildOf(root)) continue;
                    var tp = PathOf(tt);
                    if (!refsInto.TryGetValue(tp, out var s)) refsInto[tp] = s = new HashSet<string>();
                    s.Add(src);
                }
            }

            var humanoid = new HashSet<Transform>();
            var animator = prefab.GetComponent<Animator>();
            if (animator != null && animator.avatar != null && animator.avatar.isHuman)
            {
                var byName = new Dictionary<string, Transform>();
                foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                    if (!byName.ContainsKey(t.name)) byName[t.name] = t;
                foreach (var hb in animator.avatar.humanDescription.human)
                    for (var t = byName.TryGetValue(hb.boneName, out var bt) ? bt : null; t != null && t != root; t = t.parent)
                        humanoid.Add(t);
            }

            var cand = new Dictionary<string, string>();
            foreach (var kv in activeBy)
            {
                if (kv.Key == "" || kv.Value.Any(o => o.StartsWith("(")) || root.Find(kv.Key) == null) continue;
                var l = UnitLca(kv.Value);
                if (l != null) cand[kv.Key] = l;
            }
            var tops = new Dictionary<string, string>();
            foreach (var kv in cand)
            {
                var outer = cand.Keys.Where(o => o != kv.Key && Under(kv.Key, o)).OrderByDescending(o => o.Length).FirstOrDefault();
                if (outer == null || cand[outer] != kv.Value) tops[kv.Key] = kv.Value;
            }
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true).OrderByDescending(x => Depth(PathOf(x))))
            {
                if (t == root || humanoid.Contains(t)) continue;
                var p = PathOf(t);
                if (tops.Keys.Any(o => Under(p, o))) continue;
                var inner = tops.Where(kv => kv.Key.StartsWith(p + "/")).ToList();
                if (inner.Count == 0) continue;
                var l = UnitLca(inner.Select(kv => kv.Value));
                if (l == null) continue;
                var ok = true;
                foreach (var tt in t.GetComponentsInChildren<Transform>(true))
                {
                    var tp = PathOf(tt);
                    if (inner.Any(kv => Under(tp, kv.Key))) continue;
                    if (tt != t && tt.GetComponents<Component>().Any(c => !(c is Transform))) ok = false;
                    else if (animBy.TryGetValue(tp, out var who) && who.Any(w => !Under(w, l))) ok = false;
                    if (!ok) break;
                }
                if (ok) tops[p] = l;
            }
            string TopOf(string path) => tops.Keys.Where(o => Under(path, o)).OrderByDescending(o => o.Length).FirstOrDefault();
            foreach (var p in tops.Keys.OrderByDescending(Depth).ToList())
            {
                if (!tops.ContainsKey(p)) continue;
                var unit = tops[p];
                var bad = new List<string>();
                var users = new HashSet<string>();
                foreach (var tt in root.Find(p).GetComponentsInChildren<Transform>(true))
                {
                    var tp = PathOf(tt);
                    if (TopOf(tp) != p) continue;
                    if (!refsInto.TryGetValue(tp, out var rs)) continue;
                    foreach (var r in rs)
                    {
                        if (Under(r, p)) continue;
                        var rt = TopOf(r);
                        if (rt == null) bad.Add(tp + " <- " + r);
                        else users.Add(tops[rt]);
                    }
                }
                if (bad.Count > 0)
                {
                    tops.Remove(p);
                    Say("物 " + p + " は外から参照されているので動かさない: " + string.Join(" / ", bad.Take(3)));
                    continue;
                }
                users.Remove(unit);
                if (users.Count == 0) continue;
                var l = UnitLca(users.Append(unit));
                if (l == null)
                {
                    tops.Remove(p);
                    Say("物 " + p + " はほかの機能の部品 (" + string.Join(", ", users) + ") から参照されるので動かさない");
                    continue;
                }
                tops[p] = l;
                Say("物 " + p + " は " + string.Join(", ", users) + " からも参照されるので、両方を含む " + l + " へ");
            }
            foreach (var kv in def.ObjectUnits)
            {
                if (!Units.ContainsKey(kv.Value))
                {
                    Say("物 " + kv.Key + " の指定先 " + kv.Value + " という部品がありません");
                    continue;
                }
                if (root.Find(kv.Key) == null)
                {
                    Say("指定された物 " + kv.Key + " がありません");
                    continue;
                }
                foreach (var o in tops.Keys.Where(o => Under(o, kv.Key) || Under(kv.Key, o)).ToList()) tops.Remove(o);
                var outside = root.Find(kv.Key).GetComponentsInChildren<Transform>(true)
                    .Where(tt => refsInto.ContainsKey(PathOf(tt)))
                    .SelectMany(tt => refsInto[PathOf(tt)].Where(r => !Under(r, kv.Key)))
                    .ToList();
                if (outside.Count > 0)
                    Say("指定された物 " + kv.Key + " は外から参照されています (" + string.Join(" / ", outside.Take(3)) + ")");
                tops[kv.Key] = kv.Value;
                Say("物 " + kv.Key + " は指定どおり " + kv.Value + " へ");
            }
            bool Depends(string outer, string inner)
            {
                for (var t = root.Find(inner)?.parent; t != null && t != root; t = t.parent)
                {
                    var tp = PathOf(t);
                    if (!Under(tp, outer)) break;
                    if (!t.gameObject.activeSelf || activeBy.ContainsKey(tp)) return true;
                    if (t.GetComponents<Component>().Any(c => c != null && c.GetType().Name.Contains("Constraint"))) return true;
                    if (t.localPosition.sqrMagnitude > 1e-10f || Quaternion.Angle(t.localRotation, Quaternion.identity) > 0.01f ||
                        (t.localScale - Vector3.one).sqrMagnitude > 1e-10f) return true;
                    if (tp == outer) break;
                }
                return false;
            }
            bool InUnit(string a, string b)
            {
                for (var i = 0; a != null && i < 16; i++)
                {
                    if (Under(a, b)) return true;
                    a = def.UnitHomes.TryGetValue(a, out var h) ? h : a.Contains("/") ? a.Substring(0, a.LastIndexOf('/')) : null;
                }
                return false;
            }
            foreach (var q in tops.Keys.OrderBy(Depth).ToList())
            {
                var outer = tops.Keys.Where(o => o != q && Under(q, o)).OrderByDescending(o => o.Length).FirstOrDefault();
                if (outer == null || InUnit(tops[q], tops[outer]) || !Depends(outer, q)) continue;
                Say("物 " + q + " は " + outer + " の中でないと成り立たない (位置・表示) ので、" + tops[outer] + " へ一緒に入れる (切り替えは " + tops[q] + " のまま)");
                tops[q] = tops[outer];
            }
            foreach (var p in tops.Keys.ToList())
            {
                var outer = tops.Keys.Where(o => o != p && Under(p, o)).OrderByDescending(o => o.Length).FirstOrDefault();
                if (outer != null && tops[outer] == tops[p]) tops.Remove(p);
            }
            if (def.KeepAtRoot != null && def.KeepAtRoot.Length > 0 && !string.IsNullOrEmpty(def.SharedPartName))
                foreach (Transform c in root)
                {
                    if (def.KeepAtRoot.Contains(c.name) || tops.ContainsKey(c.name) || humanoid.Contains(c)) continue;
                    SharedObjects.Add(c.name);
                }

            foreach (var kv in tops.OrderBy(k => k.Key))
            {
                var u = Units[kv.Value];
                u.OwnedObjects.Add(kv.Key);
                if (!def.KeepObjectsUnder.Any(k => Under(kv.Key, k))) u.Objects.Add(kv.Key);
            }
            if (final)
            {
                var nested = tops.Keys.Count(p => tops.Keys.Any(o => o != p && Under(p, o)));
                Say("物: 部品の下へ " + tops.Count + " 個 (うち入れ子 " + nested + ")、" + def.SharedPartName + " へ " + SharedObjects.Count + " 個 (" +
                    string.Join(", ", SharedObjects) + ")");
            }
        }

        /// <summary>どの部品のパラメーターも読まない木の枝 (元は「共通」) を割り振る。</summary>
        void AssignFreeBranches(MARebuildAvatarDef def, GameObject prefab)
        {
            bool Under(string p, string top) => p == top || p.StartsWith(top + "/");
            bool Dead(EditorCurveBinding b) => AnimationUtility.GetAnimatedObject(prefab, b) == null;
            var owned = Units.Values.SelectMany(u => u.OwnedObjects.Select(o => (obj: o, unit: u.Path))).ToList();
            var cache = new Dictionary<string, string>();
            string OwnerOf(string path)
            {
                if (cache.TryGetValue(path, out var hit)) return hit;
                var r = def.BranchOwners.Where(kv => Under(path, kv.Key) && Units.ContainsKey(kv.Value))
                    .OrderByDescending(kv => kv.Key.Length).Select(kv => kv.Value).FirstOrDefault();
                if (r == null)
                {
                    var deep = owned.Where(x => Under(path, x.obj)).OrderByDescending(x => x.obj.Length).FirstOrDefault();
                    r = deep.obj != null ? deep.unit : null;
                }
                if (r == null)
                {
                    var below = owned.Where(x => Under(x.obj, path)).Select(x => x.unit).Distinct().ToList();
                    var l = below.Count > 0 ? Lca(below) : null;
                    if (l != null && Units.ContainsKey(l)) r = l;
                }
                return cache[path] = r ?? "";
            }
            foreach (var m in pendingFree)
            {
                var all = MARebuildAnim.ClipsIn(m).SelectMany(MARebuildAnim.BindingsOf).ToList();
                if (all.Count == 0)
                {
                    var target = Units.Values.FirstOrDefault(u => u.Branches.Any(b => b != null && m.name.StartsWith(b.name)));
                    if (target != null) target.Branches.Add(m);
                    else CommonBranches.Add(m);
                    continue;
                }
                var live = all.Where(b => !Dead(b)).ToList();
                if (live.Count == 0)
                {
                    Notes.Add("どこにも届かない枝を外した: " + m.name + " (" + string.Join(", ", all.Select(b => b.path).Distinct().Take(4)) + ")");
                    continue;
                }
                var owners = live.Select(b => OwnerOf(b.path)).Distinct().OrderBy(o => o).ToList();
                var dead = all.Count - live.Count;
                if (owners.Count == 1)
                {
                    if (owners[0] == "") CommonBranches.Add(m);
                    else Units[owners[0]].Branches.Add(m);
                    Notes.Add("部品のパラメーターを読まない枝 " + m.name + " → " + (owners[0] == "" ? "(共通)" : owners[0]) +
                              (dead > 0 ? " (届かないカーブ " + dead + " 本は抜く)" : ""));
                    continue;
                }
                foreach (var o in owners)
                {
                    var part = MARebuildAnim.Filter(m, b => !Dead(b) && OwnerOf(b.path) == o, MergedNodes, TempClips);
                    if (o == "") CommonBranches.Add(part);
                    else Units[o].Branches.Add(part);
                }
                Notes.Add("部品のパラメーターを読まない枝 " + m.name + " を持ち主ごとに分けた → " +
                          string.Join(", ", owners.Select(o => o == "" ? "(共通)" : o)) + (dead > 0 ? " (届かないカーブ " + dead + " 本は抜く)" : ""));
            }
            pendingFree.Clear();
        }
    }
}
