using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>ひな形 (Variant・大項目ごとの空プレハブ・空の FX・空の共通 BT) を置き、メニューのサブメニューごとにメニュー・パラメーター・アニメーション・物をまとめた MA の部品を書き足す。</summary>
    /// <summary>組み直しの対象の状態。</summary>
    internal enum MARebuildTargetState
    {
        /// <summary>アバターが入っていない。</summary>
        Missing,
        /// <summary>アバターのファイルの一部が無い。</summary>
        Incomplete,
        /// <summary>アバターはあり、まだ作っていない。</summary>
        NotCreated,
        /// <summary>作ったあとで Variant が消えている。</summary>
        VariantLost,
        /// <summary>作ってある。</summary>
        Ready,
    }

    internal static class MARebuildGenerator
    {
        internal const string Log = "[ReFrame MA Rebuild] ";
        internal const string ConstantParam = "Float1";

        public static bool IsAvatarPresent(MARebuildAvatarDef def) =>
            MARebuildGuid.PathOf(def.FolderGuid) != null &&
            MARebuildGuid.PathOf(def.PrefabGuid) != null &&
            MARebuildGuid.PathOf(def.FxGuid) != null;

        /// <summary>対象のアバターがプロジェクトにあるか、作った Variant が残っているかを調べる。</summary>
        internal static MARebuildTargetState CheckTarget(MARebuildAvatarDef def, bool generated)
        {
            if (!IsAvatarPresent(def))
                return MARebuildGuid.PathOf(def.FolderGuid) != null || MARebuildGuid.PathOf(def.PrefabGuid) != null || MARebuildGuid.PathOf(def.FxGuid) != null
                    ? MARebuildTargetState.Incomplete
                    : MARebuildTargetState.Missing;
            if (!generated) return MARebuildTargetState.NotCreated;
            return MARebuildGuid.PathOf(def.TemplateVariantGuid) != null ? MARebuildTargetState.Ready : MARebuildTargetState.VariantLost;
        }

        public static string PartGuid(MARebuildAvatarDef def, string name) => MARebuildGuid.Make(def.Key, "part/" + name);

        sealed class PatchInfo
        {
            public VRCAvatarDescriptor.AnimLayerType Type;
            public string Layer;
            public AnimatorController Controller;
            public List<string> Replace = new List<string>();
            public List<string> Remove = new List<string>();
            public List<string> ReplaceContent = new List<string>();
            public List<string> RemoveTransitions = new List<string>();
            public int Order;
            public bool KeepTargetOrder;
            public int WriteDefaults = -1;
            /// <summary>Controller の全部の層を、同じ名前の層へ丸ごと入れる (def.BaseLayerUnits)。</summary>
            public bool WholeLayers;
            /// <summary>モーションをメニューの項目が持つステート (def.ItemStateParams)。</summary>
            public List<string> ItemStates = new List<string>();
            /// <summary>Action への登録の名前 (塊の名前)。</summary>
            public string Name = "";
        }

        sealed class Ctx
        {
            public MARebuildAvatarDef Def;
            public MARebuildPlan Plan;
            public Dictionary<string, VRCExpressionParameters.Parameter> EpEntries;
            /// <summary>使われ方から決めた同期パラメーターのビット幅。</summary>
            public Dictionary<string, MARebuildBits.Choice> Bits = new Dictionary<string, MARebuildBits.Choice>();
            /// <summary>値を付け替えるパラメーター。</summary>
            public Dictionary<string, ValueRemap> Remaps = new Dictionary<string, ValueRemap>();
            public readonly Dictionary<string, List<MARebuildMotion.Entry>> Motions =
                new Dictionary<string, List<MARebuildMotion.Entry>>();
            public string BaseBasePath;
            public readonly Dictionary<string, List<(BlendTree tree, bool relative)>> Trees = new Dictionary<string, List<(BlendTree, bool)>>();
            public readonly Dictionary<string, AnimatorController> Controllers = new Dictionary<string, AnimatorController>();
            public readonly Dictionary<string, string> UnitPrefabs = new Dictionary<string, string>();
            public BlendTree Common;
            public readonly Dictionary<string, List<PatchInfo>> Patches = new Dictionary<string, List<PatchInfo>>();
            public void AddPatch(string unit, PatchInfo p)
            {
                if (!Patches.TryGetValue(unit, out var l)) Patches[unit] = l = new List<PatchInfo>();
                l.Add(p);
            }
            public string BaseGesturePath, BaseActionPath;
            /// <summary>Action レイヤーの部品の子に置く部品 (ActionChunk.UnderAction)。</summary>
            public readonly List<string> ActionChildren = new List<string>();
        }

        public static string Generate(MARebuildAvatarDef def, bool rebuild)
        {
            var folder = MARebuildGuid.PathOf(def.FolderGuid);
            var prefabPath = MARebuildGuid.PathOf(def.PrefabGuid);
            var fxPath = MARebuildGuid.PathOf(def.FxGuid);
            var prefab = prefabPath != null ? AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) : null;
            var fx = fxPath != null ? AssetDatabase.LoadAssetAtPath<AnimatorController>(fxPath) : null;
            var desc = prefab != null ? prefab.GetComponent<VRCAvatarDescriptor>() : null;
            if (folder == null || fx == null || desc == null)
                throw new InvalidOperationException(def.Label + " の配布物が見つかりません。");
            if (!fx.layers.Any(l => l.name == def.MainLayer))
                throw new InvalidOperationException(def.Label + " の FX に " + def.MainLayer + " レイヤーがありません。");

            var log = new StringBuilder();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var laps = new List<string>();
            void Lap(string what)
            {
                laps.Add(what + " " + (clock.ElapsedMilliseconds / 1000f).ToString("0.0"));
                clock.Restart();
            }
            var copied = MARebuildTemplates.CopyMissing(def.Template, folder);
            foreach (var p in copied) log.AppendLine("ひな形: " + p);
            if (copied.Contains(MARebuildGuid.PathOf(def.TemplateFxGuid))) rebuild = true;
            var variantPath = EnsureVariantPlace(def, log);
            var baseFxPath = MARebuildGuid.PathOf(def.TemplateFxGuid);
            if (variantPath == null || baseFxPath == null)
                throw new InvalidOperationException("ひな形が見つかりません。");
            var fxDir = Path.GetDirectoryName(baseFxPath).Replace('\\', '/');
            var rootDir = Path.GetDirectoryName(fxDir).Replace('\\', '/');
            var exprDir = MARebuildGuid.EnsureFolder(rootDir, "Expression", MARebuildGuid.Make(def.Key, "folder/Expression"));
            var partsDir = MARebuildGuid.EnsureFolder(rootDir, "Parts", MARebuildGuid.Make(def.Key, "folder/Parts"));

            Lap("ひな形・置き場");
            var plan = MARebuildPlan.Build(def, prefab, fx);
            foreach (var n in plan.Notes) log.AppendLine("・" + n);
            var defaultOff = ComputeDefaultOff(def, plan, prefab, fx, desc, log);
            Lap("分け方");
            var clipDir = MARebuildGuid.EnsureFolder(fxDir, "Clips", MARebuildGuid.Make(def.Key, "folder/FX/Clips"));
            var clipMap = BuildStrippedClips(def, plan, prefab, clipDir, rebuild, log);
            Lap("クリップ");
            var ctx = new Ctx
            {
                Def = def,
                Plan = plan,
                EpEntries = desc.expressionParameters.parameters.Where(p => !string.IsNullOrEmpty(p.name))
                    .GroupBy(p => p.name).ToDictionary(g => g.Key, g => g.First()),
                Bits = def.OptimizeBitWidths ? MARebuildBits.Plan(prefab, desc, log) : new Dictionary<string, MARebuildBits.Choice>(),
            };
            PlanPoseRemaps(ctx, desc, log);
            PlanHeightRanges(ctx, desc, log);
            try
            {
                var ep = EnsureParameters(def, desc, plan, ctx.Bits, ctx.Remaps, exprDir, rebuild, log);
                var menu = EnsureRootMenu(def, exprDir, rebuild);
                var baseFx = AssetDatabase.LoadAssetAtPath<AnimatorController>(baseFxPath);
                if (rebuild || baseFx.layers.Length == 0) FillBaseFx(def, fxPath, baseFxPath, plan, clipMap, log);
                if (plan.CommonBranches.Count > 0)
                {
                    var commonPath = EnsureCommonTree(def, fxDir);
                    ctx.Common = AssetDatabase.LoadAssetAtPath<BlendTree>(commonPath);
                    if (rebuild || ctx.Common.children.Length == 0) FillCommon(plan, ctx.Common, commonPath, log);
                }
                Lap("パラメーター・土台の FX");
                var moved = plan.MovedObjects.ToList();
                var treePaths = new Dictionary<string, List<(string path, bool relative)>>();
                using (new MARebuildGuid.Batch())
                    foreach (var u in plan.AllUnits)
                    {
                        if (u.Branches.Count > 0) treePaths[u.Path] = EnsureUnitTrees(def, u, moved, fxDir, rebuild, log);
                        if (u.Layers.Count > 0) ctx.Controllers[u.Path] = EnsureUnitFx(def, u, fxPath, fxDir, clipMap, rebuild, log);
                    }
                AssetDatabase.SaveAssets();
                foreach (var kv in treePaths)
                    ctx.Trees[kv.Key] = kv.Value.Select(t => (AssetDatabase.LoadAssetAtPath<BlendTree>(t.path), t.relative)).ToList();
                Lap("部品の木・FX");
                SplitGestureAndAction(ctx, desc, rootDir, rebuild, log);
                Lap("Gesture・Action");
                ctx.BaseBasePath = EnsureBaseRemap(ctx, desc, rootDir, rebuild, log);
                SplitBaseLayers(ctx, desc, rebuild, log);
                SplitBaseMotions(ctx, rebuild, log);
                MoveBaseLayers(ctx, rebuild, log);
                SplitItemStates(ctx, rebuild, log);
                Lap("Base");
                if (rebuild) DropDeadStates(def, fxDir, log);
                if (rebuild) DropParameters(def, rootDir, log);
                Lap("使わない物を消す");

                var parts = new List<string>();
                var others = new List<(string path, VRCExpressionsMenu.Control control)>();
                using (new MARebuildGuid.Batch())
                {
                    foreach (var p in def.PrefabUnits)
                        if (plan.Units.ContainsKey(p)) ctx.UnitPrefabs[p] = EnsurePart(def, partsDir, p, log);
                    foreach (var c in desc.expressionsMenu.controls)
                    {
                        var unit = plan.Roots.FirstOrDefault(u => u.Control == c);
                        var path = EnsurePart(def, partsDir, c.name, log);
                        if (unit != null) ctx.UnitPrefabs[unit.Path] = path;
                        else others.Add((path, c));
                        if (unit == null || !def.UnitHomes.ContainsKey(unit.Path)) parts.Add(path);
                    }
                }
                foreach (var kv in ctx.UnitPrefabs.OrderByDescending(k => k.Key.Count(ch => ch == '/')).ToList())
                    FillPart(ctx, kv.Value, plan.Units[kv.Key], null, log);
                foreach (var (path, c) in others) FillPart(ctx, path, null, c, log);
                if (plan.CommonBranches.Count > 0)
                {
                    var path = EnsurePart(def, partsDir, def.CommonName, log);
                    FillPart(ctx, path, null, null, log);
                    parts.Add(path);
                }
                var sharedChildren = new List<string>();
                var ownHomed = new List<string>();
                foreach (var ch in def.ActionChunks ?? new ActionChunk[0])
                {
                    if (!ch.OwnPart || !ctx.Patches.ContainsKey(ch.Unit)) continue;
                    var path = EnsurePart(def, partsDir, ch.Unit, log);
                    FillPatchPart(ctx, path, ch.Unit, log);
                    if (!string.IsNullOrEmpty(ch.HomeUnit) && ctx.UnitPrefabs.TryGetValue(ch.HomeUnit, out var hostPath))
                    {
                        var host = PrefabUtility.LoadPrefabContents(hostPath);
                        try
                        {
                            var at = string.IsNullOrEmpty(ch.HomePath) ? host.transform : host.transform.Find(ch.HomePath);
                            if (at == null) log.AppendLine("・Action の塊 " + ch.Name + " の置き場 " + ch.HomeUnit + "/" + ch.HomePath + " がありません");
                            else
                            {
                                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                                if (!at.Cast<Transform>().Any(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset))
                                {
                                    PrefabUtility.InstantiatePrefab(asset, at);
                                    PrefabUtility.SaveAsPrefabAsset(host, hostPath);
                                }
                                log.AppendLine("Action の塊 " + ch.Name + " の部品を " + ch.HomeUnit + "/" + ch.HomePath + " の中に置いた");
                            }
                        }
                        finally { PrefabUtility.UnloadPrefabContents(host); }
                        ownHomed.Add(path);
                    }
                    else if (ch.UnderAction && def.BaseInShared) { ctx.ActionChildren.Add(path); ownHomed.Add(path); }
                    else if (ch.InShared && plan.SharedObjects.Count > 0) { sharedChildren.Add(path); ownHomed.Add(path); }
                    else parts.Add(path);
                }
                Lap("部品のプレハブ");
                List<ParameterConfig> sharedParams = null;
                if (def.BaseInShared && plan.SharedObjects.Count > 0)
                {
                    var lp = BuildLayerParts(ctx, desc, ep, baseFxPath, partsDir, log, out sharedParams);
                    sharedChildren.InsertRange(0, lp);
                    ownHomed.AddRange(lp);
                }
                sharedChildren = sharedChildren.Distinct().ToList();
                ownHomed = ownHomed.Distinct().ToList();
                string sharedPath = null;
                if (plan.SharedObjects.Count > 0)
                {
                    sharedPath = EnsurePart(def, partsDir, def.SharedPartName, log, def.SharedPartGuidName);
                    FillSharedPart(ctx, sharedPath, sharedChildren, log, sharedParams);
                    parts.Add(sharedPath);
                }
                Lap("レイヤーの部品・土台");
                var homed = def.UnitHomes.Keys.Where(ctx.UnitPrefabs.ContainsKey).Select(k => ctx.UnitPrefabs[k]).ToList();
                homed.AddRange(ownHomed);
                var menuTree = desc.expressionsMenu.controls.Select(c =>
                {
                    var unit = plan.Roots.FirstOrDefault(u => u.Control == c);
                    return unit != null ? MenuNodeFor(ctx, unit) : new MenuNode { Name = c.name, Key = c.name };
                }).ToList();
                FillVariant(def, variantPath, plan, ep, menu, baseFxPath, ctx.BaseGesturePath, ctx.BaseActionPath, ctx.BaseBasePath, parts,
                    homed, menuTree, defaultOff, log, sharedPath, def.BaseInShared ? EnsureEmptyParameters(def, exprDir, rebuild) : null);
            }
            finally
            {
                foreach (var n in plan.MergedNodes)
                    if (n != null && !EditorUtility.IsPersistent(n)) Object.DestroyImmediate(n);
                foreach (var c in plan.TempClips)
                    if (c != null && !EditorUtility.IsPersistent(c)) Object.DestroyImmediate(c);
                foreach (var m in plan.TempMenus)
                    if (m != null && !EditorUtility.IsPersistent(m)) Object.DestroyImmediate(m);
                AssetDatabase.SaveAssets();
            }
            Lap("Variant");
            log.AppendLine("所要 (秒): " + string.Join("、", laps));
            return log.ToString();
        }

        static string SafeName(string unitPath) => unitPath.Replace('/', '_').Replace('&', '_');

        /// <summary>値を付け替えるパラメーター (姿勢の刻み・高さの範囲) なら付け替えた値 (ほかはそのまま)。</summary>
        static float Scaled(Dictionary<string, ValueRemap> scales, string param, float v) =>
            scales != null && !string.IsNullOrEmpty(param) && scales.TryGetValue(param, out var s) ? s.Apply(v) : v;

        static AnimatorController BaseController(VRCAvatarDescriptor desc) =>
            desc.baseAnimationLayers.Where(l => l.type == VRCAvatarDescriptor.AnimLayerType.Base && !l.isDefault)
                .Select(l => l.animatorController as AnimatorController).FirstOrDefault(c => c != null);

        /// <summary>コントローラーの中で、param を横の軸で読むブレンドツリー (入れ子も)。</summary>
        static List<BlendTree> TreesReading(AnimatorController ac, string param)
        {
            var res = new List<BlendTree>();
            void Walk(Motion m)
            {
                if (!(m is BlendTree bt) || res.Contains(bt)) return;
                if (bt.blendParameter == param) res.Add(bt);
                foreach (var ch in bt.children) Walk(ch.motion);
            }
            foreach (var layer in ac.layers)
            {
                var sms = new List<AnimatorStateMachine> { layer.stateMachine };
                while (sms.Count > 0)
                {
                    var sm = sms[0];
                    sms.RemoveAt(0);
                    if (sm == null) continue;
                    foreach (var cs in sm.states) Walk(cs.state.motion);
                    foreach (var csm in sm.stateMachines) sms.Add(csm.stateMachine);
                }
            }
            return res;
        }

        /// <summary>クリップのカーブが全部一定の値か (どのキーも同じ値、物の参照のカーブなし)。</summary>
        static bool IsConstantClip(AnimationClip clip) =>
            clip != null && AnimationUtility.GetObjectReferenceCurveBindings(clip).Length == 0 &&
            AnimationUtility.GetCurveBindings(clip).All(b =>
            {
                var k = AnimationUtility.GetEditorCurve(clip, b)?.keys;
                return k != null && k.Length > 0 && k.All(x => Mathf.Approximately(x.value, k[0].value));
            });

        static float ConstantValue(AnimationClip clip, EditorCurveBinding b) => AnimationUtility.GetEditorCurve(clip, b).keys[0].value;

        /// <summary>姿勢の刻みの合わせ直し の倍率を決め、同期の側のビット幅 (符号なし) を入れる。</summary>
        static void PlanPoseRemaps(Ctx ctx, VRCAvatarDescriptor desc, StringBuilder log)
        {
            foreach (var r in ctx.Def.PoseRemaps ?? new PoseRemap[0])
            {
                var all = MARebuildBits.WrittenValues(desc, r.Local).Concat(MARebuildBits.WrittenValues(desc, r.Synced)).ToList();
                var vals = all.Where(v => v >= 0).ToList();
                var max = vals.Count > 0 ? vals.Max() : 0f;
                if (max * r.Scale > 1f + 1e-5f)
                {
                    log.AppendLine("・" + r.Synced + " は番号 (最大 " + max + ") が " + r.Bits + " ビットの刻みに入らないので合わせ直さない");
                    continue;
                }
                var onGrid = all.All(v => Math.Abs(v / r.OldStep - Math.Round(v / r.OldStep)) < 1e-3);
                var rm = new ValueRemap { Scale = r.Scale, OldStep = onGrid ? r.OldStep : 0f, NewStep = 1f / ((1 << r.Bits) - 2) };
                ctx.Remaps[r.Local] = rm;
                ctx.Remaps[r.Synced] = rm;
                ctx.Bits[r.Synced] = new MARebuildBits.Choice { BitWidth = r.Bits, Flipped = true, Why = "姿勢の刻みを 1/" + ((1 << r.Bits) - 2) + " に合わせ直した" };
                log.AppendLine("姿勢の刻み: " + r.Local + " / " + r.Synced + " を ×" + r.Scale.ToString("0.####") + " (0.01 刻み → 1/" + ((1 << r.Bits) - 2) +
                               " 刻み、最大 " + max + " → " + (max * r.Scale).ToString("0.####") + ")、同期は " + r.Bits + " ビット符号なし" +
                               (onGrid ? "、条件の閾値は半刻みへ" : "、刻みの上に無い値があるので条件の閾値は掛けるだけ"));
            }
        }

        /// <summary>高さの範囲 の付け替えを決め、ビット幅 (符号なし) を入れる。</summary>
        static void PlanHeightRanges(Ctx ctx, VRCAvatarDescriptor desc, StringBuilder log)
        {
            var ac = BaseController(desc);
            foreach (var h in ctx.Def.HeightRanges ?? new HeightRange[0])
            {
                var trees = ac != null ? TreesReading(ac, h.Param) : new List<BlendTree>();
                string why = null;
                if (trees.Count == 0) why = "Base に " + h.Param + " で読む木が無い";
                foreach (var bt in trees)
                {
                    if (why != null) break;
                    var ch = bt.children;
                    if (bt.blendType != BlendTreeType.Simple1D || ch.Length != 2 || Math.Abs(ch[0].threshold) > 1e-5f || Math.Abs(ch[1].threshold - 1f) > 1e-5f)
                        why = "木 " + bt.name + " が 1 次元・子 2 つ (0 と 1) ではない";
                    else if (!(ch[0].motion is AnimationClip a) || !(ch[1].motion is AnimationClip b) || !IsConstantClip(a) || !IsConstantClip(b))
                        why = "木 " + bt.name + " の子が一定のクリップではない";
                    else if (!new HashSet<EditorCurveBinding>(AnimationUtility.GetCurveBindings(a)).SetEquals(AnimationUtility.GetCurveBindings(b)))
                        why = "木 " + bt.name + " の 2 つのクリップのカーブの組が違う";
                }
                if (why == null && (!ctx.EpEntries.TryGetValue(h.Param, out var e) || e.valueType != VRCExpressionParameters.ValueType.Float))
                    why = h.Param + " が Float の表情パラメーターではない";
                var d = why == null ? ctx.EpEntries[h.Param].defaultValue : 0f;
                if (why == null && !(d > 0f && d < 1f)) why = "既定値 " + d + " が 0 と 1 の間ではない";
                if (why == null && ctx.Remaps.ContainsKey(h.Param)) why = "ほかの付け替え (姿勢の刻み) と重なる";
                if (why != null)
                {
                    log.AppendLine("・高さの範囲 " + h.Param + " は変えない: " + why);
                    continue;
                }
                var n = (1 << h.Bits) - 2;
                var natural = d / (d + h.Up * (1f - d));
                var mid = Mathf.Clamp(Mathf.Round(natural * n), 1, n - 1) / n;
                var up = h.Up;
                ctx.Remaps[h.Param] = new ValueRemap
                {
                    Map = v => v <= d ? mid * v / d : mid + (1f - mid) * (v - d) / ((1f - d) * up),
                    Height = h,
                    HeightMid = mid,
                    HeightDefault = d,
                };
                ctx.Bits[h.Param] = new MARebuildBits.Choice { BitWidth = h.Bits, Flipped = true, Why = "高さの範囲 上 ×" + up };
                log.AppendLine("高さの範囲: " + h.Param + " 上 ×" + up + "、既定 " + d + " → " + mid.ToString("0.#####") + " (= " + Mathf.Round(mid * n) + "/" + n +
                               ")、木 " + trees.Count + " つを 3 点に、同期は " + h.Bits + " ビット符号なし");
            }
        }

        /// <summary>Base のうち def.SplitBaseLayers の層 (Any State から入る層) を、Gesture と同じやり方で部品ごとの差分に分ける。</summary>
        static void SplitBaseLayers(Ctx ctx, VRCAvatarDescriptor desc, bool rebuild, StringBuilder log)
        {
            var def = ctx.Def;
            if (def.SplitBaseLayers == null || def.SplitBaseLayers.Length == 0) return;
            var orig = BaseController(desc);
            var bc = string.IsNullOrEmpty(ctx.BaseBasePath) ? null : AssetDatabase.LoadAssetAtPath<AnimatorController>(ctx.BaseBasePath);
            if (orig == null || bc == null) { log.AppendLine("・Base の写しが無いので、Base の層は分けない"); return; }
            var splits = MARebuildSplit.AnalyzeAnyLayers(orig, ctx.Plan.Owners, log).Where(s => def.SplitBaseLayers.Contains(s.LayerName)).ToList();
            foreach (var n in def.SplitBaseLayers.Where(n => splits.All(s => s.LayerName != n))) log.AppendLine("・Base の層 " + n + " は分けられない");
            var fresh = splits.Where(s => bc.layers[s.LayerIndex].stateMachine.anyStateTransitions.Length ==
                                          orig.layers[s.LayerIndex].stateMachine.anyStateTransitions.Length).ToList();
            if (fresh.Count > 0)
            {
                MARebuildSplit.NameTransitions(bc);
                MARebuildSplit.StripAnyLayers(bc, fresh);
                DropUnusedSubAssets(bc);
                EditorUtility.SetDirty(bc);
                AssetDatabase.SaveAssets();
            }
            var src = AssetDatabase.GetAssetPath(orig);
            var dir = Path.GetDirectoryName(ctx.BaseBasePath).Replace('\\', '/');
            foreach (var s in splits)
            foreach (var unit in s.UnitAny.Keys)
            {
                if (!ctx.Plan.Units.ContainsKey(unit)) { log.AppendLine("・Base の部品 " + unit + " がありません"); continue; }
                var guid = MARebuildGuid.Make(def.Key, "unit/" + unit + "/base/" + s.LayerIndex);
                var have = MARebuildGuid.PathOf(guid);
                if (have == null || rebuild)
                {
                    if (have != null) MARebuildGuid.RemoveForRewrite(have);
                    var path = dir + "/" + SafeFileName(SafeName(unit) + " (Base " + s.LayerName + ")") + ".controller";
                    MARebuildGuid.CopyControllerWithGuid(src, path, guid);
                    var n = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                    MARebuildSplit.NameTransitions(n);
                    MARebuildSplit.BuildAnyPatch(n, s, unit, log);
                    DropUnusedSubAssets(n);
                    n.name = Path.GetFileNameWithoutExtension(path);
                    EditorUtility.SetDirty(n);
                    AssetDatabase.SaveAssets();
                    have = path;
                }
                ctx.AddPatch(unit, new PatchInfo
                {
                    Type = VRCAvatarDescriptor.AnimLayerType.Base, Layer = s.LayerName,
                    Controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(have),
                });
                log.AppendLine("Base: " + s.LayerName + " の " + unit + " 分 (遷移 " + s.UnitAny[unit].Count + ") → " + have);
            }
        }

        /// <summary>def.MotionTrees の木から、メニューに項目のある番号のモーションを抜いて ctx.Motions へ。</summary>
        static void SplitBaseMotions(Ctx ctx, bool rebuild, StringBuilder log)
        {
            if (!rebuild || ctx.Def.MotionTrees.Length == 0) return;
            var bc = string.IsNullOrEmpty(ctx.BaseBasePath) ? null : AssetDatabase.LoadAssetAtPath<AnimatorController>(ctx.BaseBasePath);
            if (bc == null) { log.AppendLine("・Base の写しが無いので、モーションは項目へ分けない"); return; }
            var values = new Dictionary<string, HashSet<float>>();
            foreach (var u in ctx.Plan.AllUnits.Where(u => u.Menu != null))
            foreach (var c in u.Menu.controls.Where(c => !string.IsNullOrEmpty(c.parameter?.name) && c.type != VRCExpressionsMenu.Control.ControlType.SubMenu))
            {
                if (!values.TryGetValue(c.parameter.name, out var set)) values[c.parameter.name] = set = new HashSet<float>();
                set.Add(Scaled(ctx.Remaps, c.parameter.name, c.value));
            }
            foreach (var mt in ctx.Def.MotionTrees)
            {
                var layer = bc.layers.FirstOrDefault(l => l.name == mt.Layer);
                values.TryGetValue(mt.Param, out var have);
                if (layer == null || have == null) { log.AppendLine("・モーションの木 " + mt.Layer + " / " + mt.Param + " の層かメニューの項目がありません"); continue; }
                if (!ctx.Motions.TryGetValue(mt.Param, out var list)) ctx.Motions[mt.Param] = list = new List<MARebuildMotion.Entry>();
                foreach (var name in mt.States)
                {
                    var st = MARebuildSplit.States(layer.stateMachine).Select(x => x.state).FirstOrDefault(s => s.name == name);
                    if (!(st != null && st.motion is BlendTree bt && bt.blendType == BlendTreeType.Simple1D)) { log.AppendLine("・" + mt.Layer + "/" + name + " の木がありません"); continue; }
                    if (AssetDatabase.GetAssetPath(bt) != ctx.BaseBasePath) { log.AppendLine("・" + mt.Layer + "/" + name + " の木が Base の写しの外にあるので分けない"); continue; }
                    var keep = new List<ChildMotion>();
                    var rest = new List<string>();
                    var n = 0;
                    foreach (var ch in bt.children)
                    {
                        var zero = Mathf.Abs(ch.threshold) < 1e-4f;
                        if (zero || ch.motion == null || !have.Any(v => Mathf.Abs(v - ch.threshold) < 1e-4f))
                        {
                            keep.Add(ch);
                            if (!zero) rest.Add(ch.threshold.ToString("0.####") + " " + (ch.motion != null ? ch.motion.name : "(空)"));
                            continue;
                        }
                        if (AssetDatabase.GetAssetPath(ch.motion) == ctx.BaseBasePath) log.AppendLine("・" + name + " の " + ch.motion.name + " は Base の写しの中にある");
                        list.Add(new MARebuildMotion.Entry
                        {
                            layerType = VRCAvatarDescriptor.AnimLayerType.Base, layerName = mt.Layer, mask = layer.avatarMask,
                            state = name, threshold = ch.threshold, motion = ch.motion, timeScale = ch.timeScale, cycleOffset = ch.cycleOffset,
                            childMirror = ch.mirror, stateMirror = st.mirror,
                        });
                        n++;
                    }
                    bt.useAutomaticThresholds = false;
                    bt.children = keep.ToArray();
                    EditorUtility.SetDirty(bt);
                    log.AppendLine("Base: " + mt.Layer + "/" + name + " の番号ごとのモーション " + n + " 個を項目へ (土台に残す " + keep.Count + (rest.Count > 0 ? "、項目の無い番号: " + string.Join(", ", rest) : "") + ")");
                }
            }
            EditorUtility.SetDirty(bc);
            AssetDatabase.SaveAssets();
        }

        /// <summary>メニューの項目に、その番号のモーションを付ける。</summary>
        static void AttachMotion(Ctx ctx, GameObject g, VRCExpressionsMenu.Control c)
        {
            if (string.IsNullOrEmpty(c.parameter?.name) || c.type == VRCExpressionsMenu.Control.ControlType.SubMenu || !ctx.Motions.TryGetValue(c.parameter.name, out var list)) return;
            var v = Scaled(ctx.Remaps, c.parameter.name, c.value);
            var mine = list.Where(x => Mathf.Abs(x.threshold - v) < 1e-4f).ToList();
            if (mine.Count > 0) g.AddComponent<MARebuildMotion>().entries = mine;
        }

        /// <summary>部品の差分のうち、def.ItemStateParams の番号ちょうどで入るステート (エモート・手の形) のモーションを抜いて ctx.Motions へ。</summary>
        static void SplitItemStates(Ctx ctx, bool rebuild, StringBuilder log)
        {
            if (!rebuild || ctx.Def.ItemStateParams.Length == 0) return;
            var gesture = string.IsNullOrEmpty(ctx.BaseGesturePath) ? null : AssetDatabase.LoadAssetAtPath<AnimatorController>(ctx.BaseGesturePath);
            foreach (var kv in ctx.Patches)
            {
                if (!ctx.Plan.Units.TryGetValue(kv.Key, out var u)) continue;
                var controls = (u.Items ?? (IEnumerable<VRCExpressionsMenu.Control>)u.Menu?.controls ?? new VRCExpressionsMenu.Control[0])
                    .Where(c => c.type != VRCExpressionsMenu.Control.ControlType.SubMenu && ctx.Def.ItemStateParams.Contains(c.parameter?.name)).ToList();
                if (controls.Count == 0) continue;
                foreach (var pi in kv.Value)
                {
                    if (pi.WholeLayers || pi.Controller == null || pi.Controller.layers.Length == 0) continue;
                    var layer = pi.Controller.layers[0];
                    var states = MARebuildSplit.States(layer.stateMachine).ToList();
                    var into = new Dictionary<AnimatorState, HashSet<(string, float)?>>();
                    void Note(AnimatorStateTransition t)
                    {
                        if (t.destinationState == null) return;
                        if (!into.TryGetValue(t.destinationState, out var set)) into[t.destinationState] = set = new HashSet<(string, float)?>();
                        var eq = t.conditions.Where(c => c.mode == AnimatorConditionMode.Equals && ctx.Def.ItemStateParams.Contains(c.parameter)).ToList();
                        set.Add(eq.Count == 1 ? (eq[0].parameter, eq[0].threshold) : ((string, float)?)null);
                    }
                    void Any(AnimatorStateMachine sm)
                    {
                        foreach (var t in sm.anyStateTransitions) Note(t);
                        foreach (var c in sm.stateMachines) Any(c.stateMachine);
                    }
                    Any(layer.stateMachine);
                    foreach (var x in states) foreach (var t in x.state.transitions) Note(t);
                    var mask = layer.avatarMask;
                    if (mask == null && pi.Type == VRCAvatarDescriptor.AnimLayerType.Gesture && gesture != null)
                    {
                        mask = gesture.layers.Where(l => l.name == (string.IsNullOrEmpty(pi.Layer) ? layer.name : pi.Layer)).Select(l => l.avatarMask).FirstOrDefault();
                        if (mask == null) mask = gesture.layers[0].avatarMask;
                    }
                    foreach (var c in controls)
                    {
                        var hits = states.Where(x => x.state.motion != null && into.TryGetValue(x.state, out var set) && set.Count == 1
                            && set.First() is (string, float) k && k.Item1 == c.parameter.name && Mathf.Abs(k.Item2 - c.value) < 1e-4f).ToList();
                        if (hits.Count != 1)
                        {
                            log.AppendLine("・" + kv.Key + " の " + c.name + " (" + c.parameter.name + "=" + c.value + ") のステートが " + pi.Type + " に " + hits.Count + " 個なので分けない");
                            continue;
                        }
                        var st = hits[0].state;
                        if (!ctx.Motions.TryGetValue(c.parameter.name, out var list)) ctx.Motions[c.parameter.name] = list = new List<MARebuildMotion.Entry>();
                        var key = StateKey(layer.stateMachine, st, "");
                        list.Add(new MARebuildMotion.Entry
                        {
                            layerType = pi.Type, layerName = string.IsNullOrEmpty(pi.Layer) ? layer.name : pi.Layer, mask = mask, state = key, wholeState = true,
                            threshold = c.value, motion = st.motion, stateMirror = st.mirror,
                        });
                        st.motion = null;
                        EditorUtility.SetDirty(st);
                        pi.ItemStates.Add(key);
                    }
                    if (pi.ItemStates.Count > 0) log.AppendLine("項目ごとのモーション: " + kv.Key + " の " + pi.Type + " " + pi.ItemStates.Count + " 個");
                    EditorUtility.SetDirty(pi.Controller);
                }
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>ステートの場所「サブ/名前」(MARebuildPatchPlugin の突き合わせと同じ書き方)。</summary>
        static string StateKey(AnimatorStateMachine sm, AnimatorState st, string prefix)
        {
            if (sm.states.Any(c => c.state == st)) return prefix + st.name;
            foreach (var c in sm.stateMachines)
            {
                var k = StateKey(c.stateMachine, st, prefix + c.stateMachine.name + "/");
                if (k != null) return k;
            }
            return null;
        }

        /// <summary>Base のうち def.BaseLayerUnits の層を丸ごと部品へ移す。</summary>
        static void MoveBaseLayers(Ctx ctx, bool rebuild, StringBuilder log)
        {
            var def = ctx.Def;
            if (def.BaseLayerUnits.Count == 0) return;
            var bc = string.IsNullOrEmpty(ctx.BaseBasePath) ? null : AssetDatabase.LoadAssetAtPath<AnimatorController>(ctx.BaseBasePath);
            if (bc == null) { log.AppendLine("・Base の写しが無いので、Base の層は部品へ移さない"); return; }
            var dir = Path.GetDirectoryName(ctx.BaseBasePath).Replace('\\', '/');
            foreach (var kv in def.BaseLayerUnits)
            {
                var unit = kv.Key;
                if (!ctx.Plan.Units.ContainsKey(unit)) { log.AppendLine("・Base の部品 " + unit + " がありません"); continue; }
                foreach (var n in kv.Value.Where(n => bc.layers.All(l => l.name != n))) log.AppendLine("・Base に層 " + n + " がありません");
                var mine = bc.layers.Where(l => kv.Value.Contains(l.name)).ToList();
                var full = mine.Count > 0 && mine.All(l => MARebuildSplit.States(l.stateMachine).Any(x => x.state.name != MARebuildLayerSockets.Placeholder));
                var guid = MARebuildGuid.Make(def.Key, "unit/" + unit + "/baseLayers");
                var have = MARebuildGuid.PathOf(guid);
                if (have == null || rebuild)
                {
                    if (!full) { log.AppendLine("・Base の写しに " + unit + " の層の中身が無いので作れない (作り直しが要る)"); continue; }
                    if (have != null) MARebuildGuid.RemoveForRewrite(have);
                    have = dir + "/" + SafeFileName(SafeName(unit) + " (Base)") + ".controller";
                    MARebuildGuid.CopyControllerWithGuid(ctx.BaseBasePath, have, guid);
                    var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(have);
                    c.layers = c.layers.Where(l => kv.Value.Contains(l.name)).ToArray();
                    DropUnusedSubAssets(c);
                    c.name = Path.GetFileNameWithoutExtension(have);
                    EditorUtility.SetDirty(c);
                    AssetDatabase.SaveAssets();
                }
                if (full)
                {
                    foreach (var l in mine) EmptyStateMachine(l.stateMachine);
                    DropUnusedSubAssets(bc);
                    EditorUtility.SetDirty(bc);
                    AssetDatabase.SaveAssets();
                }
                ctx.AddPatch(unit, new PatchInfo
                {
                    Type = VRCAvatarDescriptor.AnimLayerType.Base, Layer = "", WholeLayers = true,
                    Controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(have),
                });
                log.AppendLine("Base: 層 " + string.Join(", ", mine.Select(l => l.name)) + " を丸ごと " + unit + " へ → " + have);
            }
        }

        const string RemoverToolGuid = "7c1e5a90d3b84f26a1f0c4e82b6d9357";

        /// <summary>削除ツールのプレハブをアバター直下の、土台の部品 (レイヤー) のすぐ上に置く。土台が直下に無ければ一番上。</summary>
        internal static void PlaceRemoverTool(MARebuildAvatarDef def, GameObject root, StringBuilder log)
        {
            var tool = root.GetComponentInChildren<MARebuildRemoverTool>(true);
            var go = tool != null ? tool.gameObject : null;
            if (go == null)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(RemoverToolGuid));
                if (asset == null) { log.AppendLine("・「部品を選んで外す」のプレハブが無い"); return; }
                go = (GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform);
                log.AppendLine("削除ツールを置いた: " + go.name);
            }
            if (go.transform.parent != root.transform) return;
            var shared = root.transform.Find(def.SharedPartName);
            if (shared == null) { go.transform.SetSiblingIndex(0); return; }
            var at = shared.GetSiblingIndex();
            go.transform.SetSiblingIndex(go.transform.GetSiblingIndex() < at ? at - 1 : at);
        }

        internal static void SetLayerOrder(MARebuildAvatarDef def, GameObject root, StringBuilder log)
        {
            foreach (var old in root.GetComponents<MARebuildLayerOrder>()) Object.DestroyImmediate(old);
            var fx = AssetDatabase.LoadAssetAtPath<AnimatorController>(MARebuildGuid.PathOf(def.FxGuid));
            var order = AddHidden<MARebuildLayerOrder>(root);
            order.layerNames = fx.layers.Select(l => l.name).ToList();
            order.parts = root.GetComponentsInChildren<ModularAvatarMergeAnimator>(true)
                .Where(m => m.layerType == VRCAvatarDescriptor.AnimLayerType.FX && m.animator is AnimatorController c &&
                    c.layers.Any(l => order.layerNames.Contains(l.name)))
                .Cast<Component>().ToList();
            log.AppendLine("FX の層の順番: " + order.layerNames.Count + " 層、部品 " + order.parts.Count + " 個");
        }

        /// <summary>def.BaseConditionFixes のとおりに、オンとオフが逆の条件を直す。</summary>
        internal static void FixBaseConditions(MARebuildAvatarDef def, AnimatorController c, StringBuilder log)
        {
            foreach (var f in def.BaseConditionFixes)
            {
                var n = 0;
                var mode = f.When ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot;
                foreach (var t in c.layers.Where(l => l.name == f.Layer && l.stateMachine != null).SelectMany(l => l.stateMachine.states)
                             .Where(s => s.state.name == f.From).SelectMany(s => s.state.transitions)
                             .Where(t => t.destinationState != null && t.destinationState.name == f.To))
                {
                    var cs = t.conditions;
                    var hit = false;
                    for (var i = 0; i < cs.Length; i++)
                    {
                        if (cs[i].parameter != f.Parameter || cs[i].mode == mode ||
                            (cs[i].mode != AnimatorConditionMode.If && cs[i].mode != AnimatorConditionMode.IfNot)) continue;
                        cs[i].mode = mode;
                        hit = true;
                        n++;
                    }
                    if (!hit) continue;
                    t.conditions = cs;
                    EditorUtility.SetDirty(t);
                }
                log.AppendLine("Base の条件の直し " + f.Layer + "/" + f.From + " → " + f.To + " (" + f.Parameter + " が" + (f.When ? "オン" : "オフ") + "のとき): " +
                               (n > 0 ? n + " か所" : "直す所なし"));
            }
        }

        /// <summary>コントローラーのパラメーターの名前を変える (宣言と遷移の条件)。</summary>
        static int RenameConditionParameter(AnimatorController c, string from, string to)
        {
            var ps = c.parameters;
            if (ps.Any(p => p.name == to)) ps = ps.Where(p => p.name != from).ToArray();
            else foreach (var p in ps) if (p.name == from) p.name = to;
            c.parameters = ps;
            var n = 0;
            foreach (var t in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(c)).OfType<AnimatorTransitionBase>())
            {
                var cs = t.conditions;
                var hit = false;
                for (var i = 0; i < cs.Length; i++)
                    if (cs[i].parameter == from) { cs[i].parameter = to; n++; hit = true; }
                if (!hit) continue;
                t.conditions = cs;
                EditorUtility.SetDirty(t);
            }
            EditorUtility.SetDirty(c);
            return n;
        }

        /// <summary>def.DropDeadStateLayers の層から、def.AlwaysOffParameters がオンのときだけの遷移と、どこからも行けないステートを消す。</summary>
        static void DropDeadStates(MARebuildAvatarDef def, string fxDir, StringBuilder log)
        {
            if (def.DropDeadStateLayers.Length == 0) return;
            var off = new HashSet<string>(def.AlwaysOffParameters);
            foreach (var path in AssetDatabase.FindAssets("t:AnimatorController", new[] { fxDir }).Select(AssetDatabase.GUIDToAssetPath).Distinct())
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                if (c == null) continue;
                var changed = false;
                foreach (var layer in c.layers.Where(l => def.DropDeadStateLayers.Contains(l.name)))
                {
                    var sm = layer.stateMachine;
                    if (sm == null) continue;
                    var sms = new List<AnimatorStateMachine> { sm };
                    for (var i = 0; i < sms.Count; i++) sms.AddRange(sms[i].stateMachines.Select(x => x.stateMachine));
                    var states = sms.SelectMany(x => x.states).Select(x => x.state).ToList();
                    int cut = 0;
                    bool Keep(AnimatorStateTransition t, AnimatorState from)
                    {
                        if (t.conditions.All(x => !off.Contains(x.parameter))) return true;
                        if (t.conditions.Any(x => off.Contains(x.parameter) && x.mode == AnimatorConditionMode.If)) { cut++; return false; }
                        var rest = t.conditions.Where(x => !off.Contains(x.parameter)).ToArray();
                        if (rest.Length == 0 && !t.hasExitTime)
                        {
                            var to = t.destinationState;
                            if (from != null && to != null && to.motion == from.motion && to.behaviours.Length == 0) { cut++; return false; }
                            log.AppendLine("・" + layer.name + " の " + (from != null ? from.name : "Any") + " → " + (to != null ? to.name : "?") + " は条件が無くなるので残した");
                            return true;
                        }
                        t.conditions = rest;
                        EditorUtility.SetDirty(t);
                        cut++;
                        return true;
                    }
                    foreach (var s in states)
                    {
                        var ts = s.transitions.Where(t => Keep(t, s)).ToArray();
                        if (ts.Length != s.transitions.Length) { s.transitions = ts; EditorUtility.SetDirty(s); }
                    }
                    foreach (var x in sms)
                    {
                        var any = x.anyStateTransitions.Where(t => Keep(t, null)).ToArray();
                        if (any.Length != x.anyStateTransitions.Length) x.anyStateTransitions = any;
                    }
                    var seen = new HashSet<Object>();
                    var queue = new Queue<Object>();
                    void Go(Object s) { if (s != null && seen.Add(s)) queue.Enqueue(s); }
                    void Follow(AnimatorTransitionBase t) { Go(t.destinationState); Go(t.destinationStateMachine); }
                    Go(sm);
                    foreach (var x in sms) foreach (var t in x.anyStateTransitions) Follow(t);
                    while (queue.Count > 0)
                    {
                        var x = queue.Dequeue();
                        if (x is AnimatorState st) foreach (var t in st.transitions) Follow(t);
                        if (!(x is AnimatorStateMachine m)) continue;
                        Go(m.defaultState);
                        foreach (var t in m.entryTransitions) Follow(t);
                        foreach (var ch in m.stateMachines) foreach (var t in m.GetStateMachineTransitions(ch.stateMachine)) Follow(t);
                    }
                    var dead = states.Where(s => !seen.Contains(s)).ToList();
                    foreach (var x in sms)
                        if (x.states.Any(y => dead.Contains(y.state))) { x.states = x.states.Where(y => !dead.Contains(y.state)).ToArray(); EditorUtility.SetDirty(x); }
                    if (cut + dead.Count == 0) continue;
                    EditorUtility.SetDirty(sm);
                    changed = true;
                    log.AppendLine("行けないステート: " + layer.name + " から " + string.Join(", ", dead.Select(s => s.name)) + " (直した遷移 " + cut + ") → " + path);
                }
                if (!changed) continue;
                DropUnusedSubAssets(c);
                EditorUtility.SetDirty(c);
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>生成したコントローラーから def.DropParameters の書き込みと宣言を消す。</summary>
        static void DropParameters(MARebuildAvatarDef def, string rootDir, StringBuilder log)
        {
            if (def.DropParameters.Length == 0) return;
            var drop = new HashSet<string>(def.DropParameters);
            int files = 0, decls = 0, rows = 0;
            foreach (var path in AssetDatabase.FindAssets("t:AnimatorController", new[] { rootDir }).Select(AssetDatabase.GUIDToAssetPath).Distinct())
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                if (c == null || c.parameters.All(p => !drop.Contains(p.name))) continue;
                DropUnusedSubAssets(c);
                var subs = AssetDatabase.LoadAllAssetsAtPath(path).Where(o => o != null && o != c).ToList();
                foreach (var drv in subs.OfType<VRCAvatarParameterDriver>())
                {
                    var n = drv.parameters.RemoveAll(p => drop.Contains(p.name));
                    if (n == 0) continue;
                    rows += n;
                    EditorUtility.SetDirty(drv);
                }
                var read = new HashSet<string>();
                foreach (var o in subs)
                {
                    var it = new SerializedObject(o).GetIterator();
                    while (it.Next(true))
                        if (it.propertyType == SerializedPropertyType.String && it.name != "m_Name" && drop.Contains(it.stringValue)) read.Add(it.stringValue);
                }
                foreach (var n in read) log.AppendLine("・" + path + " の " + n + " は読んでいる所があるので残した");
                var keep = c.parameters.Where(p => !drop.Contains(p.name) || read.Contains(p.name)).ToArray();
                decls += c.parameters.Length - keep.Length;
                c.parameters = keep;
                EditorUtility.SetDirty(c);
                files++;
            }
            AssetDatabase.SaveAssets();
            log.AppendLine("使わないパラメーター: コントローラー " + files + " 個から 宣言 " + decls + "・書き込み " + rows + " を消した");
        }

        static void EmptyStateMachine(AnimatorStateMachine sm)
        {
            sm.anyStateTransitions = new AnimatorStateTransition[0];
            sm.entryTransitions = new AnimatorTransition[0];
            sm.behaviours = new StateMachineBehaviour[0];
            sm.defaultState = null;
            sm.states = new ChildAnimatorState[0];
            sm.stateMachines = new ChildAnimatorStateMachine[0];
            sm.defaultState = sm.AddState(MARebuildLayerSockets.Placeholder);
            EditorUtility.SetDirty(sm);
        }

        /// <summary>生成したコントローラーの中の、どこからも使われなくなった物 (ステート・遷移・木) を消す。</summary>
        static void DropUnusedSubAssets(AnimatorController c)
        {
            var all = new HashSet<Object>(AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(c)).Where(o => o != null));
            var used = new HashSet<Object> { c };
            var queue = new Queue<Object>(used);
            while (queue.Count > 0)
            {
                var it = new SerializedObject(queue.Dequeue()).GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null
                        && all.Contains(it.objectReferenceValue) && used.Add(it.objectReferenceValue)) queue.Enqueue(it.objectReferenceValue);
            }
            foreach (var o in all) if (!used.Contains(o)) Object.DestroyImmediate(o, true);
        }

        /// <summary>Base を写して、値を付け替えるパラメーター の値・閾値を書き換える。</summary>
        static string EnsureBaseRemap(Ctx ctx, VRCAvatarDescriptor desc, string rootDir, bool rebuild, StringBuilder log)
        {
            if (ctx.Remaps.Count == 0) return null;
            var def = ctx.Def;
            var src = BaseController(desc);
            if (src == null) return null;
            var dir = MARebuildGuid.EnsureFolder(rootDir, "Base", MARebuildGuid.Make(def.Key, "folder/Base"));
            var guid = MARebuildGuid.Make(def.Key, "base");
            var have = MARebuildGuid.PathOf(guid);
            if (have != null && !rebuild) return have;
            if (have != null) MARebuildGuid.RemoveForRewrite(have);
            var dst = dir + "/" + def.BaseName + ".controller";
            MARebuildGuid.CopyControllerWithGuid(AssetDatabase.GetAssetPath(src), dst, guid);
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(dst);
            var s = ctx.Remaps;
            int conds = 0, drivers = 0, trees = 0, thresholds = 0, heights = 0;
            bool Uses(Motion m) => m is BlendTree bt && (s.ContainsKey(bt.blendParameter ?? "") || s.ContainsKey(bt.blendParameterY ?? "") ||
                                                         bt.children.Any(ch => s.ContainsKey(ch.directBlendParameter ?? "") || Uses(ch.motion)));
            var clones = new Dictionary<BlendTree, BlendTree>();
            BlendTree Remap(BlendTree bt)
            {
                if (clones.TryGetValue(bt, out var done)) return done;
                var mine = AssetDatabase.GetAssetPath(bt) == dst;
                var n = mine ? bt : new BlendTree();
                if (!mine)
                {
                    EditorUtility.CopySerialized(bt, n);
                    n.name = bt.name;
                    n.hideFlags = HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(n, c);
                }
                clones[bt] = n;
                trees++;
                var ch = n.children;
                for (var i = 0; i < ch.Length; i++)
                    if (ch[i].motion is BlendTree cb && Uses(cb)) ch[i].motion = Remap(cb);
                if (n.blendType != BlendTreeType.Direct && s.TryGetValue(n.blendParameter ?? "", out var sx))
                {
                    if (sx.Height != null && n.blendType == BlendTreeType.Simple1D)
                    {
                        ch = HeightChildren(ch, sx, c);
                        n.useAutomaticThresholds = false;
                        heights++;
                    }
                    else if (sx.Map == null)
                        for (var i = 0; i < ch.Length; i++)
                        {
                            if (n.blendType == BlendTreeType.Simple1D) ch[i].threshold *= sx.Scale;
                            else ch[i].position = new Vector2(ch[i].position.x * sx.Scale, ch[i].position.y);
                            thresholds++;
                        }
                    else log.AppendLine("・Base の木 " + n.name + " は " + n.blendParameter + " を 1 次元以外で読むので、高さの範囲を当てない");
                }
                if (n.blendType != BlendTreeType.Simple1D && n.blendType != BlendTreeType.Direct && s.TryGetValue(n.blendParameterY ?? "", out var sy))
                {
                    if (sy.Map == null)
                        for (var i = 0; i < ch.Length; i++)
                        {
                            ch[i].position = new Vector2(ch[i].position.x, ch[i].position.y * sy.Scale);
                            thresholds++;
                        }
                    else log.AppendLine("・Base の木 " + n.name + " は " + n.blendParameterY + " を縦の軸で読むので、高さの範囲を当てない");
                }
                n.children = ch;
                return n;
            }
            AnimatorCondition[] Conds(AnimatorCondition[] cs)
            {
                var changed = false;
                var r = cs.Select(x =>
                {
                    if (!s.TryGetValue(x.parameter, out var k) || x.mode == AnimatorConditionMode.If || x.mode == AnimatorConditionMode.IfNot) return x;
                    changed = true;
                    conds++;
                    return new AnimatorCondition { mode = x.mode, parameter = x.parameter, threshold = k.Condition(x.mode, x.threshold) };
                }).ToArray();
                return changed ? r : cs;
            }
            void Drivers(IEnumerable<StateMachineBehaviour> behs)
            {
                foreach (var drv in behs.OfType<VRCAvatarParameterDriver>())
                {
                    var any = false;
                    foreach (var e in drv.parameters)
                    {
                        if (string.IsNullOrEmpty(e.name)) continue;
                        var hasN = s.TryGetValue(e.name, out var k);
                        var t = e.type.ToString();
                        if (t == "Copy")
                        {
                            var hasS = s.TryGetValue(e.source ?? "", out var ks);
                            if (hasN != hasS || (hasN && !k.SameAs(ks)))
                                log.AppendLine("・Base の Driver の Copy " + e.source + " → " + e.name + " は片方だけ値を付け替えている");
                            continue;
                        }
                        if (!hasN) continue;
                        if (t == "Set") e.value = k.Apply(e.value);
                        else if (t == "Add")
                        {
                            if (k.Map == null) e.value *= k.Scale;
                            else log.AppendLine("・Base の Driver の Add " + e.name + " は高さの範囲の付け替えに合わせられない (そのまま)");
                        }
                        else if (t == "Random")
                        {
                            e.valueMin = k.Apply(e.valueMin);
                            e.valueMax = k.Apply(e.valueMax);
                        }
                        any = true;
                        drivers++;
                    }
                    if (any) EditorUtility.SetDirty(drv);
                }
            }
            foreach (var layer in c.layers)
            {
                var sms = new List<AnimatorStateMachine> { layer.stateMachine };
                while (sms.Count > 0)
                {
                    var sm = sms[0];
                    sms.RemoveAt(0);
                    if (sm == null) continue;
                    foreach (var t in sm.anyStateTransitions) t.conditions = Conds(t.conditions);
                    foreach (var t in sm.entryTransitions) t.conditions = Conds(t.conditions);
                    Drivers(sm.behaviours);
                    foreach (var cs in sm.states)
                    {
                        var st = cs.state;
                        foreach (var t in st.transitions) t.conditions = Conds(t.conditions);
                        Drivers(st.behaviours);
                        if (st.motion is BlendTree bt && Uses(bt)) st.motion = Remap(bt);
                    }
                    foreach (var csm in sm.stateMachines)
                    {
                        foreach (var t in sm.GetStateMachineTransitions(csm.stateMachine)) t.conditions = Conds(t.conditions);
                        sms.Add(csm.stateMachine);
                    }
                }
            }
            FixBaseConditions(def, c, log);
            c.name = def.BaseName;
            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssets();
            log.AppendLine("Base: " + dst + " (値を付け替えた: 遷移の条件 " + conds + "・Driver " + drivers + "・ブレンドツリー " + trees + " (閾値 " + thresholds +
                           "、高さの範囲で作り替え " + heights + "))");
            return dst;
        }

        /// <summary>高さの範囲の木の子 を 3 点にする。</summary>
        static ChildMotion[] HeightChildren(ChildMotion[] ch, ValueRemap rx, AnimatorController owner)
        {
            var lo = ch[0];
            var hi = ch[1];
            var a = (AnimationClip)lo.motion;
            var b = (AnimationClip)hi.motion;
            var d = rx.HeightDefault;
            var up = rx.Height.Value.Up;
            var mid = new AnimationClip { name = b.name + " (既定の形)" };
            var top = new AnimationClip { name = b.name + " (上 ×" + up + ")" };
            foreach (var clip in new[] { mid, top })
            {
                AnimationUtility.SetAnimationClipSettings(clip, AnimationUtility.GetAnimationClipSettings(b));
                clip.hideFlags = HideFlags.HideInHierarchy;
            }
            foreach (var bind in AnimationUtility.GetCurveBindings(a))
            {
                var va = ConstantValue(a, bind);
                var vb = ConstantValue(b, bind);
                var m = va + (vb - va) * d;
                AnimationUtility.SetEditorCurve(mid, bind, new AnimationCurve(new Keyframe(0f, m)));
                AnimationUtility.SetEditorCurve(top, bind, new AnimationCurve(new Keyframe(0f, m + up * (vb - m))));
            }
            AssetDatabase.AddObjectToAsset(mid, owner);
            AssetDatabase.AddObjectToAsset(top, owner);
            ChildMotion Child(ChildMotion like, Motion motion, float threshold) => new ChildMotion
            {
                motion = motion,
                threshold = threshold,
                timeScale = like.timeScale,
                cycleOffset = like.cycleOffset,
                mirror = like.mirror,
                position = like.position,
                directBlendParameter = like.directBlendParameter,
            };
            return new[] { Child(lo, a, 0f), Child(hi, mid, rx.HeightMid), Child(hi, top, 1f) };
        }

        /// <summary>Variant を、元のプレハブと同じフォルダに ひな形の名前のまま置き、今のパスを返す。</summary>
        internal static string EnsureVariantPlace(MARebuildAvatarDef def, StringBuilder log)
        {
            var path = MARebuildGuid.PathOf(def.TemplateVariantGuid);
            var prefabPath = MARebuildGuid.PathOf(def.PrefabGuid);
            if (path == null || prefabPath == null) return path;
            var want = Path.GetDirectoryName(prefabPath).Replace('\\', '/') + "/" + Path.GetFileName(path);
            if (path == want) return path;
            var err = AssetDatabase.MoveAsset(path, want);
            if (!string.IsNullOrEmpty(err))
            {
                log?.AppendLine("・Variant を " + want + " にできなかった (今の " + path + " のまま): " + err);
                return path;
            }
            var now = MARebuildGuid.PathOf(def.TemplateVariantGuid);
            log?.AppendLine("Variant: " + path + " → " + now);
            return now;
        }

        /// <summary>「メニューの並び」の 1 つ。</summary>
        internal sealed class MenuNode
        {
            public string Name;
            public string Key;
            public VRCExpressionsMenu.Control Shell;
            /// <summary>殻の項目の値 (姿勢の刻みを合わせ直したパラメーターなら掛け直した値)。</summary>
            public float ShellValue;
            public readonly List<MenuNode> Children = new List<MenuNode>();
        }

        /// <summary>中に部品のプレハブを含むサブメニューか。</summary>
        static bool NeedsShell(Ctx ctx, MARebuildUnit u) =>
            u.Items == null && u.Control != null && u.Children.Any(c => ctx.UnitPrefabs.ContainsKey(c.Path) || NeedsShell(ctx, c));

        static MenuNode MenuNodeFor(Ctx ctx, MARebuildUnit u)
        {
            if (!NeedsShell(ctx, u)) return new MenuNode { Name = u.Name, Key = u.Path };
            var n = new MenuNode { Name = u.Control.name, Key = u.Path, Shell = u.Control, ShellValue = Scaled(ctx.Remaps, u.Control.parameter?.name, u.Control.value) };
            var placed = new HashSet<MARebuildUnit>();
            foreach (var c in u.Menu.controls)
            {
                var child = u.Children.FirstOrDefault(x => x.Control == c || (x.Items != null && x.Items.Contains(c)));
                if (child != null)
                {
                    if (placed.Add(child)) n.Children.Add(MenuNodeFor(ctx, child));
                    continue;
                }
                n.Children.Add(new MenuNode { Name = c.name, Key = LooseKey(u, c) });
            }
            return n;
        }

        /// <summary>殻のサブメニューにじかにある項目 (部品でない) の鍵。</summary>
        static string LooseKey(MARebuildUnit u, VRCExpressionsMenu.Control c)
        {
            var same = u.Menu.controls.Where(x => x.name == c.name).ToList();
            var key = u.Path + "/" + c.name;
            return same.Count > 1 ? key + "#" + same.IndexOf(c) : key;
        }

        /// <summary>作成用の目印 (元の場所・物の置き場・鍵・アンカーの目印) を Inspector に出さずに付ける。</summary>
        internal static T AddHidden<T>(GameObject go) where T : Component
        {
            var c = go.AddComponent<T>();
            c.hideFlags |= HideFlags.HideInInspector;
            return c;
        }

        /// <summary>鍵を付ける (install ならインストーラーも)。</summary>
        static void MarkSource(GameObject go, string key, bool install)
        {
            var s = go.GetComponent<MARebuildMenuSource>();
            if (s == null) s = AddHidden<MARebuildMenuSource>(go);
            s.key = key;
            if (install && go.GetComponent<ModularAvatarMenuInstaller>() == null) go.AddComponent<ModularAvatarMenuInstaller>();
        }

        static T Recreate<T>(string guid, bool rebuild) where T : Object
        {
            var existing = MARebuildGuid.PathOf(guid);
            if (existing == null) return null;
            if (!rebuild) return AssetDatabase.LoadAssetAtPath<T>(existing);
            MARebuildGuid.RemoveForRewrite(existing);
            return null;
        }

        static VRCExpressionParameters EnsureParameters(MARebuildAvatarDef def, VRCAvatarDescriptor desc, MARebuildPlan plan,
            Dictionary<string, MARebuildBits.Choice> bits, Dictionary<string, ValueRemap> scales, string dir, bool rebuild, StringBuilder log)
        {
            var guid = MARebuildGuid.Make(def.Key, "ep");
            var have = Recreate<VRCExpressionParameters>(guid, rebuild);
            if (have != null) return have;
            var copy = Object.Instantiate(desc.expressionParameters);
            copy.parameters = copy.parameters.Where(p => string.IsNullOrEmpty(p.name) || !plan.AllParamUnit.ContainsKey(p.name)).ToArray();
            foreach (var p in copy.parameters)
                if (p != null && !string.IsNullOrEmpty(p.name)) p.defaultValue = Scaled(scales, p.name, p.defaultValue);
#if REFRAME_MAR_VRCSDK_3_10_6_OR_NEWER
            foreach (var p in copy.parameters)
                if (p != null && !string.IsNullOrEmpty(p.name) && bits.TryGetValue(p.name, out var b))
                {
                    p.bitWidth = (byte)b.BitWidth;
                    p.flippedRepresentation = b.Flipped;
                }
#endif
            copy.name = desc.expressionParameters.name + " (MA)";
            var path = dir + "/" + copy.name + ".asset";
            MARebuildGuid.CreateWithGuid(copy, null, path, guid);
            log.AppendLine("parameters: " + path + " (部品の " + plan.AllParamUnit.Count + " 個を外した)");
            return AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
        }

        /// <summary>中身の無い ExpressionParameters。</summary>
        static VRCExpressionParameters EnsureEmptyParameters(MARebuildAvatarDef def, string dir, bool rebuild)
        {
            var guid = MARebuildGuid.Make(def.Key, "ep/empty");
            var have = Recreate<VRCExpressionParameters>(guid, rebuild);
            if (have != null) return have;
            var e = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            e.name = "Parameters (空)";
            e.parameters = new VRCExpressionParameters.Parameter[0];
            var path = dir + "/" + e.name + ".asset";
            MARebuildGuid.CreateWithGuid(e, null, path, guid);
            return AssetDatabase.LoadAssetAtPath<VRCExpressionParameters>(path);
        }

        static VRCExpressionsMenu EnsureRootMenu(MARebuildAvatarDef def, string dir, bool rebuild)
        {
            var guid = MARebuildGuid.Make(def.Key, "menu");
            var have = Recreate<VRCExpressionsMenu>(guid, rebuild);
            if (have != null) return have;
            var m = ScriptableObject.CreateInstance<VRCExpressionsMenu>();
            m.name = "Menu (MA)";
            m.controls = new List<VRCExpressionsMenu.Control>();
            var path = dir + "/" + m.name + ".asset";
            MARebuildGuid.CreateWithGuid(m, null, path, guid);
            return AssetDatabase.LoadAssetAtPath<VRCExpressionsMenu>(path);
        }

        /// <summary>Shape Changer / Blendshape Sync へ置き換えるシェイプキーのカーブを抜いたクリップの複製を作り (GUID 固定)、組み直した木の中の参照を付け替える。</summary>
        static Dictionary<AnimationClip, AnimationClip> BuildStrippedClips(MARebuildAvatarDef def, MARebuildPlan plan, GameObject prefab, string dir,
            bool rebuild, StringBuilder log)
        {
            var strip = new HashSet<string>();
            foreach (var r in def.ShapeRules) strip.Add(r.Mesh + "|blendShape." + r.Shape);
            foreach (var s in def.SyncRules)
            foreach (var t in s.Targets)
            foreach (var sh in s.Shapes)
                strip.Add(t + "|blendShape." + sh);
            var map = new Dictionary<AnimationClip, AnimationClip>();

            bool Shape(EditorCurveBinding b) => b.type == typeof(SkinnedMeshRenderer) && strip.Contains(b.path + "|" + b.propertyName);
            bool Dead(EditorCurveBinding b) => b.path != MARebuildAnim.EmptyPath &&
                (AnimationUtility.GetAnimatedObject(prefab, b) == null || def.DropObjects.Any(p => b.path == p || b.path.StartsWith(p + "/")));
            var clips = plan.MergedNodes.SelectMany(n => n.children).Select(c => c.motion)
                .Concat(plan.AllUnits.SelectMany(u => u.Branches)).Concat(plan.CommonBranches)
                .OfType<AnimationClip>().Distinct().ToList();
            int removed = 0, dead = 0, inPlace = 0;
            var made = new Dictionary<AnimationClip, string>();
            using (new MARebuildGuid.Batch())
            foreach (var clip in clips)
            {
                if (!EditorUtility.IsPersistent(clip))
                {
                    foreach (var b in AnimationUtility.GetCurveBindings(clip).Where(Shape))
                    {
                        AnimationUtility.SetEditorCurve(clip, b, null);
                        removed++;
                        inPlace++;
                    }
                    if (AnimationUtility.GetCurveBindings(clip).Length + AnimationUtility.GetObjectReferenceCurveBindings(clip).Length == 0)
                        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(MARebuildAnim.EmptyPath, typeof(GameObject), "m_IsActive"),
                            AnimationCurve.Constant(0f, 1f / 60f, 0f));
                    continue;
                }
                var hits = AnimationUtility.GetCurveBindings(clip).Where(b => Shape(b) || Dead(b)).ToArray();
                var refHits = AnimationUtility.GetObjectReferenceCurveBindings(clip).Where(Dead).ToArray();
                if (hits.Length + refHits.Length == 0) continue;
                var srcGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(clip));
                var guid = MARebuildGuid.Make(def.Key, "clip/" + srcGuid + "/" + clip.name);
                var have = Recreate<AnimationClip>(guid, rebuild);
                if (have == null)
                {
                    var copy = new AnimationClip();
                    EditorUtility.CopySerialized(clip, copy);
                    foreach (var b in hits) AnimationUtility.SetEditorCurve(copy, b, null);
                    foreach (var b in refHits) AnimationUtility.SetObjectReferenceCurve(copy, b, null);
                    if (AnimationUtility.GetCurveBindings(copy).Length + AnimationUtility.GetObjectReferenceCurveBindings(copy).Length == 0)
                        AnimationUtility.SetEditorCurve(copy, EditorCurveBinding.FloatCurve(MARebuildAnim.EmptyPath, typeof(GameObject), "m_IsActive"),
                            AnimationCurve.Constant(0f, 1f / 60f, 0f));
                    var path = dir + "/" + SafeFileName(clip.name) + ".anim";
                    if (File.Exists(path)) path = dir + "/" + SafeFileName(clip.name) + "_" + srcGuid.Substring(0, 8) + ".anim";
                    MARebuildGuid.CreateWithGuid(copy, null, path, guid);
                    made[clip] = path;
                }
                else map[clip] = have;
                removed += hits.Count(Shape);
                dead += hits.Count(b => !Shape(b)) + refHits.Length;
            }
            foreach (var kv in made) map[kv.Key] = AssetDatabase.LoadAssetAtPath<AnimationClip>(kv.Value);
            foreach (var n in plan.MergedNodes)
            {
                if (n == null) continue;
                var ch = n.children;
                var changed = false;
                for (var i = 0; i < ch.Length; i++)
                {
                    if (!(ch[i].motion is AnimationClip c) || !map.TryGetValue(c, out var to)) continue;
                    ch[i].motion = to;
                    changed = true;
                }
                if (changed) n.children = ch;
            }
            foreach (var u in plan.AllUnits)
                for (var i = 0; i < u.Branches.Count; i++)
                    if (u.Branches[i] is AnimationClip c && map.TryGetValue(c, out var to)) u.Branches[i] = to;
            for (var i = 0; i < plan.CommonBranches.Count; i++)
                if (plan.CommonBranches[i] is AnimationClip c && map.TryGetValue(c, out var to)) plan.CommonBranches[i] = to;
            log.AppendLine("clips: シェイプキーを MA へ移した分・どこにも届かない分を抜いた複製 " + map.Count + " 本 (シェイプキー " + removed +
                           " 本 (うち分けた枝の中 " + inPlace + ")・届かない " + dead + " 本)");
            return map;
        }

        /// <summary>Variant で、置き換えたシェイプキーの既定値・Shape Changer (各トグルのメニュー項目)・Blendshape Sync を付ける。</summary>
        static void ApplyShapes(MARebuildAvatarDef def, GameObject root, StringBuilder log)
        {
            Transform Find(string p) => FindOriginal(root, p);
            var items = root.GetComponentsInChildren<ModularAvatarMenuItem>(true)
                .Where(m => m.Control != null && m.Control.type == VRCExpressionsMenu.Control.ControlType.Toggle &&
                            m.Control.parameter != null && !string.IsNullOrEmpty(m.Control.parameter.name))
                .GroupBy(m => m.Control.parameter.name).ToDictionary(g => g.Key, g => g.First());
            var changers = 0;
            foreach (var r in def.ShapeRules)
            {
                var t = Find(r.Mesh);
                var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                var idx = smr != null && smr.sharedMesh != null ? smr.sharedMesh.GetBlendShapeIndex(r.Shape) : -1;
                if (idx < 0)
                {
                    log.AppendLine("・シェイプキー " + r.Mesh + " / " + r.Shape + " が見つからない");
                    continue;
                }
                smr.SetBlendShapeWeight(idx, r.Default);
                if (PrefabUtility.IsPartOfPrefabInstance(smr)) PrefabUtility.RecordPrefabInstancePropertyModifications(smr);
                foreach (var op in r.Ops)
                {
                    if (!items.TryGetValue(op.Param, out var mi))
                    {
                        log.AppendLine("・" + op.Param + " のメニュー項目が見つからない (" + r.Shape + ")");
                        continue;
                    }
                    var changer = mi.GetComponents<ModularAvatarShapeChanger>().FirstOrDefault(c => c.Inverted == op.Inverted);
                    if (changer == null)
                    {
                        changer = mi.gameObject.AddComponent<ModularAvatarShapeChanger>();
                        changer.Inverted = op.Inverted;
                    }
                    changer.Shapes.Add(new ChangedShape
                    {
                        Object = new AvatarObjectReference(t.gameObject),
                        ShapeName = r.Shape,
                        ChangeType = op.Delete ? ShapeChangeType.Delete : ShapeChangeType.Set,
                        Value = op.Value,
                    });
                    changers++;
                }
            }
            var syncs = 0;
            foreach (var s in def.SyncRules)
            {
                var src = Find(s.Source);
                if (src == null) continue;
                foreach (var tp in s.Targets)
                {
                    var t = Find(tp);
                    var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                    if (smr == null || smr.sharedMesh == null) continue;
                    var sync = t.GetComponent<ModularAvatarBlendshapeSync>();
                    if (sync == null) sync = t.gameObject.AddComponent<ModularAvatarBlendshapeSync>();
                    foreach (var sh in s.Shapes)
                    {
                        if (smr.sharedMesh.GetBlendShapeIndex(sh) < 0) continue;
                        sync.Bindings.Add(new BlendshapeBinding
                        {
                            ReferenceMesh = new AvatarObjectReference(src.gameObject), Blendshape = sh, LocalBlendshape = sh,
                        });
                        syncs++;
                    }
                }
            }
            log.AppendLine("シェイプキー: Shape Changer " + changers + " か所・Blendshape Sync " + syncs + " か所");
        }

        /// <summary>メッシュの一部の持ち主 (def.MeshParts) を、メッシュの <see cref="MARebuildMeshParts"/> に書く。</summary>
        static void ApplyMeshParts(MARebuildAvatarDef def, GameObject root, StringBuilder log)
        {
            var keys = new HashSet<string>(root.GetComponentsInChildren<MARebuildMenuSource>(true).Select(s => s.key));
            foreach (var g in def.MeshParts.GroupBy(r => r.Mesh))
            {
                var t = FindOriginal(root, g.Key);
                var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr == null || smr.sharedMesh == null)
                {
                    log.AppendLine("・部品ごとに消すメッシュ " + g.Key + " が見つからない");
                    continue;
                }
                var c = t.GetComponent<MARebuildMeshParts>();
                if (c == null) c = t.gameObject.AddComponent<MARebuildMeshParts>();
                c.parts.Clear();
                foreach (var r in g)
                {
                    var lost = r.Owners.Where(o => !keys.Contains(o)).ToList();
                    if (lost.Count > 0 || smr.sharedMesh.GetBlendShapeIndex(r.Shape) < 0)
                    {
                        log.AppendLine("・" + g.Key + " / " + r.Shape + " の持ち主かシェイプキーが見つからない: " + string.Join(", ", lost));
                        continue;
                    }
                    c.parts.Add(new MARebuildMeshParts.Part { shape = r.Shape, owners = r.Owners.ToList() });
                }
                log.AppendLine("部品ごとに消すメッシュ: " + g.Key + " " + c.parts.Count + " か所");
            }
        }

        static void FillBaseFx(MARebuildAvatarDef def, string fxPath, string baseFxPath, MARebuildPlan plan,
            Dictionary<AnimationClip, AnimationClip> clipMap, StringBuilder log)
        {
            MARebuildGuid.CopyController(fxPath, baseFxPath);
            AssetDatabase.ImportAsset(baseFxPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(baseFxPath);
            var moved = new HashSet<string>(plan.AllUnits.SelectMany(u => u.Layers));
            for (var i = c.layers.Length - 1; i >= 0; i--)
                if (moved.Contains(c.layers[i].name)) c.RemoveLayer(i);
            var others = new HashSet<string>(c.layers.Where(l => l.name != def.MainLayer).SelectMany(MARebuildAnim.KeysIn));
            var pruned = MARebuildAnim.PruneMainLayer(c, def.MainLayer, others, false, clipMap);
            c.name = def.FxName;
            EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssets();
            log.AppendLine("fx: " + baseFxPath + " (部品へ移したレイヤー " + moved.Count + " 枚を外し、" + def.MainLayer + " は重なり分だけ: " + pruned + ")");
        }

        static string CommonTreeGuid(MARebuildAvatarDef def) =>
            string.IsNullOrEmpty(def.TemplateCommonTreeGuid) ? MARebuildGuid.Make(def.Key, "common/tree") : def.TemplateCommonTreeGuid;

        /// <summary>共通の木 (ひな形に無ければ GUID 固定で作る)。</summary>
        static string EnsureCommonTree(MARebuildAvatarDef def, string fxDir)
        {
            var guid = CommonTreeGuid(def);
            var have = MARebuildGuid.PathOf(guid);
            if (have != null) return have;
            var path = fxDir + "/" + SafeFileName(def.MainLayer + " (" + def.CommonName + ")") + ".asset";
            MARebuildGuid.CreateWithGuid(new BlendTree { name = Path.GetFileNameWithoutExtension(path) }, null, path, guid);
            return path;
        }

        /// <summary>土台の部品: いくつもの機能が使う物 (アバター直下で持ち主の部品が決まらない物) の置き場。</summary>
        static void AddPatchComponent(GameObject go, PatchInfo pi)
        {
            if (pi.Type == VRCAvatarDescriptor.AnimLayerType.Action)
            {
                var e = go.AddComponent<MARebuildActionEntry>();
                e.entryName = pi.Name;
                e.layerName = pi.Layer;
                e.patch = pi.Controller;
                e.replaceStates = new List<string>(pi.Replace);
                e.removeStates = new List<string>(pi.Remove);
                e.replaceContentStates = new List<string>(pi.ReplaceContent);
                e.removeTransitions = new List<string>(pi.RemoveTransitions);
                e.order = pi.Order;
                e.keepTargetOrder = pi.KeepTargetOrder;
                e.writeDefaults = pi.WriteDefaults;
                e.itemStates = new List<string>(pi.ItemStates);
                return;
            }
            var patch = go.AddComponent<MARebuildAnimatorPatch>();
            patch.layerType = pi.Type;
            patch.layerName = pi.Layer;
            patch.patch = pi.Controller;
            patch.replaceStates = new List<string>(pi.Replace);
            patch.itemStates = new List<string>(pi.ItemStates);
            patch.removeStates = new List<string>(pi.Remove);
            patch.replaceContentStates = new List<string>(pi.ReplaceContent);
            patch.removeTransitions = new List<string>(pi.RemoveTransitions);
            patch.order = pi.Order;
            patch.keepTargetOrder = pi.KeepTargetOrder;
            patch.writeDefaults = pi.WriteDefaults;
            patch.wholeLayers = pi.WholeLayers;
        }

        /// <summary>アニメーターが読む・書くパラメーター名 (条件・木・ステートのパラメーター・ビヘイビアの文字の項目)。</summary>
        static HashSet<string> ParamsUsedBy(Object o, HashSet<string> into = null, HashSet<Object> seen = null)
        {
            into = into ?? new HashSet<string>();
            seen = seen ?? new HashSet<Object>();
            if (o == null || !seen.Add(o)) return into;
            void Bt(Motion m)
            {
                if (!(m is BlendTree b) || !seen.Add(b)) return;
                into.Add(b.blendParameter); into.Add(b.blendParameterY);
                foreach (var ch in b.children) { into.Add(ch.directBlendParameter); Bt(ch.motion); }
            }
            if (o is Motion mo) { Bt(mo); return into; }
            if (!(o is AnimatorController ac)) return into;
            void Sm(AnimatorStateMachine sm)
            {
                foreach (var t in sm.anyStateTransitions) foreach (var c in t.conditions) into.Add(c.parameter);
                foreach (var t in sm.entryTransitions) foreach (var c in t.conditions) into.Add(c.parameter);
                foreach (var cs in sm.states)
                {
                    var st = cs.state;
                    Bt(st.motion);
                    if (st.speedParameterActive) into.Add(st.speedParameter);
                    if (st.mirrorParameterActive) into.Add(st.mirrorParameter);
                    if (st.timeParameterActive) into.Add(st.timeParameter);
                    if (st.cycleOffsetParameterActive) into.Add(st.cycleOffsetParameter);
                    foreach (var t in st.transitions) foreach (var c in t.conditions) into.Add(c.parameter);
                    foreach (var b in st.behaviours)
                    {
                        if (b == null) continue;
                        var it = new SerializedObject(b).GetIterator();
                        while (it.Next(true)) if (it.propertyType == SerializedPropertyType.String && !string.IsNullOrEmpty(it.stringValue)) into.Add(it.stringValue);
                    }
                }
                foreach (var c in sm.stateMachines) Sm(c.stateMachine);
            }
            foreach (var l in ac.layers) Sm(l.stateMachine);
            return into;
        }

        /// <summary>レイヤーごとの部品。</summary>
        static List<string> BuildLayerParts(Ctx ctx, VRCAvatarDescriptor desc, VRCExpressionParameters ep, string baseFxPath, string partsDir, StringBuilder log,
            out List<ParameterConfig> sharedParams)
        {
            var def = ctx.Def;
            RuntimeAnimatorController Orig(VRCAvatarDescriptor.AnimLayerType t) => desc.baseAnimationLayers.Concat(desc.specialAnimationLayers)
                .Where(l => l.type == t && !l.isDefault).Select(l => l.animatorController).FirstOrDefault(c => c != null);
            RuntimeAnimatorController At(string p) => p != null ? AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(p) : null;
            var useChunks = def.ActionChunks != null && def.ActionChunks.Length > 0;
            var layers = new List<(string name, VRCAvatarDescriptor.AnimLayerType type, RuntimeAnimatorController ac)>
            {
                ("Base レイヤー", VRCAvatarDescriptor.AnimLayerType.Base, At(ctx.BaseBasePath) ?? Orig(VRCAvatarDescriptor.AnimLayerType.Base)),
                ("Additive レイヤー", VRCAvatarDescriptor.AnimLayerType.Additive, Orig(VRCAvatarDescriptor.AnimLayerType.Additive)),
                ("Gesture レイヤー", VRCAvatarDescriptor.AnimLayerType.Gesture, At(ctx.BaseGesturePath) ?? Orig(VRCAvatarDescriptor.AnimLayerType.Gesture)),
                ("Action レイヤー", VRCAvatarDescriptor.AnimLayerType.Action, useChunks ? At(ctx.BaseActionPath) ?? At(MARebuildGuid.PathOf(def.StandardActionGuid)) : At(ctx.BaseActionPath) ?? Orig(VRCAvatarDescriptor.AnimLayerType.Action)),
                ("FX レイヤー", VRCAvatarDescriptor.AnimLayerType.FX, At(baseFxPath)),
            }.Where(x => x.ac != null).ToList();

            var byLayer = layers.ToDictionary(x => x.name, x => ParamsUsedBy(x.ac));
            var elsewhere = new HashSet<string>();
            foreach (var c in ctx.Controllers.Values) ParamsUsedBy(c, elsewhere);
            foreach (var list in ctx.Trees.Values) foreach (var (tree, _) in list) ParamsUsedBy(tree, elsewhere);
            foreach (var list in ctx.Patches.Values) foreach (var pi in list) ParamsUsedBy(pi.Controller, elsewhere);
            var seenMenu = new HashSet<VRCExpressionsMenu>();
            void Menu(VRCExpressionsMenu m)
            {
                if (m == null || !seenMenu.Add(m)) return;
                foreach (var c in m.controls)
                {
                    if (c.parameter != null && !string.IsNullOrEmpty(c.parameter.name)) elsewhere.Add(c.parameter.name);
                    if (c.subParameters != null) foreach (var sp in c.subParameters) if (sp != null && !string.IsNullOrEmpty(sp.name)) elsewhere.Add(sp.name);
                    Menu(c.subMenu);
                }
            }
            Menu(desc.expressionsMenu);

            ParameterConfig Cfg(VRCExpressionParameters.Parameter e)
            {
                var cfg = new ParameterConfig
                {
                    nameOrPrefix = e.name,
                    remapTo = "",
                    syncType = e.valueType == VRCExpressionParameters.ValueType.Bool ? ParameterSyncType.Bool
                        : e.valueType == VRCExpressionParameters.ValueType.Int ? ParameterSyncType.Int : ParameterSyncType.Float,
                    localOnly = !e.networkSynced,
                    defaultValue = e.defaultValue,
                    hasExplicitDefaultValue = true,
                    saved = e.saved,
                };
                CopyAdvancedOptions(e, ctx.Bits, ref cfg);
                return cfg;
            }
            var perLayer = layers.ToDictionary(x => x.name, x => new List<ParameterConfig>());
            sharedParams = new List<ParameterConfig>();
            foreach (var e in ep != null ? ep.parameters : new VRCExpressionParameters.Parameter[0])
            {
                if (e == null || string.IsNullOrEmpty(e.name)) continue;
                var users = layers.Where(x => byLayer[x.name].Contains(e.name)).Select(x => x.name).ToList();
                if (users.Count == 1 && !elsewhere.Contains(e.name)) perLayer[users[0]].Add(Cfg(e));
                else sharedParams.Add(Cfg(e));
            }

            var paths = new List<string>();
            foreach (var (name, type, ac) in layers)
            {
                var path = EnsurePart(def, partsDir, name, log);
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    foreach (var old in root.GetComponents<ModularAvatarMergeAnimator>()) Object.DestroyImmediate(old);
                    foreach (var old in root.GetComponents<ModularAvatarParameters>()) Object.DestroyImmediate(old);
                    var ma = root.AddComponent<ModularAvatarMergeAnimator>();
                    ma.animator = ac;
                    ma.layerType = type;
                    ma.mergeAnimatorMode = MergeAnimatorMode.Replace;
                    ma.pathMode = MergeAnimatorPathMode.Absolute;
                    ma.matchAvatarWriteDefaults = false;
                    ma.deleteAttachedAnimator = false;
                    if (perLayer[name].Count > 0) root.AddComponent<ModularAvatarParameters>().parameters = perLayer[name];
                    foreach (var old in root.GetComponents<MARebuildLayerSockets>()) Object.DestroyImmediate(old);
                    if (type == VRCAvatarDescriptor.AnimLayerType.Base && def.BaseLayerUnits.Count > 0)
                    {
                        var sockets = root.AddComponent<MARebuildLayerSockets>();
                        sockets.layerType = type;
                        sockets.layerNames = ac is AnimatorController sc
                            ? sc.layers.Where(l => def.BaseLayerUnits.Values.Any(v => v.Contains(l.name))).Select(l => l.name).ToList() : new List<string>();
                        sockets.stateNames = def.StateOwners.Values.SelectMany(v => v).ToList();
                    }
                    if (type == VRCAvatarDescriptor.AnimLayerType.Action)
                    {
                        foreach (var old in root.GetComponents<MARebuildAnimatorPatch>()) Object.DestroyImmediate(old);
                        foreach (var old in root.GetComponents<MARebuildActionEntry>()) Object.DestroyImmediate(old);
                        if (root.GetComponent<MARebuildActionHost>() == null) root.AddComponent<MARebuildActionHost>();
                        var dirOf = Path.GetDirectoryName(path).Replace('\\', '/');
                        foreach (var t in root.transform.Cast<Transform>().ToList())
                        {
                            if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                            var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                            var sp = src != null ? AssetDatabase.GetAssetPath(src) : null;
                            if (sp == null || Path.GetDirectoryName(sp).Replace('\\', '/') != dirOf || ctx.ActionChildren.Contains(sp)) continue;
                            Object.DestroyImmediate(t.gameObject);
                        }
                        foreach (var cp in ctx.ActionChildren)
                        {
                            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(cp);
                            if (asset == null || root.transform.Cast<Transform>().Any(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset)) continue;
                            PrefabUtility.InstantiatePrefab(asset, root.transform);
                            log.AppendLine("Action レイヤーの子に置いた: " + asset.name);
                        }
                    }
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
                paths.Add(path);
                log.AppendLine("レイヤーの部品: " + name + " (" + ac.name + "、パラメーター " + perLayer[name].Count + ": " + string.Join(", ", perLayer[name].Select(c => c.nameOrPrefix)) + ")");
            }
            log.AppendLine("土台に残すパラメーター: " + string.Join(", ", sharedParams.Select(c => c.nameOrPrefix)));
            return paths;
        }

        /// <summary>差分だけを持つ部品。</summary>
        static void FillPatchPart(Ctx ctx, string partPath, string unit, StringBuilder log)
        {
            var root = PrefabUtility.LoadPrefabContents(partPath);
            try
            {
                foreach (var old in root.GetComponents<MARebuildAnimatorPatch>()) Object.DestroyImmediate(old);
                foreach (var old in root.GetComponents<MARebuildActionEntry>()) Object.DestroyImmediate(old);
                foreach (var pi in ctx.Patches[unit]) AddPatchComponent(root, pi);
                PrefabUtility.SaveAsPrefabAsset(root, partPath);
                log.AppendLine("差分の部品: " + partPath + " (" + ctx.Patches[unit].Count + ")");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void FillSharedPart(Ctx ctx, string partPath, List<string> children, StringBuilder log, List<ParameterConfig> sharedParams = null)
        {
            var root = PrefabUtility.LoadPrefabContents(partPath);
            try
            {
                var addedChild = false;
                var dir = Path.GetDirectoryName(partPath).Replace('\\', '/');
                foreach (var t in root.transform.Cast<Transform>().ToList())
                {
                    if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                    var sp = src != null ? AssetDatabase.GetAssetPath(src) : null;
                    if (sp == null || Path.GetDirectoryName(sp).Replace('\\', '/') != dir || children.Contains(sp)) continue;
                    Object.DestroyImmediate(t.gameObject);
                    addedChild = true;
                    log.AppendLine("土台の中から外した: " + Path.GetFileNameWithoutExtension(sp));
                }
                foreach (var cp in children)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(cp);
                    if (asset == null || root.transform.Cast<Transform>().Any(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset)) continue;
                    PrefabUtility.InstantiatePrefab(asset, root.transform);
                    addedChild = true;
                    log.AppendLine("土台の中に置いた: " + asset.name);
                }
                var hadPatch = root.GetComponents<MARebuildAnimatorPatch>().Length > 0 || root.GetComponents<MARebuildActionEntry>().Length > 0;
                foreach (var old in root.GetComponents<MARebuildAnimatorPatch>()) Object.DestroyImmediate(old);
                foreach (var old in root.GetComponents<MARebuildActionEntry>()) Object.DestroyImmediate(old);
                var addPatch = ctx.Patches.TryGetValue(MARebuildPlan.SharedUnit, out var pl) && pl.Count > 0;
                if (addPatch) foreach (var pi in pl) AddPatchComponent(root, pi);
                var addBase = false;
                if (ctx.Def.BaseInShared && sharedParams != null)
                {
                    foreach (var old in root.GetComponents<ModularAvatarMergeAnimator>()) Object.DestroyImmediate(old);
                    foreach (var old in root.GetComponents<ModularAvatarParameters>()) Object.DestroyImmediate(old);
                    if (sharedParams.Count > 0) root.AddComponent<ModularAvatarParameters>().parameters = sharedParams;
                    addBase = true;
                    log.AppendLine("土台: いくつものレイヤーで使うパラメーター " + sharedParams.Count + " を MA で入れた");
                }
                if (root.GetComponent<MARebuildSlot>() != null && !addPatch && !hadPatch && !addedChild && !addBase) return;
                if (root.GetComponent<MARebuildSlot>() == null) AddHidden<MARebuildSlot>(root).unitPath = MARebuildPlan.SharedUnit;
                PrefabUtility.SaveAsPrefabAsset(root, partPath);
                log.AppendLine("土台の部品: " + partPath + (addPatch ? " (Action の差分 " + pl.Count + ")" : ""));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void FillCommon(MARebuildPlan plan, BlendTree tree, string treePath, StringBuilder log)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(treePath))
                if (o != tree && (o is BlendTree || o is AnimationClip)) Object.DestroyImmediate(o, true);
            var tmp = MARebuildAnim.Container("tmp", ConstantParam, plan.CommonBranches);
            EditorUtility.CopySerialized(tmp, tree);
            Object.DestroyImmediate(tmp);
            tree.name = Path.GetFileNameWithoutExtension(treePath);
            tree.hideFlags = HideFlags.None;
            foreach (var n in MARebuildAnim.UnsavedIn(tree))
            {
                n.hideFlags = HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(n, tree);
            }
            EditorUtility.SetDirty(tree);
            AssetDatabase.SaveAssets();
            log.AppendLine("共通: " + treePath + " (" + string.Join(", ", plan.CommonBranches.Select(b => b.name)) + ")");
        }

        /// <summary>部品の木。</summary>
        static List<(string, bool)> EnsureUnitTrees(MARebuildAvatarDef def, MARebuildUnit u, List<(string obj, string unit)> movedObjs, string dir,
            bool rebuild, StringBuilder log)
        {
            if (u.Objects.Count == 0) return new List<(string, bool)> { (EnsureUnitTree(def, u, dir, rebuild, log), false) };
            var guidAbs = MARebuildGuid.Make(def.Key, "unit/" + u.Path + "/tree");
            var guidRel = MARebuildGuid.Make(def.Key, "unit/" + u.Path + "/tree_relative");
            var haveAbs = Recreate<BlendTree>(guidAbs, rebuild);
            var haveRel = Recreate<BlendTree>(guidRel, rebuild);
            if (haveAbs != null || haveRel != null)
            {
                var r = new List<(string, bool)>();
                if (haveRel != null) r.Add((AssetDatabase.GetAssetPath(haveRel), true));
                if (haveAbs != null) r.Add((AssetDatabase.GetAssetPath(haveAbs), false));
                return r;
            }

            string Rel(string path)
            {
                string best = null, owner = null;
                foreach (var (o, unit) in movedObjs)
                    if ((path == o || path.StartsWith(o + "/")) && (best == null || o.Length > best.Length))
                    {
                        best = o;
                        owner = unit;
                    }
                if (best == null || owner != u.Path) return null;
                if (def.ObjectsOnPart.Contains(best)) return null;
                return best.Substring(best.LastIndexOf('/') + 1) + path.Substring(best.Length);
            }
            var relClips = new List<Object>();
            var absClips = new List<Object>();
            AnimationClip MakeEmpty(List<Object> into)
            {
                var c = new AnimationClip { name = "ReFrame MA Rebuild (empty)" };
                AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve("__ReFrameMARebuild_Empty", typeof(GameObject), "m_IsActive"),
                    AnimationCurve.Constant(0f, 1f / 60f, 0f));
                c.hideFlags = HideFlags.HideInHierarchy;
                into.Add(c);
                return c;
            }
            AnimationClip emptyRel = null, emptyAbs = null;
            AnimationClip EmptyRel() => emptyRel ?? (emptyRel = MakeEmpty(relClips));
            AnimationClip EmptyAbs() => emptyAbs ?? (emptyAbs = MakeEmpty(absClips));
            var moved = 0;

            (Motion rel, Motion abs, bool hasRel) Split(Motion m)
            {
                if (m == null) return (null, null, false);
                if (m is AnimationClip clip)
                {
                    var curves = AnimationUtility.GetCurveBindings(clip);
                    var refs = AnimationUtility.GetObjectReferenceCurveBindings(clip);
                    var ownC = curves.Where(b => Rel(b.path) != null).ToArray();
                    var ownR = refs.Where(b => Rel(b.path) != null).ToArray();
                    if (ownC.Length + ownR.Length == 0) return (EmptyRel(), clip, false);
                    var rc = new AnimationClip { name = clip.name + " (相対)", frameRate = clip.frameRate };
                    AnimationUtility.SetAnimationClipSettings(rc, AnimationUtility.GetAnimationClipSettings(clip));
                    foreach (var b in ownC)
                    {
                        var nb = b;
                        nb.path = Rel(b.path);
                        AnimationUtility.SetEditorCurve(rc, nb, AnimationUtility.GetEditorCurve(clip, b));
                    }
                    foreach (var b in ownR)
                    {
                        var nb = b;
                        nb.path = Rel(b.path);
                        AnimationUtility.SetObjectReferenceCurve(rc, nb, AnimationUtility.GetObjectReferenceCurve(clip, b));
                    }
                    rc.hideFlags = HideFlags.HideInHierarchy;
                    relClips.Add(rc);
                    moved += ownC.Length + ownR.Length;
                    if (ownC.Length == curves.Length && ownR.Length == refs.Length) return (rc, EmptyAbs(), true);
                    var ac = new AnimationClip();
                    EditorUtility.CopySerialized(clip, ac);
                    foreach (var b in ownC) AnimationUtility.SetEditorCurve(ac, b, null);
                    foreach (var b in ownR) AnimationUtility.SetObjectReferenceCurve(ac, b, null);
                    ac.name = clip.name;
                    ac.hideFlags = HideFlags.HideInHierarchy;
                    absClips.Add(ac);
                    return (rc, ac, true);
                }
                if (!(m is BlendTree bt)) return (EmptyRel(), m, false);
                var ch = bt.children;
                var rch = new ChildMotion[ch.Length];
                var ach = new ChildMotion[ch.Length];
                var any = false;
                for (var i = 0; i < ch.Length; i++)
                {
                    var (r, a, h) = Split(ch[i].motion);
                    rch[i] = ch[i];
                    rch[i].motion = r;
                    ach[i] = ch[i];
                    ach[i].motion = a;
                    any |= h;
                }
                if (!any)
                {
                    var eb = new BlendTree();
                    EditorUtility.CopySerialized(bt, eb);
                    eb.children = rch;
                    return (eb, bt, false);
                }
                var rb = new BlendTree();
                EditorUtility.CopySerialized(bt, rb);
                rb.children = rch;
                var ab = new BlendTree();
                EditorUtility.CopySerialized(bt, ab);
                ab.children = ach;
                return (rb, ab, true);
            }

            var branchNames = string.Join(", ", u.Branches.Select(x => x.name));
            var relB = new List<Motion>();
            var absB = new List<Motion>();
            foreach (var b in u.Branches)
            {
                var (r, a, _) = Split(b);
                relB.Add(r);
                absB.Add(a);
            }
            var res = new List<(string, bool)>();
            string Save(List<Motion> branches, List<Object> clips, string path, string guid, string name)
            {
                var root = MARebuildAnim.Container(name, ConstantParam, branches);
                root.hideFlags = HideFlags.None;
                var subs = MARebuildAnim.UnsavedIn(root);
                foreach (var n in subs) n.hideFlags = HideFlags.HideInHierarchy;
                MARebuildGuid.CreateWithGuid(root, subs, path, guid);
                return path;
            }
            res.Add((Save(relB, relClips, dir + "/" + SafeName(u.Path) + " (相対).asset", guidRel, u.Name + " (相対)"), true));
            res.Add((Save(absB, absClips, dir + "/" + SafeName(u.Path) + ".asset", guidAbs, u.Name), false));
            log.AppendLine("部品 " + u.Path + ": 枝 " + branchNames + " (部品の物のカーブ " + moved + " 本を相対の木へ)");
            return res;
        }

        static string EnsureUnitTree(MARebuildAvatarDef def, MARebuildUnit u, string dir, bool rebuild, StringBuilder log)
        {
            var guid = MARebuildGuid.Make(def.Key, "unit/" + u.Path + "/tree");
            var have = Recreate<BlendTree>(guid, rebuild);
            if (have != null) return AssetDatabase.GetAssetPath(have);
            var names = string.Join(", ", u.Branches.Select(b => b.name));
            var root = MARebuildAnim.Container(u.Name, ConstantParam, u.Branches);
            root.hideFlags = HideFlags.None;
            var subs = MARebuildAnim.UnsavedIn(root);
            foreach (var n in subs) n.hideFlags = HideFlags.HideInHierarchy;
            var path = dir + "/" + SafeName(u.Path) + ".asset";
            MARebuildGuid.CreateWithGuid(root, subs, path, guid);
            log.AppendLine("部品 " + u.Path + ": 枝 " + names);
            return path;
        }

        static AnimatorController EnsureUnitFx(MARebuildAvatarDef def, MARebuildUnit u, string fxPath, string dir,
            Dictionary<AnimationClip, AnimationClip> clipMap, bool rebuild, StringBuilder log)
        {
            var guid = MARebuildGuid.Make(def.Key, "unit/" + u.Path + "/fx");
            var have = Recreate<AnimatorController>(guid, rebuild);
            if (have != null) return have;
            var path = dir + "/" + SafeName(u.Path) + " (FX).controller";
            MARebuildGuid.CopyControllerWithGuid(fxPath, path, guid);
            var c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            for (var i = c.layers.Length - 1; i >= 0; i--)
                if (c.layers[i].name != def.MainLayer && !u.Layers.Contains(c.layers[i].name)) c.RemoveLayer(i);
            var others = new HashSet<string>(c.layers.Where(l => l.name != def.MainLayer).SelectMany(MARebuildAnim.KeysIn));
            var pruned = MARebuildAnim.PruneMainLayer(c, def.MainLayer, others, true, clipMap);
            c.name = Path.GetFileNameWithoutExtension(path);
            EditorUtility.SetDirty(c);
            log.AppendLine("部品 " + u.Path + ": レイヤー " + string.Join(", ", u.Layers) + " (重なり分: " + pruned + ")");
            return c;
        }

        /// <summary>Gesture / Action を部品ごとに分ける。</summary>
        static void SplitGestureAndAction(Ctx ctx, VRCAvatarDescriptor desc, string rootDir, bool rebuild, StringBuilder log)
        {
            var def = ctx.Def;
            var plan = ctx.Plan;
            AnimatorController Of(VRCAvatarDescriptor.AnimLayerType t) => desc.baseAnimationLayers.Concat(desc.specialAnimationLayers)
                .Where(l => l.type == t && !l.isDefault).Select(l => l.animatorController as AnimatorController).FirstOrDefault(c => c != null);

            AnimatorController Copy(string src, string dst, string guid, bool fresh)
            {
                var have = MARebuildGuid.PathOf(guid);
                if (have != null && !fresh) return null;
                if (have != null) MARebuildGuid.RemoveForRewrite(have);
                MARebuildGuid.CopyControllerWithGuid(src, dst, guid);
                return AssetDatabase.LoadAssetAtPath<AnimatorController>(dst);
            }
            void Save(AnimatorController c, string name)
            {
                c.name = name;
                EditorUtility.SetDirty(c);
                AssetDatabase.SaveAssets();
            }

            if (def.SplitGesture && Of(VRCAvatarDescriptor.AnimLayerType.Gesture) is AnimatorController g)
            {
                var src = AssetDatabase.GetAssetPath(g);
                string fixedSrc = null;
                if (def.GestureParameterFixes.Count > 0)
                {
                    fixedSrc = AssetDatabase.GenerateUniqueAssetPath(rootDir + "/_gesture_fixed.controller");
                    AssetDatabase.CopyAsset(src, fixedSrc);
                    g = AssetDatabase.LoadAssetAtPath<AnimatorController>(fixedSrc);
                    log.AppendLine("Gesture のパラメーターの名前を直した: " + string.Join(", ", def.GestureParameterFixes.Select(x => x.Key + " → " + x.Value + " (条件 " + RenameConditionParameter(g, x.Key, x.Value) + ")")));
                    AssetDatabase.SaveAssets();
                    src = fixedSrc;
                }
                var dir = MARebuildGuid.EnsureFolder(rootDir, "Gesture", MARebuildGuid.Make(def.Key, "folder/Gesture"));
                var splits = MARebuildSplit.AnalyzeAnyLayers(g, plan.Owners, log);
                var baseGuid = MARebuildGuid.Make(def.Key, "gesture");
                var bc = Copy(src, dir + "/" + def.GestureName + ".controller", baseGuid, rebuild);
                if (bc != null)
                {
                    MARebuildSplit.NameTransitions(bc);
                    MARebuildSplit.StripAnyLayers(bc, splits);
                    DropUnusedSubAssets(bc);
                    Save(bc, def.GestureName);
                }
                ctx.BaseGesturePath = MARebuildGuid.PathOf(baseGuid);
                foreach (var s in splits)
                foreach (var unit in s.UnitAny.Keys)
                {
                    if (!plan.Units.ContainsKey(unit)) { log.AppendLine("・Gesture の部品 " + unit + " がありません"); continue; }
                    var guid = MARebuildGuid.Make(def.Key, "unit/" + unit + "/gesture/" + s.LayerIndex);
                    var path = dir + "/" + SafeFileName(SafeName(unit) + " (Gesture " + s.LayerName + ")") + ".controller";
                    var c = Copy(src, path, guid, rebuild);
                    if (c != null)
                    {
                        MARebuildSplit.NameTransitions(c);
                        MARebuildSplit.BuildAnyPatch(c, s, unit, log);
                        DropUnusedSubAssets(c);
                        Save(c, Path.GetFileNameWithoutExtension(path));
                    }
                    c = AssetDatabase.LoadAssetAtPath<AnimatorController>(MARebuildGuid.PathOf(guid));
                    ctx.AddPatch(unit, new PatchInfo { Type = VRCAvatarDescriptor.AnimLayerType.Gesture, Layer = s.LayerName, Controller = c });
                    log.AppendLine("Gesture: " + s.LayerName + " の " + unit + " 分 (遷移 " + s.UnitAny[unit].Count + ") → " + path);
                }
                if (fixedSrc != null) AssetDatabase.DeleteAsset(fixedSrc);
            }

            if (def.ActionChunks != null && def.ActionChunks.Length > 0 && Of(VRCAvatarDescriptor.AnimLayerType.Action) is AnimatorController ac)
            {
                var src = AssetDatabase.GetAssetPath(ac);
                var dir = MARebuildGuid.EnsureFolder(rootDir, "Action", MARebuildGuid.Make(def.Key, "folder/Action"));
                var sp = MARebuildGuid.PathOf(def.StandardActionGuid);
                var sample = sp != null ? AssetDatabase.LoadAssetAtPath<AnimatorController>(sp) : null;
                if (sample == null) { log.AppendLine("・VRChat SDK の Action の見本 (vrc_AvatarV3ActionLayer) がありません"); return; }
                var r = MARebuildActionDiff.Analyze(ac, def.ActionLayer, sample, def.ActionChunks);
                log.AppendLine(r.Report);
                if (r.LayerIndex < 0) return;
                var wdPlan = r.Plans.FirstOrDefault(x => x.Chunk.OwnsWriteDefaults && x.WriteDefaults >= 0);
                if (def.BaseInShared)
                {
                    var baseGuid = MARebuildGuid.Make(def.Key, "action/base");
                    var basePath = dir + "/" + SafeFileName(def.ActionName + " 土台") + ".controller";
                    var bc = Copy(sp, basePath, baseGuid, rebuild);
                    if (bc != null)
                    {
                        if (wdPlan != null)
                            foreach (var l in bc.layers)
                                foreach (var (_, st, _) in MARebuildSplit.States(l.stateMachine)) st.writeDefaultValues = wdPlan.WriteDefaults == 1;
                        Save(bc, Path.GetFileNameWithoutExtension(basePath));
                    }
                    ctx.BaseActionPath = MARebuildGuid.PathOf(baseGuid);
                    log.AppendLine("Action: 土台 (SDK の見本を写した物" + (wdPlan != null ? "、Write Defaults " + (wdPlan.WriteDefaults == 1 ? "ON" : "OFF") : "") + ") → " + basePath);
                }
                else
                {
                    var baseGuid = MARebuildGuid.Make(def.Key, "action/sample");
                    var basePath = dir + "/" + SafeFileName(def.ActionName + " 見本") + ".controller";
                    var bc = Copy(sp, basePath, baseGuid, rebuild);
                    if (bc != null) Save(bc, Path.GetFileNameWithoutExtension(basePath));
                    ctx.BaseActionPath = MARebuildGuid.PathOf(baseGuid);
                }
                foreach (var p in r.Plans)
                {
                    if (p.IsEmpty) continue;
                    var unit = p.Chunk.Unit;
                    if (unit != MARebuildPlan.SharedUnit && !p.Chunk.OwnPart && !plan.Units.ContainsKey(unit)) { log.AppendLine("・Action の塊 " + p.Chunk.Name + " の部品 " + unit + " がありません"); continue; }
                    var guid = MARebuildGuid.Make(def.Key, "action/chunk/" + p.Chunk.Name);
                    var path = dir + "/" + SafeFileName(def.ActionName + " " + p.Chunk.Name) + ".controller";
                    var c = Copy(src, path, guid, rebuild);
                    if (c != null)
                    {
                        MARebuildActionDiff.BuildPatch(c, r, p);
                        DropUnusedSubAssets(c);
                        Save(c, Path.GetFileNameWithoutExtension(path));
                    }
                    c = AssetDatabase.LoadAssetAtPath<AnimatorController>(MARebuildGuid.PathOf(guid));
                    ctx.AddPatch(unit, new PatchInfo
                    {
                        Type = VRCAvatarDescriptor.AnimLayerType.Action, Layer = def.ActionLayer, Controller = c,
                        Replace = new List<string>(p.Replace), Remove = new List<string>(p.Remove),
                        ReplaceContent = new List<string>(p.ReplaceContent), RemoveTransitions = new List<string>(p.RemoveT),
                        Order = p.Chunk.Order, KeepTargetOrder = true, Name = p.Chunk.Name,
                        WriteDefaults = def.BaseInShared && p == wdPlan ? -1 : p.WriteDefaults,
                    });
                    log.AppendLine("Action: 塊「" + p.Chunk.Name + "」の差分 → " + unit + " (" + path + ")");
                }
            }
            else if (def.SplitAction && Of(VRCAvatarDescriptor.AnimLayerType.Action) is AnimatorController a)
            {
                var src = AssetDatabase.GetAssetPath(a);
                var dir = MARebuildGuid.EnsureFolder(rootDir, "Action", MARebuildGuid.Make(def.Key, "folder/Action"));
                var split = MARebuildSplit.AnalyzeChain(a, def.ActionLayer, plan.Owners, def, log);
                if (split == null) { log.AppendLine("・Action に " + def.ActionLayer + " レイヤーがありません"); return; }
                var standard = MARebuildGuid.PathOf(def.StandardActionGuid) is string sp ? AssetDatabase.LoadAssetAtPath<AnimatorController>(sp) : null;
                var baseGuid = MARebuildGuid.Make(def.Key, "action");
                var bc = Copy(src, dir + "/" + def.ActionName + ".controller", baseGuid, rebuild);
                if (bc != null)
                {
                    MARebuildSplit.NameTransitions(bc);
                    MARebuildSplit.StripChain(bc, split, def, standard, log);
                    DropUnusedSubAssets(bc);
                    Save(bc, def.ActionName);
                }
                ctx.BaseActionPath = MARebuildGuid.PathOf(baseGuid);
                foreach (var unit in split.Units)
                {
                    if (!plan.Units.ContainsKey(unit)) { log.AppendLine("・Action の部品 " + unit + " がありません"); continue; }
                    var guid = MARebuildGuid.Make(def.Key, "unit/" + unit + "/action");
                    var path = dir + "/" + SafeFileName(SafeName(unit)) + " (Action).controller";
                    var c = Copy(src, path, guid, rebuild);
                    if (c != null)
                    {
                        MARebuildSplit.NameTransitions(c);
                        MARebuildSplit.BuildPatch(c, split, unit, log);
                        DropUnusedSubAssets(c);
                        Save(c, Path.GetFileNameWithoutExtension(path));
                    }
                    c = AssetDatabase.LoadAssetAtPath<AnimatorController>(MARebuildGuid.PathOf(guid));
                    ctx.AddPatch(unit, new PatchInfo
                    {
                        Type = VRCAvatarDescriptor.AnimLayerType.Action, Layer = def.ActionLayer, Controller = c,
                        Replace = split.Replace.TryGetValue(unit, out var rl) ? rl : new List<string>(),
                        Remove = split.Remove.TryGetValue(unit, out var dl) ? dl : new List<string>(),
                    });
                    log.AppendLine("Action: " + unit + " の差分 → " + path);
                }
            }
        }

        /// <summary>部品の空プレハブ (ひな形に無ければ GUID 固定で作る)。</summary>
        static string EnsurePart(MARebuildAvatarDef def, string dir, string unitPath, StringBuilder log, string guidName = null)
        {
            var guid = PartGuid(def, string.IsNullOrEmpty(guidName) ? unitPath : guidName);
            var existing = MARebuildGuid.PathOf(guid);
            if (existing != null)
            {
                var want = SafeFileName(unitPath.Substring(unitPath.LastIndexOf('/') + 1));
                if (!string.IsNullOrEmpty(guidName) && Path.GetFileNameWithoutExtension(existing) != want)
                {
                    var err = AssetDatabase.RenameAsset(existing, want);
                    if (string.IsNullOrEmpty(err)) { log.AppendLine("部品の名前を変えた: " + existing + " → " + want); existing = MARebuildGuid.PathOf(guid); }
                    else log.AppendLine("・部品の名前を変えられなかった: " + existing + " (" + err + ")");
                }
                return existing;
            }
            var name = unitPath.Substring(unitPath.LastIndexOf('/') + 1);
            var path = dir + "/" + SafeFileName(name) + ".prefab";
            if (File.Exists(path)) path = dir + "/" + SafeFileName(unitPath.Replace('/', '_')) + ".prefab";
            MARebuildGuid.WriteEmptyPrefab(path, guid);
            log.AppendLine("空プレハブ: " + path + " (ひな形に無かったので作った)");
            return path;
        }

        /// <summary>ひな形に無い部品のプレハブ (EnsurePart が GUID 固定で作った物) を空に戻す。</summary>
        internal static int EmptyGeneratedParts(MARebuildAvatarDef def)
        {
            var fx = MARebuildGuid.PathOf(def.TemplateFxGuid);
            if (fx == null) return 0;
            var partsDir = Path.GetDirectoryName(Path.GetDirectoryName(fx)).Replace('\\', '/') + "/Parts";
            if (!AssetDatabase.IsValidFolder(partsDir)) return 0;
            var tpl = MARebuildTemplates.Guids(def.Template, "CreateByReFrame/Parts");
            var n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { partsDir }))
            {
                if (tpl.Contains(guid)) continue;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                MARebuildGuid.WriteEmptyPrefab(path, guid);
                n++;
            }
            return n;
        }

        static string SafeFileName(string name)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            return name;
        }

        /// <summary>空プレハブの中身 (MA の部品) を書き足す。</summary>
        static void FillPart(Ctx ctx, string partPath, MARebuildUnit unit, VRCExpressionsMenu.Control control, StringBuilder log)
        {
            var root = PrefabUtility.LoadPrefabContents(partPath);
            try
            {
                var filled = root.GetComponent<ModularAvatarMenuItem>() != null || root.GetComponent<ModularAvatarMergeBlendTree>() != null ||
                             root.GetComponent<ModularAvatarMenuGroup>() != null || root.GetComponent<MARebuildMenuSource>() != null;
                if (filled) return;
                if (unit != null || control != null)
                {
                    if (unit != null) BuildUnit(ctx, unit, root);
                    else SetMenuItem(root, control, ctx.Remaps);
                    if (unit != null)
                        foreach (var kv in ctx.Def.UnitHomes.Where(h => h.Value == unit.Path))
                        {
                            if (!ctx.UnitPrefabs.TryGetValue(kv.Key, out var guestPath)) continue;
                            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(guestPath);
                            var placed = root.transform.Cast<Transform>().Any(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset);
                            if (!placed) PrefabUtility.InstantiatePrefab(asset, root.transform);
                        }
                    if (unit != null) MarkSource(root, unit.Path, !NeedsShell(ctx, unit));
                    else MarkSource(root, control.name, true);
                }
                else
                {
                    var mm = root.AddComponent<ModularAvatarMergeBlendTree>();
                    mm.Motion = ctx.Common;
                    mm.PathMode = MergeAnimatorPathMode.Absolute;
                }
                PrefabUtility.SaveAsPrefabAsset(root, partPath);
                log.AppendLine("部品のプレハブ: " + partPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void BuildUnit(Ctx ctx, MARebuildUnit u, GameObject go)
        {
            ModularAvatarMenuItem mi = null;
            ModularAvatarMenuGroup group = null;
            var shell = NeedsShell(ctx, u);
            if (u.IsSingleItem)
            {
                SetMenuItem(go, u.Items[0], ctx.Remaps);
                AttachMotion(ctx, go, u.Items[0]);
            }
            else if (u.Items != null) group = go.AddComponent<ModularAvatarMenuGroup>();
            else if (!shell)
            {
                mi = go.AddComponent<ModularAvatarMenuItem>();
                mi.Control = new VRCExpressionsMenu.Control
                {
                    name = u.Control.name, icon = u.Control.icon, type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    parameter = u.Control.parameter != null ? new VRCExpressionsMenu.Control.Parameter { name = u.Control.parameter.name } : null,
                    value = Scaled(ctx.Remaps, u.Control.parameter?.name, u.Control.value),
                };
                mi.MenuSource = SubmenuSource.Children;
                mi.label = u.Control.name;
            }
            var menuT = go.transform.Find(ctx.Def.MenuName);
            if (menuT != null && menuT.GetComponents<Component>().Length == 1)
            {
                var at = menuT.GetSiblingIndex();
                while (menuT.childCount > 0)
                {
                    var c = menuT.GetChild(0);
                    c.SetParent(go.transform, false);
                    c.SetSiblingIndex(at++);
                }
                Object.DestroyImmediate(menuT.gameObject);
            }
            menuT = go.transform;
            if (mi != null) mi.menuSource_otherObjectChildren = null;
            if (group != null) group.targetObject = null;

            var configs = new List<ParameterConfig>();
            foreach (var p in u.Params)
            {
                if (!ctx.EpEntries.TryGetValue(p, out var e)) continue;
                var cfg = new ParameterConfig
                {
                    nameOrPrefix = p,
                    remapTo = "",
                    syncType = e.valueType == VRCExpressionParameters.ValueType.Bool ? ParameterSyncType.Bool
                        : e.valueType == VRCExpressionParameters.ValueType.Int ? ParameterSyncType.Int : ParameterSyncType.Float,
                    localOnly = !e.networkSynced,
                    defaultValue = Scaled(ctx.Remaps, p, e.defaultValue),
                    hasExplicitDefaultValue = true,
                    saved = e.saved,
                };
                CopyAdvancedOptions(e, ctx.Bits, ref cfg);
                configs.Add(cfg);
            }
            if (configs.Count > 0) go.AddComponent<ModularAvatarParameters>().parameters = configs;
            if (ctx.Trees.TryGetValue(u.Path, out var trees))
                foreach (var (tree, relative) in trees)
                {
                    var mm = go.AddComponent<ModularAvatarMergeBlendTree>();
                    mm.Motion = tree;
                    mm.PathMode = relative ? MergeAnimatorPathMode.Relative : MergeAnimatorPathMode.Absolute;
                }
            if (ctx.Controllers.TryGetValue(u.Path, out var ctrl))
            {
                var ma = go.AddComponent<ModularAvatarMergeAnimator>();
                ma.animator = ctrl;
                ma.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
                ma.pathMode = MergeAnimatorPathMode.Absolute;
                ma.matchAvatarWriteDefaults = false;
            }
            if (ctx.Patches.TryGetValue(u.Path, out var pl))
                foreach (var pi in pl) AddPatchComponent(go, pi);
            if (ctx.Def.StateOwners.TryGetValue(u.Path, out var owned)) AddHidden<MARebuildStateOwner>(go).stateNames = owned.ToList();
            var order = 0;
            var placedChildren = new HashSet<MARebuildUnit>();
            foreach (var c in u.IsSingleItem ? new List<VRCExpressionsMenu.Control>() : u.Menu.controls)
            {
                var child = u.Children.FirstOrDefault(x => x.Control == c || (x.Items != null && x.Items.Contains(c)));
                if (child != null && !placedChildren.Add(child)) continue;
                if (child != null && ctx.Def.UnitHomes.ContainsKey(child.Path) && ctx.UnitPrefabs.ContainsKey(child.Path)) continue;
                Transform t;
                if (child != null && ctx.UnitPrefabs.TryGetValue(child.Path, out var childPrefab))
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(childPrefab);
                    t = menuT.Cast<Transform>().FirstOrDefault(x => PrefabUtility.GetCorrespondingObjectFromSource(x.gameObject) == asset);
                    if (t == null) t = ((GameObject)PrefabUtility.InstantiatePrefab(asset, menuT)).transform;
                }
                else
                {
                    var g = new GameObject(UniqueName(menuT, (child != null ? child.Name : c.name).Replace("\n", " ").Replace("/", "／")));
                    g.transform.SetParent(menuT, false);
                    if (child != null) BuildUnit(ctx, child, g);
                    else
                    {
                        SetMenuItem(g, c, ctx.Remaps);
                        AttachMotion(ctx, g, c);
                    }
                    if (shell)
                    {
                        if (child != null) MarkSource(g, child.Path, !NeedsShell(ctx, child));
                        else MarkSource(g, LooseKey(u, c), true);
                    }
                    t = g.transform;
                }
                t.SetSiblingIndex(order++);
            }
            if (u.Objects.Count > 0) AddHidden<MARebuildSlot>(go).unitPath = u.Path;
        }

        /// <summary>Expression Parameters の詳細設定 (ビット幅・値の表し方 (符号付きかどうか)・補間の時間) を MA Parameters へ写す。</summary>
        static void CopyAdvancedOptions(VRCExpressionParameters.Parameter e, Dictionary<string, MARebuildBits.Choice> bits, ref ParameterConfig cfg)
        {
#if REFRAME_MAR_VRCSDK_3_10_6_OR_NEWER && REFRAME_MAR_MA_1_19_OR_NEWER
            if (e.valueType == VRCExpressionParameters.ValueType.Bool) return;
            int width = e.bitWidth;
            var flipped = e.flippedRepresentation;
            if (bits != null && bits.TryGetValue(e.name, out var b))
            {
                width = b.BitWidth;
                flipped = b.Flipped;
            }
            cfg.bitWidth = width;
            cfg.representation = !flipped ? ParameterRepresentation.Default
                : e.valueType == VRCExpressionParameters.ValueType.Float ? ParameterRepresentation.Unsigned : ParameterRepresentation.Signed;
            cfg.useCustomLerpDuration = e.useCustomLerpDuration;
            cfg.customLerpDuration = e.customLerpDuration;
#endif
        }

        static string UniqueName(Transform parent, string name)
        {
            var n = name;
            while (parent.Find(n) != null) n += " (MA)";
            return n;
        }

        static void SetMenuItem(GameObject g, VRCExpressionsMenu.Control c, Dictionary<string, ValueRemap> scales)
        {
            var mi = g.AddComponent<ModularAvatarMenuItem>();
            mi.Control = new VRCExpressionsMenu.Control
            {
                name = c.name,
                icon = c.icon,
                type = c.type,
                parameter = c.parameter != null ? new VRCExpressionsMenu.Control.Parameter { name = c.parameter.name } : null,
                value = Scaled(scales, c.parameter?.name, c.value),
                style = c.style,
                subMenu = c.subMenu,
                subParameters = c.subParameters?.Select(p => p != null ? new VRCExpressionsMenu.Control.Parameter { name = p.name } : null).ToArray(),
                labels = c.labels?.Select(l => new VRCExpressionsMenu.Control.Label { name = l.name, icon = l.icon }).ToArray(),
            };
            mi.MenuSource = SubmenuSource.MenuAsset;
            mi.label = c.name;
        }

        /// <summary>最初オフにする物 1 つ: パス・型 (GameObject ならその表示、ほかはそのコンポーネントの有効)・切り替える部品。</summary>
        internal struct DefaultOffTarget
        {
            public string Path;
            public Type Type;
            public string Unit;
        }

        /// <summary>部品の外にあって、その部品のアニメーションだけがオン・オフする物 (元のプレハブでオン) を探す。</summary>
        internal static List<DefaultOffTarget> ComputeDefaultOff(MARebuildAvatarDef def, MARebuildPlan plan, GameObject prefab,
            AnimatorController fx, VRCAvatarDescriptor desc, StringBuilder log)
        {
            bool IsToggle(EditorCurveBinding b) =>
                (b.type == typeof(GameObject) && b.propertyName == "m_IsActive") ||
                (b.type != typeof(GameObject) && b.propertyName == "m_Enabled");
            string Key(EditorCurveBinding b) => b.path + "|" + b.type.AssemblyQualifiedName;
            var writers = new Dictionary<string, HashSet<string>>();
            var values = new Dictionary<string, HashSet<bool>>();
            var bindings = new Dictionary<string, EditorCurveBinding>();
            void Add(string who, IEnumerable<AnimationClip> clips)
            {
                foreach (var c in clips.Where(c => c != null).Distinct())
                foreach (var b in AnimationUtility.GetCurveBindings(c).Where(IsToggle))
                {
                    var k = Key(b);
                    if (!writers.TryGetValue(k, out var w)) writers[k] = w = new HashSet<string>();
                    w.Add(who);
                    if (!values.TryGetValue(k, out var v)) values[k] = v = new HashSet<bool>();
                    foreach (var key in AnimationUtility.GetEditorCurve(c, b).keys) v.Add(key.value >= 0.5f);
                    bindings[k] = b;
                }
            }
            AnimatorControllerLayer Layer(string name) => fx.layers.FirstOrDefault(l => l.name == name);
            foreach (var u in plan.AllUnits)
            {
                Add(u.Path, u.Branches.SelectMany(MARebuildAnim.ClipsIn));
                foreach (var l in u.Layers)
                {
                    var layer = Layer(l);
                    if (layer != null) Add(u.Path, MARebuildAnim.ClipsIn(layer.stateMachine));
                }
            }
            Add("(共通)", plan.CommonBranches.SelectMany(MARebuildAnim.ClipsIn));
            foreach (var l in plan.BaseLayers)
            {
                var layer = Layer(l);
                if (layer != null) Add("(土台の FX)", MARebuildAnim.ClipsIn(layer.stateMachine));
            }
            foreach (var pl in desc.baseAnimationLayers.Concat(desc.specialAnimationLayers))
                if (!pl.isDefault && pl.animatorController is AnimatorController c && c != fx)
                    foreach (var layer in c.layers)
                        Add("(" + pl.type + ")", MARebuildAnim.ClipsIn(layer.stateMachine));

            bool Under(string p, string root) => p == root || p.StartsWith(root + "/");
            var res = new List<DefaultOffTarget>();
            foreach (var kv in writers)
            {
                if (kv.Value.Count != 1 || kv.Value.First().StartsWith("(")) continue;
                if (values[kv.Key].Count != 2) continue;
                var b = bindings[kv.Key];
                var mu = plan.MovedUnitOf(b.path);
                if (mu != null && Under(mu, kv.Value.First())) continue;
                if (def.KeepDefaultOn.Any(k => Under(b.path, k)))
                {
                    log.AppendLine("・最初オフにしない (指定): " + b.path + " " + b.type.Name);
                    continue;
                }
                if (!AnimationUtility.GetFloatValue(prefab, b, out var now) || now < 0.5f) continue;
                var unit = kv.Value.First();
                var parentOff = false;
                var tr = prefab.transform.Find(b.path);
                for (var p = tr != null ? (b.type == typeof(GameObject) ? tr.parent : tr) : null; p != null && p != prefab.transform; p = p.parent)
                {
                    if (p.gameObject.activeSelf) continue;
                    var pk = AnimationUtility.CalculateTransformPath(p, prefab.transform) + "|" + typeof(GameObject).AssemblyQualifiedName;
                    if (!writers.TryGetValue(pk, out var pw) || pw.All(x => x == unit))
                    {
                        parentOff = true;
                        break;
                    }
                }
                if (parentOff) continue;
                res.Add(new DefaultOffTarget { Path = b.path, Type = b.type, Unit = unit });
            }
            return res.OrderBy(t => t.Unit).ThenBy(t => t.Path).ToList();
        }

        /// <summary>元のパスの物を Variant の中で探す。</summary>
        internal static Transform FindOriginal(GameObject root, string path)
        {
            if (string.IsNullOrEmpty(path)) return root.transform;
            Transform best = null;
            string bestPath = null;
            foreach (var h in root.GetComponentsInChildren<MARebuildHome>(true))
            {
                var hp = (string.IsNullOrEmpty(h.parentPath) ? "" : h.parentPath + "/") + h.objectName;
                if (!(path == hp || path.StartsWith(hp + "/")) || (bestPath != null && hp.Length <= bestPath.Length)) continue;
                best = h.transform;
                bestPath = hp;
            }
            if (best == null) return root.transform.Find(path);
            return path == bestPath ? best : best.Find(path.Substring(bestPath.Length + 1));
        }

        static void ApplyDefaultOff(GameObject root, List<DefaultOffTarget> targets, StringBuilder log)
        {
            foreach (var t in targets)
            {
                var tr = FindOriginal(root, t.Path);
                if (tr == null)
                {
                    log.AppendLine("・最初オフにする物が見つからない: " + t.Path);
                    continue;
                }
                Object target = t.Type == typeof(GameObject) ? (Object)tr.gameObject : tr.GetComponent(t.Type);
                var so = target != null ? new SerializedObject(target) : null;
                var prop = so?.FindProperty(t.Type == typeof(GameObject) ? "m_IsActive" : "m_Enabled");
                if (prop == null)
                {
                    log.AppendLine("・最初オフにできない: " + t.Path + " " + t.Type.Name);
                    continue;
                }
                prop.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
                log.AppendLine("・最初オフ: " + t.Path + " " + (t.Type == typeof(GameObject) ? "(表示)" : t.Type.Name) + " ← " + t.Unit);
            }
        }

        /// <summary>いちばん上のメニューの並びを元のメニューの順に固定する。</summary>
        static void ApplyMenuOrder(MARebuildAvatarDef def, GameObject root, List<MenuNode> menuTree, StringBuilder log)
        {
            var targetType = typeof(ModularAvatarMenuInstaller).Assembly.GetType("nadena.dev.modular_avatar.core.ModularAvatarMenuInstallTarget");
            if (targetType == null)
            {
                log.AppendLine("・MA Menu Install Target が見つからないので、メニューの並びは固定しない");
                return;
            }
            var holder = root.transform.Find(def.MenuOrderName);
            if (holder != null) Object.DestroyImmediate(holder.gameObject);
            var go = new GameObject(def.MenuOrderName);
            go.transform.SetParent(root.transform, false);
            var first = root.transform.Cast<Transform>().FirstOrDefault(t =>
                t.GetComponent<MARebuildMenuSource>() != null || t.GetComponent<ModularAvatarMenuInstaller>() != null);
            if (first != null) go.transform.SetSiblingIndex(first.GetSiblingIndex());
            go.AddComponent<ModularAvatarMenuInstaller>();
            go.AddComponent<ModularAvatarMenuGroup>();
            go.AddComponent<MARebuildMenuOrder>();
            var installers = new Dictionary<string, ModularAvatarMenuInstaller>();
            foreach (var s in root.GetComponentsInChildren<MARebuildMenuSource>(true))
            {
                var inst = s.GetComponent<ModularAvatarMenuInstaller>();
                if (inst != null && !installers.ContainsKey(s.key)) installers[s.key] = inst;
            }
            int anchors = 0, shells = 0;
            var missing = new List<string>();
            void Build(Transform parent, MenuNode n)
            {
                var t = new GameObject(UniqueName(parent, n.Name.Replace("\n", " ").Replace("/", "／")));
                t.transform.SetParent(parent, false);
                if (n.Shell != null)
                {
                    var mi = t.AddComponent<ModularAvatarMenuItem>();
                    mi.Control = new VRCExpressionsMenu.Control
                    {
                        name = n.Shell.name, icon = n.Shell.icon, type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                        parameter = n.Shell.parameter != null ? new VRCExpressionsMenu.Control.Parameter { name = n.Shell.parameter.name } : null,
                        value = n.ShellValue,
                    };
                    mi.MenuSource = SubmenuSource.Children;
                    mi.label = n.Shell.name;
                    AddHidden<MARebuildMenuTarget>(t).partName = n.Key;
                    shells++;
                    foreach (var c in n.Children) Build(t.transform, c);
                    return;
                }
                if (!installers.TryGetValue(n.Key, out var installer))
                {
                    missing.Add(n.Key);
                    Object.DestroyImmediate(t);
                    return;
                }
                var target = t.AddComponent(targetType);
                var so = new SerializedObject(target);
                so.FindProperty("installer").objectReferenceValue = installer;
                so.ApplyModifiedPropertiesWithoutUndo();
                AddHidden<MARebuildMenuTarget>(t).partName = n.Key;
                anchors++;
            }
            foreach (var n in menuTree) Build(go.transform, n);
            log.AppendLine("メニューの並び: " + def.MenuOrderName + " に目印 " + anchors + " 個・殻のサブメニュー " + shells + " 個 (元のメニューの木)");
            if (missing.Count > 0) log.AppendLine("・インストーラーが無い目印: " + string.Join(", ", missing));
            var unused = installers.Keys.Except(Flatten(menuTree).Select(n => n.Key)).ToList();
            if (unused.Count > 0) log.AppendLine("・目印の無いインストーラー (いちばん上に入る): " + string.Join(", ", unused));
        }

        static IEnumerable<MenuNode> Flatten(IEnumerable<MenuNode> nodes) =>
            nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));

        static void FillVariant(MARebuildAvatarDef def, string variantPath, MARebuildPlan plan, VRCExpressionParameters ep,
            VRCExpressionsMenu menu, string baseFxPath, string baseGesturePath, string baseActionPath, string baseBasePath, List<string> parts,
            List<string> homedParts, List<MenuNode> menuTree, List<DefaultOffTarget> defaultOff, StringBuilder log, string sharedPartPath = null,
            VRCExpressionParameters emptyEp = null)
        {
            var root = PrefabUtility.LoadPrefabContents(variantPath);
            try
            {
                var desc = root.GetComponent<VRCAvatarDescriptor>();
                if (desc.expressionsMenu == menu)
                {
                    log.AppendLine("variant: " + variantPath + " (部品が既にあるので触らない)");
                    return;
                }
                var layers = desc.baseAnimationLayers;
                var fxIndex = Array.FindIndex(layers, l => l.type == VRCAvatarDescriptor.AnimLayerType.FX);
                layers[fxIndex].animatorController = AssetDatabase.LoadAssetAtPath<AnimatorController>(baseFxPath);
                layers[fxIndex].isDefault = false;
                var baseInShared = def.BaseInShared && sharedPartPath != null;
                if (baseInShared)
                {
                    baseFxPath = baseGesturePath = baseActionPath = baseBasePath = null;
                    for (var i = 0; i < layers.Length; i++) { layers[i].isDefault = true; layers[i].animatorController = null; }
                }
                void SetLayer(VRCAvatarDescriptor.AnimLayerType type, string path)
                {
                    if (path == null) return;
                    var i = Array.FindIndex(layers, l => l.type == type);
                    if (i < 0) return;
                    layers[i].animatorController = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                    layers[i].isDefault = false;
                }
                SetLayer(VRCAvatarDescriptor.AnimLayerType.Gesture, baseGesturePath);
                SetLayer(VRCAvatarDescriptor.AnimLayerType.Action, baseActionPath);
                SetLayer(VRCAvatarDescriptor.AnimLayerType.Base, baseBasePath);
                desc.baseAnimationLayers = layers;
                desc.customizeAnimationLayers = true;
                desc.customExpressions = true;
                desc.expressionParameters = baseInShared ? emptyEp : ep;
                desc.expressionsMenu = menu;

                foreach (var partPath in parts)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(partPath);
                    var placed = root.transform.Cast<Transform>().Any(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset);
                    if (placed) continue;
                    var name = UniqueName(root.transform, asset.name);
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform);
                    inst.name = name;
                    log.AppendLine("空プレハブを Variant に置いた: " + asset.name);
                }
                foreach (var partPath in homedParts)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(partPath);
                    foreach (var t in root.transform.Cast<Transform>().Where(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset).ToList())
                    {
                        Object.DestroyImmediate(t.gameObject);
                        log.AppendLine("アバター直下から外した (別の大項目の中に入れた): " + asset.name);
                    }
                }
                ApplyMenuOrder(def, root, menuTree, log);
                if (sharedPartPath != null && def.KeepAtRoot != null && def.KeepAtRoot.Length > 0)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(sharedPartPath);
                    var sp = root.transform.Cast<Transform>().FirstOrDefault(t => PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == asset);
                    var last = root.transform.Cast<Transform>().Where(t => def.KeepAtRoot.Contains(t.name)).OrderBy(t => t.GetSiblingIndex()).LastOrDefault();
                    if (sp != null && last != null)
                    {
                        sp.name = asset.name;
                        sp.SetSiblingIndex(sp.GetSiblingIndex() < last.GetSiblingIndex() ? last.GetSiblingIndex() : last.GetSiblingIndex() + 1);
                    }
                }
                foreach (var p in def.DropObjects)
                {
                    var t = root.transform.Find(p);
                    if (t == null) { log.AppendLine("・消す物 " + p + " が無い"); continue; }
                    if (t.GetComponentsInChildren<Component>(true).Any(c => !(c is Transform))) { log.AppendLine("・消す物 " + p + " は中に部品があるので残した"); continue; }
                    Object.DestroyImmediate(t.gameObject);
                    log.AppendLine("使わない空の物を消した: " + p);
                }
                if (def.FoldRelayConstraints) FoldRelayConstraints(root, log);
                var slots = root.GetComponentsInChildren<MARebuildSlot>(true).GroupBy(s => s.unitPath)
                    .ToDictionary(g => g.Key, g => g.First().transform);
                foreach (var p in def.RootObjects ?? new string[0])
                {
                    var t = root.transform.Find(p);
                    var last = root.transform.Cast<Transform>().Where(x => def.KeepAtRoot != null && def.KeepAtRoot.Contains(x.name)).OrderBy(x => x.GetSiblingIndex()).LastOrDefault();
                    if (t == null || last == null) { log.AppendLine("・直下へ出す物 " + p + " が無い"); continue; }
                    var parentPath = p.Contains("/") ? p.Substring(0, p.LastIndexOf('/')) : "";
                    var sib = t.GetSiblingIndex();
                    var lp = t.localPosition; var lr = t.localRotation; var ls = t.localScale;
                    var copy = Object.Instantiate(t.gameObject, root.transform);
                    copy.name = t.name;
                    copy.transform.SetPositionAndRotation(t.position, t.rotation);
                    copy.transform.localScale = t.lossyScale;
                    var home = AddHidden<MARebuildHome>(copy);
                    home.parentPath = parentPath; home.siblingIndex = sib; home.objectName = t.name;
                    home.localPosition = lp; home.localRotation = lr; home.localScale = ls;
                    Object.DestroyImmediate(t.gameObject);
                    copy.transform.SetSiblingIndex(last.GetSiblingIndex() + 1);
                    log.AppendLine("アバター直下へ出した: " + p + " (" + last.name + " のすぐ下)");
                }
                MoveObjects(def, root, plan, slots, log);
                foreach (var old in root.GetComponents<MARebuildRemovedParent>()) Object.DestroyImmediate(old);
                foreach (var t in root.GetComponentsInChildren<Transform>(true).Where(x => x != null && x != root.transform && (def.RemoveIfEmpty ?? new string[0]).Contains(x.name)).ToList())
                {
                    if (t == null || t.childCount > 0) continue;
                    if (t.GetComponents<Component>().Any(c => !(c is Transform) && !(c is MARebuildHome) && !(c is MARebuildSlot))) continue;
                    var mark = AddHidden<MARebuildRemovedParent>(root);
                    var th = t.GetComponent<MARebuildHome>();
                    if (th != null)
                    {
                        mark.path = (string.IsNullOrEmpty(th.parentPath) ? "" : th.parentPath + "/") + th.objectName;
                        mark.siblingIndex = th.siblingIndex; mark.localPosition = th.localPosition; mark.localRotation = th.localRotation; mark.localScale = th.localScale;
                    }
                    else
                    {
                        var names = new List<string>();
                        for (var x = t; x != null && x != root.transform; x = x.parent) names.Insert(0, x.name);
                        mark.path = string.Join("/", names);
                        mark.siblingIndex = t.GetSiblingIndex(); mark.localPosition = t.localPosition; mark.localRotation = t.localRotation; mark.localScale = t.localScale;
                    }
                    log.AppendLine("空になった入れ物を消した: " + mark.path + " (ビルドでは中の物を戻すときに作り直す)");
                    Object.DestroyImmediate(t.gameObject);
                }
                foreach (var h in root.GetComponentsInChildren<MARebuildHome>(true).ToList())
                {
                    if (h == null) continue;
                    var path = (string.IsNullOrEmpty(h.parentPath) ? "" : h.parentPath + "/") + h.objectName;
                    if (!def.RemoveHollowPaths.Contains(path)) continue;
                    if (h.GetComponentsInChildren<Component>(true).Any(c => !(c is Transform) && c != h)) { log.AppendLine("・入れ物 " + path + " は中に物があるので残した"); continue; }
                    var mark = AddHidden<MARebuildRemovedParent>(root);
                    mark.path = path;
                    mark.siblingIndex = h.siblingIndex; mark.localPosition = h.localPosition; mark.localRotation = h.localRotation; mark.localScale = h.localScale;
                    log.AppendLine("空の入れ物を消した: " + path + " (ビルドでは中の物を戻すときに作り直す)");
                    Object.DestroyImmediate(h.gameObject);
                }
                SetLayerOrder(def, root, log);
                ApplyShapes(def, root, log);
                ApplyMeshParts(def, root, log);
                ApplyDefaultOff(root, defaultOff, log);
                PlaceRemoverTool(def, root, log);
                PrefabUtility.SaveAsPrefabAsset(root, variantPath);
                log.AppendLine("variant: " + variantPath + " (部品 " + plan.Units.Count + " 個)");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>中継のコンストレイントをたたむ。</summary>
        static void FoldRelayConstraints(GameObject root, StringBuilder log)
        {
            string PathOf(Transform t)
            {
                var ps = new List<string>();
                while (t != null && t != root.transform) { ps.Add(t.name); t = t.parent; }
                ps.Reverse();
                return string.Join("/", ps);
            }
            var animated = new HashSet<string>();
            var seenMotions = new HashSet<Object>();
            void Clips(Object o)
            {
                if (o == null || !seenMotions.Add(o)) return;
                if (o is RuntimeAnimatorController rc) { foreach (var c in rc.animationClips) Clips(c); return; }
                if (o is BlendTree bt) { foreach (var ch in bt.children) Clips(ch.motion); return; }
                if (o is AnimationClip clip)
                {
                    foreach (var b in AnimationUtility.GetCurveBindings(clip)) animated.Add(b.path);
                    foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip)) animated.Add(b.path);
                }
            }
            var all = root.GetComponentsInChildren<Component>(true).Where(c => c != null).ToList();
            foreach (var c in all)
            {
                if (c is Transform) continue;
                var it = new SerializedObject(c).GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && (it.objectReferenceValue is RuntimeAnimatorController || it.objectReferenceValue is Motion))
                        Clips(it.objectReferenceValue);
            }
            bool Animated(Transform t) { var p = PathOf(t); return animated.Contains(p) || animated.Any(a => a.StartsWith(p + "/")); }

            var only = new Dictionary<Transform, ParentConstraint>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root.transform || t.childCount > 0) continue;
                var cs = t.GetComponents<Component>();
                if (cs.Length != 2 || !(cs[1] is ParentConstraint pc) || Animated(t)) continue;
                only[t] = pc;
            }
            var relay = new Dictionary<Transform, Transform>();
            foreach (var kv in only)
            {
                var pc = kv.Value;
                if (!pc.enabled || !pc.constraintActive || pc.sourceCount != 1 || Mathf.Abs(pc.weight - 1f) > 1e-5f || Mathf.Abs(pc.GetSource(0).weight - 1f) > 1e-5f) continue;
                if (pc.translationAxis != (Axis.X | Axis.Y | Axis.Z) || pc.rotationAxis != (Axis.X | Axis.Y | Axis.Z)) continue;
                if (pc.GetTranslationOffset(0).sqrMagnitude > 1e-10f || pc.GetRotationOffset(0).sqrMagnitude > 1e-8f) continue;
                var src = pc.GetSource(0).sourceTransform;
                if (src == null || src.IsChildOf(kv.Key)) continue;
                relay[kv.Key] = src;
            }
            Transform Final(Transform t) { var seen = new HashSet<Transform>(); while (relay.TryGetValue(t, out var s) && seen.Add(t)) t = s; return t; }

            bool IsFoldableUser(Component c) =>
                (c is IConstraint && !(c is ScaleConstraint)) ||
                (c.GetType().Name.EndsWith("Constraint") && c.GetType().Name != "VRCScaleConstraint" && (c.GetType().Namespace ?? "").StartsWith("VRC"));
            var keep = new HashSet<Transform>();
            var users = new List<(Component c, string prop)>();
            foreach (var c in all)
            {
                if (c is Transform || only.ContainsKey(c.transform)) continue;
                var it = new SerializedObject(c).GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    var rt = it.objectReferenceValue as Transform ?? (it.objectReferenceValue as GameObject)?.transform ?? (it.objectReferenceValue as Component)?.transform;
                    if (rt == null || !only.ContainsKey(rt)) continue;
                    if (relay.ContainsKey(rt) && IsFoldableUser(c) && it.objectReferenceValue is Transform) users.Add((c, it.propertyPath));
                    else keep.Add(rt);
                }
            }
            var refolded = 0;
            foreach (var (c, prop) in users)
            {
                var so = new SerializedObject(c);
                var sp = so.FindProperty(prop);
                var from = (Transform)sp.objectReferenceValue;
                if (keep.Contains(from)) continue;
                sp.objectReferenceValue = Final(from);
                so.ApplyModifiedPropertiesWithoutUndo();
                refolded++;
                log.AppendLine("・中継のコンストレイントをたたむ: " + PathOf(c.transform) + " の " + c.GetType().Name + " → " + PathOf(Final(from)) + " (前は " + PathOf(from) + ")");
            }
            var removed = new List<string>();
            foreach (var t in only.Keys.ToList())
            {
                if (keep.Contains(t)) continue;
                var parent = t.parent;
                removed.Add(PathOf(t));
                Object.DestroyImmediate(t.gameObject);
                while (parent != null && parent != root.transform && parent.childCount == 0 && parent.GetComponents<Component>().Length == 1 && !Animated(parent)
                       && !all.Any(c => c != null && !(c is Transform) && ReferenceEqualsAny(c, parent)))
                {
                    var up = parent.parent;
                    removed.Add(PathOf(parent));
                    Object.DestroyImmediate(parent.gameObject);
                    parent = up;
                }
            }
            if (refolded + removed.Count > 0) log.AppendLine("中継のコンストレイント: 付け替え " + refolded + "・消した物 " + removed.Count + " (" + string.Join(", ", removed) + ")");
        }

        static bool ReferenceEqualsAny(Component c, Transform t)
        {
            var it = new SerializedObject(c).GetIterator();
            while (it.Next(true))
                if (it.propertyType == SerializedPropertyType.ObjectReference && it.objectReferenceValue != null &&
                    (it.objectReferenceValue == t || it.objectReferenceValue == t.gameObject)) return true;
            return false;
        }

        static void MoveObjects(MARebuildAvatarDef def, GameObject root, MARebuildPlan plan, Dictionary<string, Transform> slots, StringBuilder log)
        {
            string PathOf(Transform t)
            {
                var parts = new List<string>();
                while (t != null && t != root.transform)
                {
                    parts.Add(t.name);
                    t = t.parent;
                }
                parts.Reverse();
                return string.Join("/", parts);
            }

            var moves = new List<(string path, Transform orig, Transform slot)>();
            foreach (var (p, unit) in plan.MovedObjects.OrderBy(x => x.obj.Count(ch => ch == '/')).ThenBy(x => x.obj, StringComparer.Ordinal))
            {
                var t = root.transform.Find(p);
                if (t == null || !slots.TryGetValue(unit, out var slot))
                {
                    log.AppendLine("・物 " + p + " を置けなかった (Variant に無い / 置き場が無い)");
                    continue;
                }
                moves.Add((p, t, slot));
            }
            var copies = new Dictionary<string, Transform>();

            var map = new Dictionary<Object, Object>();
            void Map(Transform a, Transform b)
            {
                map[a] = b;
                map[a.gameObject] = b.gameObject;
                var ca = a.GetComponents<Component>();
                var cb = b.GetComponents<Component>();
                for (var i = 0; i < ca.Length && i < cb.Length; i++)
                    if (ca[i] != null && cb[i] != null) map[ca[i]] = cb[i];
                for (var i = 0; i < a.childCount && i < b.childCount; i++) Map(a.GetChild(i), b.GetChild(i));
            }

            foreach (var (path, orig, slot) in moves)
            {
                var info = new
                {
                    parentPath = PathOf(orig.parent), sibling = orig.GetSiblingIndex(), name = orig.name,
                    lp = orig.localPosition, lr = orig.localRotation, ls = orig.localScale,
                    wp = orig.position, wr = orig.rotation, lossy = orig.lossyScale,
                };
                if (def.ObjectsOnPart.Contains(path) && orig.childCount == 0 && slot.GetComponent<Renderer>() == null)
                {
                    map[orig] = slot;
                    map[orig.gameObject] = slot.gameObject;
                    foreach (var c in orig.GetComponents<Component>())
                    {
                        if (c == null || c is Transform) continue;
                        var n = slot.gameObject.AddComponent(c.GetType());
                        EditorUtility.CopySerialized(c, n);
                        map[c] = n;
                    }
                    var on = AddHidden<MARebuildHome>(slot.gameObject);
                    on.onPart = true;
                    var rend = slot.GetComponent<Renderer>();
                    if (!orig.gameObject.activeSelf && rend != null && rend.enabled)
                    {
                        on.hiddenByRenderer = true;
                        rend.enabled = false;
                    }
                    on.parentPath = info.parentPath;
                    on.siblingIndex = info.sibling;
                    on.objectName = info.name;
                    on.localPosition = info.lp;
                    on.localRotation = info.lr;
                    on.localScale = info.ls;
                    copies[path] = slot;
                    log.AppendLine("物 " + path + " は部品 " + slot.name + " そのものに持たせた");
                    continue;
                }
                var copy = Object.Instantiate(orig.gameObject, slot);
                copy.name = info.name;
                copy.transform.SetPositionAndRotation(info.wp, info.wr);
                var pl = slot.lossyScale;
                copy.transform.localScale = new Vector3(
                    pl.x != 0 ? info.lossy.x / pl.x : info.ls.x,
                    pl.y != 0 ? info.lossy.y / pl.y : info.ls.y,
                    pl.z != 0 ? info.lossy.z / pl.z : info.ls.z);
                Map(orig, copy.transform);
                var home = AddHidden<MARebuildHome>(copy);
                home.parentPath = info.parentPath;
                home.siblingIndex = info.sibling;
                home.objectName = info.name;
                home.localPosition = info.lp;
                home.localRotation = info.lr;
                home.localScale = info.ls;
                if (orig.gameObject.activeSelf && !orig.gameObject.activeInHierarchy && slot.gameObject.activeInHierarchy)
                {
                    home.hiddenByParent = true;
                    copy.SetActive(false);
                }
                copies[path] = copy.transform;
            }
            var dups = new List<GameObject>();
            foreach (var (path, _, _) in moves)
            {
                var outer = moves.Select(m => m.path).Where(o => o != path && path.StartsWith(o + "/"))
                    .OrderByDescending(o => o.Length).FirstOrDefault();
                if (outer == null || !copies.TryGetValue(path, out var mine)) continue;
                var dup = copies[outer].Find(path.Substring(outer.Length + 1));
                if (dup == null) continue;
                Map(dup, mine);
                dups.Add(dup.gameObject);
            }

            var origSet = new HashSet<Transform>(moves.SelectMany(m => m.orig.GetComponentsInChildren<Transform>(true)));
            var dupSet = new HashSet<Transform>(dups.SelectMany(d => d.GetComponentsInChildren<Transform>(true)));
            var remapped = 0;
            foreach (var comp in root.GetComponentsInChildren<Component>(true))
            {
                if (comp == null || comp is Transform || origSet.Contains(comp.transform) || dupSet.Contains(comp.transform)) continue;
                var so = new SerializedObject(comp);
                var it = so.GetIterator();
                var changed = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || it.objectReferenceValue == null) continue;
                    if (!map.TryGetValue(it.objectReferenceValue, out var to)) continue;
                    it.objectReferenceValue = to;
                    changed = true;
                    remapped++;
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach (var d in dups) Object.DestroyImmediate(d);
            foreach (var (_, orig, _) in moves)
                if (orig != null) Object.DestroyImmediate(orig.gameObject);
            log.AppendLine("物: " + moves.Count + " 個を部品の下へ (入れ子 " + dups.Count + "・参照の付け替え " + remapped + " か所)");
        }
    }
}
