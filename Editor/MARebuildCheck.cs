using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>点検: 元のプレハブと組み直した Variant をそれぞれビルドして比べる。</summary>
    internal static class MARebuildCheck
    {
        const string Title = "ReFrame MA Rebuild 点検";
        const float Eps = 0.0006f;

        [MenuItem("Tools/ReFrame MA Rebuild/点検 (元と比べる)")]
        static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog(Title, "Play を止めてから回してください。", "OK");
                return;
            }
            var defs = MARebuildAvatars.All.Where(MARebuildGenerator.IsAvatarPresent).ToList();
            if (defs.Count == 0)
            {
                EditorUtility.DisplayDialog(Title, "対応するアバターがプロジェクトにありません。", "OK");
                return;
            }
            var summary = new StringBuilder();
            foreach (var def in defs)
            {
                var r = Run(def, new Options());
                summary.AppendLine(r);
            }
            EditorUtility.DisplayDialog(Title, summary.ToString(), "OK");
        }

        internal sealed class Options
        {
            /// <summary>FX の組み合わせを回す時間の上限 (秒)。</summary>
            public double PairLimitSec = 600;
            public bool Fx = true;
            public bool Pose = true;
            public bool RemoveParts = true;
        }

        /// <summary>1 体分を点検して、1 行の要約を返す (詳細は Logs/ReFrameMARebuild/点検_日時_キー/)。</summary>
        internal static string Run(MARebuildAvatarDef def, Options opt)
        {
            var origPath = MARebuildGuid.PathOf(def.PrefabGuid);
            var maPath = MARebuildGuid.PathOf(def.TemplateVariantGuid);
            if (origPath == null || maPath == null) return def.Label + ": 元のプレハブか Variant が見つからない";
            var outDir = Path.Combine("Logs", "ReFrameMARebuild", "点検_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + def.Key);
            Directory.CreateDirectory(outDir);
            var rep = new Report(outDir);
            rep.Line(def.Label + " の点検 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            rep.Line("元: " + origPath);
            rep.Line("MA: " + maPath);

            var remaps = BuildRemaps(def);
            var prevActive = SceneManager.GetActiveScene();
            var temp = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            temp.name = "_ReFrameMARebuild_点検";
            SceneManager.SetActiveScene(temp);
            var sw = Stopwatch.StartNew();
            try
            {
                var origP = AssetDatabase.LoadAssetAtPath<GameObject>(origPath);
                var maP = AssetDatabase.LoadAssetAtPath<GameObject>(maPath);
                Progress(def, "ビルド", 0.02f);
                var o = Build(origP, "CHK_ORIG", new Vector3(-1, 0, 0), rep, "元");
                var m = Build(maP, "CHK_MA", new Vector3(1, 0, 0), rep, "MA");
                if (o == null || m == null) { rep.Problem("ビルドできなかった"); return rep.Finish(def); }
                var dO = o.GetComponent<VRCAvatarDescriptor>();
                var dM = m.GetComponent<VRCAvatarDescriptor>();

                Progress(def, "メニュー・パラメーター・階層", 0.1f);
                CompareMenu(dO, dM, remaps, rep);
                CompareEp(dO, dM, remaps, rep);
                CompareHierarchy(o, m, rep);

                Progress(def, "アニメーター", 0.15f);
                foreach (var ty in new[] { VRCAvatarDescriptor.AnimLayerType.Base, VRCAvatarDescriptor.AnimLayerType.Additive, VRCAvatarDescriptor.AnimLayerType.Gesture, VRCAvatarDescriptor.AnimLayerType.Action })
                    CompareControllerText(dO, dM, ty, remaps, rep, def.DropParameters);
                CheckConditionTypes(dM, rep);

                if (opt.Pose)
                {
                    Progress(def, "姿勢 (自分の側・ほかの人の側)", 0.2f);
                    ComparePoses(def, o, m, dO, dM, rep);
                }
                if (opt.Fx)
                    CompareFx(def, o, m, dO, dM, remaps, opt, rep);

                Object.DestroyImmediate(o);
                Object.DestroyImmediate(m);

                if (opt.RemoveParts)
                {
                    Progress(def, "部品を外したビルド", 0.9f);
                    RemovePartsTest(def, maP, rep);
                }
            }
            catch (Exception e)
            {
                rep.Problem("点検の途中で止まった: " + e.Message);
                rep.Line(e.ToString());
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                if (prevActive.IsValid()) SceneManager.SetActiveScene(prevActive);
                EditorSceneManager.CloseScene(temp, true);
            }
            rep.Line("所要 " + (sw.ElapsedMilliseconds / 1000.0).ToString("F0") + " 秒");
            return rep.Finish(def);
        }

        /// <summary>進み具合を外から見る用のファイル。</summary>
        internal static readonly string ProgressFile = Path.Combine("Logs", "ReFrameMARebuild", "点検_進み具合.txt");

        static void Progress(MARebuildAvatarDef def, string what, float p)
        {
            EditorUtility.DisplayProgressBar(Title, def.Label + ": " + what, p);
            ProgressLine(def.Label + ": " + what + " " + (p * 100).ToString("F0") + "%");
        }

        static void ProgressLine(string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ProgressFile));
                File.AppendAllText(ProgressFile, DateTime.Now.ToString("HH:mm:ss") + " " + text + "\n", new UTF8Encoding(false));
            }
            catch (IOException) { }
        }

        sealed class Report
        {
            readonly string _dir;
            readonly StringBuilder _sb = new StringBuilder();
            public int Problems, Expected;
            public Report(string dir) { _dir = dir; }
            public void Line(string s) => _sb.AppendLine(s);
            public void Problem(string s) { Problems++; _sb.AppendLine("【要確認】" + s); }
            public void Ok(string s) => _sb.AppendLine("  ○ " + s);
            public void File(string name, IEnumerable<string> lines) => System.IO.File.WriteAllLines(Path.Combine(_dir, name), lines);
            public string Finish(MARebuildAvatarDef def)
            {
                var head = def.Label + ": 要確認 " + Problems + " / 想定どおりの差 " + Expected + " (" + _dir + ")";
                System.IO.File.WriteAllText(Path.Combine(_dir, "点検.txt"), head + "\n\n" + _sb);
                Debug.Log("[ReFrame MA Rebuild] " + head + "\n" + _sb);
                return head;
            }
        }

        static GameObject Build(GameObject prefab, string name, Vector3 pos, Report rep, string label)
        {
            var go = (GameObject)Object.Instantiate(prefab);
            go.name = name;
            go.transform.position = pos;
            var errs = new List<string>();
            Application.LogCallback cb = (c, st, t) => { if (t == LogType.Error || t == LogType.Exception) errs.Add(t + ": " + c); };
            Application.logMessageReceived += cb;
            try { AvatarProcessor.ProcessAvatar(go); }
            catch (Exception e) { errs.Add(e.ToString()); }
            finally { Application.logMessageReceived -= cb; }
            var maLeft = go.GetComponentsInChildren<Component>(true).Count(c => c != null && (c.GetType().Namespace ?? "").StartsWith("nadena.dev.modular_avatar"));
            if (errs.Count > 0) rep.Problem(label + " のビルドでエラー " + errs.Count);
            foreach (var e in errs.Take(20)) rep.Line("    " + (e.Length > 400 ? e.Substring(0, 400) : e));
            if (maLeft > 0) rep.Problem(label + " のビルド後に MA の部品が " + maLeft + " 個残った");
            else rep.Ok(label + " のビルド: エラー " + errs.Count + "・MA の残り 0");
            return go.GetComponent<VRCAvatarDescriptor>() != null ? go : null;
        }

        static Dictionary<string, float> BuildRemaps(MARebuildAvatarDef def)
        {
            var d = new Dictionary<string, float>();
            foreach (var r in def.PoseRemaps ?? new PoseRemap[0])
            {
                d[r.Local] = r.Scale;
                d[r.Synced] = r.Scale;
            }
            return d;
        }

        static bool SameValue(string param, float orig, float ma, Dictionary<string, float> remaps, out bool expected)
        {
            expected = false;
            if (Math.Abs(orig - ma) < 1e-5f) return true;
            if (param != null && remaps.TryGetValue(param, out var s) && Math.Abs(orig * s - ma) < 1e-4f) { expected = true; return true; }
            return false;
        }

        static void Diff(List<string> a, List<string> b, string label, Report rep, int show = 30)
        {
            var cnt = new Dictionary<string, int>();
            foreach (var s in a) { cnt.TryGetValue(s, out var v); cnt[s] = v + 1; }
            var onlyB = new List<string>();
            foreach (var s in b) { if (cnt.TryGetValue(s, out var v) && v > 0) cnt[s] = v - 1; else onlyB.Add(s); }
            var onlyA = cnt.SelectMany(kv => Enumerable.Repeat(kv.Key, kv.Value)).ToList();
            if (onlyA.Count + onlyB.Count == 0) { rep.Ok(label + ": " + a.Count + " 件一致"); return; }
            rep.Problem(label + ": 元 " + a.Count + " / MA " + b.Count + " / 元だけ " + onlyA.Count + " / MA だけ " + onlyB.Count);
            foreach (var s in onlyA.Take(show)) rep.Line("    元だけ  " + s);
            foreach (var s in onlyB.Take(show)) rep.Line("    MA だけ " + s);
        }

        struct MenuRow { public string Path, Type, Param, Sub, Labels, Icon; public float Value; }

        static void Flat(VRCExpressionsMenu menu, string path, int depth, List<MenuRow> list)
        {
            if (menu == null || depth > 12) return;
            foreach (var c in menu.controls)
            {
                list.Add(new MenuRow
                {
                    Path = path + "/" + c.name,
                    Type = c.type.ToString(),
                    Param = c.parameter != null ? c.parameter.name : "",
                    Value = c.value,
                    Sub = c.subParameters != null ? string.Join(",", c.subParameters.Select(s => s != null ? s.name : "")) : "",
                    Labels = c.labels != null ? string.Join(",", c.labels.Select(l => l.name + ":" + (l.icon != null ? l.icon.name : ""))) : "",
                    Icon = c.icon != null ? c.icon.name : "",
                });
                if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu) Flat(c.subMenu, path + "/" + c.name, depth + 1, list);
            }
        }

        static void CompareMenu(VRCAvatarDescriptor dO, VRCAvatarDescriptor dM, Dictionary<string, float> remaps, Report rep)
        {
            var a = new List<MenuRow>(); Flat(dO.expressionsMenu, "", 0, a);
            var b = new List<MenuRow>(); Flat(dM.expressionsMenu, "", 0, b);
            int expected = 0;
            for (int i = 0; i < b.Count; i++)
            {
                var r = b[i];
                if (remaps.TryGetValue(r.Param, out var s) && s != 0f)
                {
                    var back = r.Value / s;
                    var same = a.Any(x => x.Path == r.Path && x.Param == r.Param && Math.Abs(x.Value - back) < 1e-4f);
                    if (same && Math.Abs(back - r.Value) > 1e-5f) { r.Value = back; b[i] = r; expected++; }
                }
            }
            Func<MenuRow, string> key = r => r.Path + " | " + r.Type + " | " + r.Param + " | " + r.Value.ToString("R") + " | " + r.Sub + " | " + r.Labels + " | icon=" + r.Icon;
            var la = a.Select(key).ToList(); var lb = b.Select(key).ToList();
            Diff(la, lb, "メニュー", rep);
            int order = 0; for (int i = 0; i < Math.Min(la.Count, lb.Count); i++) if (la[i] == lb[i]) order++;
            if (order == la.Count && la.Count == lb.Count) rep.Ok("メニューの並び: 全部一致");
            else rep.Problem("メニューの並び: 一致 " + order + " / " + la.Count);
            if (expected > 0) { rep.Expected += expected; rep.Line("  ・姿勢の刻みで値を掛け直した項目 " + expected + " (想定どおり、元の値に戻して比べた)"); }
            rep.File("menu_orig.txt", la); rep.File("menu_ma.txt", lb);
        }

        static void CompareEp(VRCAvatarDescriptor dO, VRCAvatarDescriptor dM, Dictionary<string, float> remaps, Report rep)
        {
            int expected = 0;
            List<string> L(VRCExpressionParameters ep, bool ma)
            {
                var l = new List<string>();
                if (ep == null) return l;
                foreach (var p in ep.parameters)
                {
                    if (p == null || string.IsNullOrEmpty(p.name)) continue;
                    var def = p.defaultValue;
                    if (ma && remaps.TryGetValue(p.name, out var s) && s != 0f && Math.Abs(def) > 1e-6f) { def /= s; expected++; }
                    l.Add(p.name + " | " + p.valueType + " | 既定 " + Math.Round(def, 4).ToString("R") + " | 保存 " + p.saved + " | 同期 " + p.networkSynced);
                }
                l.Sort(StringComparer.Ordinal);
                return l;
            }
            var a = L(dO.expressionParameters, false); var b = L(dM.expressionParameters, true);
            Diff(a, b, "EP (名前・型・既定・保存・同期)", rep);
            rep.Line("  ・同期の使用量 元 " + dO.expressionParameters.CalcTotalCost() + " / MA " + dM.expressionParameters.CalcTotalCost() + " ビット");
            if (expected > 0) { rep.Expected += expected; rep.Line("  ・姿勢の刻みで既定を掛け直した EP " + expected + " (想定どおり)"); }
            rep.File("ep_orig.txt", a); rep.File("ep_ma.txt", b);
        }

        static void Walk(Transform t, string path, int mode, List<string> list)
        {
            foreach (Transform ch in t)
            {
                var p = path == "" ? ch.name : path + "/" + ch.name;
                var s = p;
                if (mode >= 1) s += " | " + (ch.gameObject.activeSelf ? "on" : "off");
                if (mode >= 2) s += " | " + string.Join(",", ch.GetComponents<Component>().Select(c => c == null ? "null" : c.GetType().Name).OrderBy(x => x, StringComparer.Ordinal));
                list.Add(s);
                Walk(ch, p, mode, list);
            }
        }

        static void CompareHierarchy(GameObject o, GameObject m, Report rep)
        {
            for (int mode = 0; mode < 3; mode++)
            {
                var a = new List<string>(); Walk(o.transform, "", mode, a);
                var b = new List<string>(); Walk(m.transform, "", mode, b);
                Diff(a, b, mode == 0 ? "階層 (パス)" : mode == 1 ? "階層 (パス + 表示)" : "階層 (パス + 表示 + コンポーネント)", rep, 20);
                if (mode == 2) { rep.File("hier_orig.txt", a); rep.File("hier_ma.txt", b); }
            }
        }

        /// <summary>遷移の条件の書き方とパラメーターの型が合わない所を探す。</summary>
        static void CheckConditionTypes(VRCAvatarDescriptor d, Report rep)
        {
            int n = 0, bad = 0;
            foreach (var l in d.baseAnimationLayers)
            {
                if (!(l.animatorController is AnimatorController ac)) continue;
                var types = ac.parameters.GroupBy(p => p.name).ToDictionary(g => g.Key, g => g.First().type);
                foreach (var y in ac.layers)
                {
                    var sms = new List<AnimatorStateMachine> { y.stateMachine };
                    while (sms.Count > 0)
                    {
                        var sm = sms[0]; sms.RemoveAt(0); if (sm == null) continue;
                        var trs = new List<AnimatorTransitionBase>(sm.anyStateTransitions); trs.AddRange(sm.entryTransitions);
                        foreach (var cs in sm.states) trs.AddRange(cs.state.transitions);
                        foreach (var csm in sm.stateMachines) { sms.Add(csm.stateMachine); trs.AddRange(sm.GetStateMachineTransitions(csm.stateMachine)); }
                        foreach (var c in trs.SelectMany(t => t.conditions))
                        {
                            n++;
                            var onOff = c.mode == AnimatorConditionMode.If || c.mode == AnimatorConditionMode.IfNot;
                            var order = c.mode == AnimatorConditionMode.Greater || c.mode == AnimatorConditionMode.Less;
                            var has = types.TryGetValue(c.parameter, out var ty);
                            var ok = has && (ty == AnimatorControllerParameterType.Float ? order : ty == AnimatorControllerParameterType.Int ? !onOff : onOff);
                            if (ok) continue;
                            if (bad++ < 10) rep.Problem("条件と型が合わない: " + l.type + "/" + y.name + " " + c.parameter + " (" + (has ? ty.ToString() : "未宣言") + ") " + c.mode + " " + c.threshold);
                        }
                    }
                }
            }
            if (bad == 0) rep.Ok("条件と型: " + n + " 個とも合っている");
            else rep.Problem("条件と型が合わない所: " + bad + " / " + n);
        }

        static AnimatorController Ctrl(VRCAvatarDescriptor d, VRCAvatarDescriptor.AnimLayerType ty)
        {
            foreach (var l in d.baseAnimationLayers) if (l.type == ty && !l.isDefault) return l.animatorController as AnimatorController;
            return null;
        }

        static string ClipSig(AnimationClip clip)
        {
            var bs = AnimationUtility.GetCurveBindings(clip);
            double h = 0; int keys = 0;
            foreach (var b in bs)
            {
                var cv = AnimationUtility.GetEditorCurve(clip, b);
                if (cv == null) continue;
                keys += cv.length;
                foreach (var kf in cv.keys) h += kf.value * 0.37 + kf.time * 1.3;
                h += (b.path + b.propertyName).Length;
            }
            return clip.name + " len=" + clip.length.ToString("F3") + " loop=" + clip.isLooping + " b=" + bs.Length + " ob=" + AnimationUtility.GetObjectReferenceCurveBindings(clip).Length + " k=" + keys + " h=" + h.ToString("F3");
        }

        static string MotionDesc(Motion mo, Dictionary<string, float> remaps)
        {
            if (mo == null) return "null";
            if (mo is AnimationClip clip) return ClipSig(clip);
            if (!(mo is BlendTree bt)) return mo.GetType().Name;
            remaps.TryGetValue(bt.blendParameter ?? "", out var s);
            var sb = new StringBuilder("BT(" + bt.blendType + " p=" + bt.blendParameter + "," + bt.blendParameterY + " [");
            foreach (var ch in bt.children)
            {
                var th = ch.threshold;
                if (s != 0f) th = (float)Math.Round(th / s, 4);
                sb.Append("{" + MotionDesc(ch.motion, remaps) + " th=" + th.ToString("R") + " pos=" + ch.position + " ts=" + ch.timeScale + " dp=" + ch.directBlendParameter + " mir=" + ch.mirror + "}");
            }
            return sb.Append("])").ToString();
        }

        /// <summary>わざと消したパラメーター (def.DropParameters)。</summary>
        static readonly HashSet<string> DroppedInOrig = new HashSet<string>();

        static string DumpCtrl(AnimatorController ac, VRCAvatarDescriptor d, Dictionary<string, float> remaps)
        {
            if (ac == null) return "null";
            var sb = new StringBuilder();
            foreach (var p in ac.parameters.Where(p => !DroppedInOrig.Contains(p.name))) sb.AppendLine("P " + p.name + " " + p.type + " " + p.defaultFloat + "/" + p.defaultInt + "/" + p.defaultBool);
            foreach (var L in ac.layers)
            {
                var pre = "L[" + L.name + "] ";
                sb.AppendLine(pre + "w=" + L.defaultWeight + " blend=" + L.blendingMode + " mask=" + (L.avatarMask != null ? L.avatarMask.name : "") + " ik=" + L.iKPass + " sync=" + L.syncedLayerIndex);
                var stack = new List<KeyValuePair<string, AnimatorStateMachine>> { new KeyValuePair<string, AnimatorStateMachine>(L.name, L.stateMachine) };
                while (stack.Count > 0)
                {
                    var kv = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
                    var sm = kv.Value; var sp = kv.Key;
                    if (sm == null) continue;
                    sb.AppendLine(pre + "SM " + sp + " default=" + (sm.defaultState != null ? sm.defaultState.name : ""));
                    string Tr(AnimatorTransitionBase t)
                    {
                        var s = "-> " + (t.destinationState != null ? "S:" + t.destinationState.name : t.destinationStateMachine != null ? "SM:" + t.destinationStateMachine.name : t.isExit ? "EXIT" : "?");
                        s += " mute=" + t.mute + " solo=" + t.solo;
                        if (t is AnimatorStateTransition st) s += " ext=" + st.hasExitTime + ":" + st.exitTime.ToString("R") + " dur=" + st.duration.ToString("R") + " fix=" + st.hasFixedDuration + " off=" + st.offset + " int=" + st.interruptionSource + " ord=" + st.orderedInterruption + " self=" + st.canTransitionToSelf;
                        foreach (var c in t.conditions)
                        {
                            var th = c.threshold;
                            if (remaps.TryGetValue(c.parameter, out var sc) && sc != 0f) th = (float)Math.Round(th / sc / 0.01) * 0.01f;
                            s += " [" + c.parameter + " " + c.mode + " " + th.ToString("R") + "]";
                        }
                        return s;
                    }
                    int ti = 0;
                    foreach (var t in sm.anyStateTransitions) sb.AppendLine(pre + sp + " ANY #" + (ti++) + " " + Tr(t));
                    ti = 0;
                    foreach (var t in sm.entryTransitions) sb.AppendLine(pre + sp + " ENTRY #" + (ti++) + " " + Tr(t));
                    foreach (var cs in sm.states)
                    {
                        var s = cs.state;
                        sb.AppendLine(pre + sp + " S:" + s.name + " motion=" + MotionDesc(s.motion, remaps) + " spd=" + s.speed + (s.speedParameterActive ? "*" + s.speedParameter : "") + " wd=" + s.writeDefaultValues + " tag=" + s.tag + " mir=" + s.mirror + (s.timeParameterActive ? " time=" + s.timeParameter : "") + " co=" + s.cycleOffset);
                        foreach (var b in s.behaviours) sb.AppendLine(pre + sp + " S:" + s.name + " B " + b.GetType().Name + " " + BehaviourText(b, d, remaps));
                        ti = 0;
                        foreach (var t in s.transitions) sb.AppendLine(pre + sp + " S:" + s.name + " #" + (ti++) + " " + Tr(t));
                    }
                    foreach (var csm in sm.stateMachines)
                    {
                        ti = 0;
                        foreach (var t in sm.GetStateMachineTransitions(csm.stateMachine)) sb.AppendLine(pre + sp + " SMT:" + csm.stateMachine.name + " #" + (ti++) + " " + Tr(t));
                        stack.Add(new KeyValuePair<string, AnimatorStateMachine>(sp + "/" + csm.stateMachine.name, csm.stateMachine));
                    }
                }
            }
            return sb.ToString();
        }

        static string BehaviourText(StateMachineBehaviour b, VRCAvatarDescriptor d, Dictionary<string, float> remaps)
        {
            if (b is VRCAvatarParameterDriver drv)
            {
                var parts = drv.parameters.Where(p => !DroppedInOrig.Contains(p.name)).Select(p =>
                {
                    var v = p.value; var mn = p.valueMin; var mx = p.valueMax;
                    if (remaps.TryGetValue(p.name ?? "", out var s) && s != 0f) { v /= s; mn /= s; mx /= s; }
                    return p.type + " " + p.name + " " + Math.Round(v, 4) + " src=" + p.source + " " + Math.Round(mn, 4) + "-" + Math.Round(mx, 4) + " ch=" + p.chance;
                });
                return "local=" + drv.localOnly + " " + string.Join("; ", parts);
            }
            var js = EditorJsonUtility.ToJson(b);
            if (b.GetType().Name.Contains("AnimatorLayerControl"))
            {
                try
                {
                    var bt = b.GetType();
                    var pv = bt.GetField("playable").GetValue(b).ToString();
                    var lv = (int)bt.GetField("layer").GetValue(b);
                    if (Enum.TryParse(pv, out VRCAvatarDescriptor.AnimLayerType ty))
                    {
                        var tc = Ctrl(d, ty);
                        if (tc != null && lv >= 0 && lv < tc.layers.Length) js = System.Text.RegularExpressions.Regex.Replace(js, "\"layer\":\\d+,?", "") + " target=" + tc.layers[lv].name;
                    }
                }
                catch { }
            }
            return js;
        }

        static void CompareControllerText(VRCAvatarDescriptor dO, VRCAvatarDescriptor dM, VRCAvatarDescriptor.AnimLayerType ty, Dictionary<string, float> remaps, Report rep, string[] dropped)
        {
            var empty = new Dictionary<string, float>();
            DroppedInOrig.UnionWith(dropped);
            var tO = DumpCtrl(Ctrl(dO, ty), dO, empty);
            DroppedInOrig.Clear();
            var tM = DumpCtrl(Ctrl(dM, ty), dM, remaps);
            rep.File("anim_" + ty + "_orig.txt", tO.Split('\n'));
            rep.File("anim_" + ty + "_ma.txt", tM.Split('\n'));
            Diff(tO.Split('\n').ToList(), tM.Split('\n').ToList(), ty + " の中身 (行、姿勢の刻みは元の値に戻して比べる)", rep, 20);
        }

        static void ComparePoses(MARebuildAvatarDef def, GameObject o, GameObject m, VRCAvatarDescriptor dO, VRCAvatarDescriptor dM, Report rep)
        {
            var remaps = def.PoseRemaps ?? new PoseRemap[0];
            if (remaps.Length == 0) { rep.Line("姿勢: 合わせ直しなし (点検しない)"); return; }
            var cO = Ctrl(dO, VRCAvatarDescriptor.AnimLayerType.Base);
            var cM = Ctrl(dM, VRCAvatarDescriptor.AnimLayerType.Base);
            if (cO == null || cM == null) { rep.Problem("姿勢: Base が見つからない"); return; }
            var lines = new List<string>();
            var oR = Object.Instantiate(o); var mR = Object.Instantiate(m);
            try
            {
            using (var hO = new Rig(o, cO))
            using (var hM = new Rig(m, cM))
            using (var hOr = new Rig(oR, cO))
            using (var hMr = new Rig(mR, cM))
            {
                foreach (var r in remaps)
                {
                    int max = MaxIndex(cO, r, 0.01f);
                    float worstMaLocal = 0, worstMaRemote = 0, worstOrigRemote = 0;
                    int badLocal = 0, badRemote = 0;
                    var step = 1f / ((1 << r.Bits) - 2);
                    for (int n = 0; n <= max; n++)
                    {
                        float vo = n * r.OldStep, vm = vo * r.Scale;
                        var mo = hO.Pose(new Dictionary<string, float> { [r.Local] = vo, [r.Synced] = vo }, 1);
                        var mmLocal = hM.Pose(new Dictionary<string, float> { [r.Local] = vm, [r.Synced] = vm }, 1);
                        float qo = (float)Math.Round(vo * 127) / 127f, qm = (float)Math.Round(vm / step) * step;
                        var moRemote = hOr.Pose(new Dictionary<string, float> { [r.Local] = qo, [r.Synced] = qo }, 0);
                        var mmRemote = hMr.Pose(new Dictionary<string, float> { [r.Local] = qm, [r.Synced] = qm }, 0);
                        var dl = MaxDiff(mo, mmLocal); var dr = MaxDiff(mo, mmRemote); var dor = MaxDiff(mo, moRemote);
                        worstMaLocal = Math.Max(worstMaLocal, dl); worstMaRemote = Math.Max(worstMaRemote, dr); worstOrigRemote = Math.Max(worstOrigRemote, dor);
                        if (dl > 0.01f) badLocal++;
                        if (dr > 0.01f) badRemote++;
                        lines.Add(r.Synced + " #" + n + " MA自分 " + dl.ToString("F4") + " / MAほかの人 " + dr.ToString("F4") + " / 元ほかの人 " + dor.ToString("F4"));
                    }
                    var head = "姿勢 " + r.Synced + " (番号 0〜" + max + "、" + r.Bits + " ビット符号なし): MA の自分の側 最大 " + worstMaLocal.ToString("F3") + "・ほかの人の側 最大 " + worstMaRemote.ToString("F3") + " (参考: 元のほかの人の側 最大 " + worstOrigRemote.ToString("F3") + ")";
                    if (badLocal + badRemote > 0) rep.Problem(head + " 元の自分の側とずれた番号 自分 " + badLocal + "・ほかの人 " + badRemote);
                    else rep.Ok(head);
                }
            }
            }
            finally
            {
                Object.DestroyImmediate(oR);
                Object.DestroyImmediate(mR);
            }
            rep.File("pose.txt", lines);
        }

        static int MaxIndex(AnimatorController ac, PoseRemap r, float step)
        {
            float mx = 0;
            void Bt(Motion mo)
            {
                if (!(mo is BlendTree bt)) return;
                if (bt.blendParameter == r.Local || bt.blendParameter == r.Synced) foreach (var c in bt.children) mx = Math.Max(mx, c.threshold);
                foreach (var c in bt.children) Bt(c.motion);
            }
            foreach (var L in ac.layers)
            {
                var sms = new List<AnimatorStateMachine> { L.stateMachine };
                while (sms.Count > 0)
                {
                    var sm = sms[0]; sms.RemoveAt(0); if (sm == null) continue;
                    var trs = new List<AnimatorTransitionBase>(sm.anyStateTransitions); trs.AddRange(sm.entryTransitions);
                    foreach (var cs in sm.states) { trs.AddRange(cs.state.transitions); Bt(cs.state.motion); }
                    foreach (var csm in sm.stateMachines) sms.Add(csm.stateMachine);
                    foreach (var t in trs) foreach (var c in t.conditions) if (c.parameter == r.Local || c.parameter == r.Synced) mx = Math.Max(mx, c.threshold);
                }
            }
            return Math.Min(99, (int)Math.Round(mx / step));
        }

        static float MaxDiff(float[] a, float[] b)
        {
            float d = 0;
            for (int i = 0; i < a.Length && i < b.Length; i++) d = Math.Max(d, Math.Abs(a[i] - b[i]));
            return d;
        }

        /// <summary>コントローラーを PlayableGraph で動かし、人型の筋肉の値を読む。</summary>
        sealed class Rig : IDisposable
        {
            readonly GameObject _go;
            readonly AnimatorController _ac;
            readonly PlayableGraph _g;
            readonly AnimatorControllerPlayable _p;
            readonly HumanPoseHandler _h;
            readonly int[] _start;
            public Rig(GameObject go, AnimatorController ac)
            {
                _go = go; _ac = ac;
                var an = go.GetComponent<Animator>();
                an.runtimeAnimatorController = null;
                an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                _g = PlayableGraph.Create("chk_" + go.name);
                _g.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var output = AnimationPlayableOutput.Create(_g, "o", an);
                _p = AnimatorControllerPlayable.Create(_g, ac);
                output.SetSourcePlayable(_p);
                _g.Play();
                _h = new HumanPoseHandler(an.avatar, go.transform);
                _start = new int[ac.layers.Length];
                for (int i = 0; i < ac.layers.Length; i++)
                {
                    var d = ac.layers[i].stateMachine != null ? ac.layers[i].stateMachine.defaultState : null;
                    _start[i] = d != null ? Animator.StringToHash(ac.layers[i].name + "." + d.name) : 0;
                }
            }
            /// <summary>1 回ごとに、全部のレイヤーを最初のステートの時間 0 へ戻してから動かす。</summary>
            public float[] Pose(Dictionary<string, float> ov, float isLocal)
            {
                foreach (var p in _ac.parameters)
                {
                    float v = p.type == AnimatorControllerParameterType.Float ? p.defaultFloat : p.type == AnimatorControllerParameterType.Int ? p.defaultInt : (p.defaultBool ? 1f : 0f);
                    if (p.name == "IsLocal") v = isLocal;
                    if (p.name == "Grounded" || p.name == "Upright") v = 1;
                    if (ov.TryGetValue(p.name, out var o)) v = o;
                    if (p.type == AnimatorControllerParameterType.Float) _p.SetFloat(p.name, v);
                    else if (p.type == AnimatorControllerParameterType.Int) _p.SetInteger(p.name, (int)Math.Round(v));
                    else if (p.type == AnimatorControllerParameterType.Bool) _p.SetBool(p.name, v > 0.5f);
                }
                for (int i = 0; i < _start.Length; i++) if (_start[i] != 0) _p.Play(_start[i], i, 0f);
                for (int f = 0; f < 15; f++) _g.Evaluate(0.1f);
                var hp = new HumanPose();
                _h.GetHumanPose(ref hp);
                return hp.muscles;
            }
            public void Dispose() { _h.Dispose(); if (_g.IsValid()) _g.Destroy(); }
        }

        static void CompareFx(MARebuildAvatarDef def, GameObject o, GameObject m, VRCAvatarDescriptor dO, VRCAvatarDescriptor dM, Dictionary<string, float> remaps, Options opt, Report rep)
        {
            var cO = Ctrl(dO, VRCAvatarDescriptor.AnimLayerType.FX);
            var cM = Ctrl(dM, VRCAvatarDescriptor.AnimLayerType.FX);
            if (cO == null || cM == null) { rep.Problem("FX が見つからない"); return; }
            var builtin = new Dictionary<string, float> { ["IsLocal"] = 1, ["Grounded"] = 1, ["Upright"] = 1, ["TrackingType"] = 3, ["AvatarVersion"] = 3, ["GestureLeftWeight"] = 1, ["GestureRightWeight"] = 1, ["VRMode"] = 0 };
            Dictionary<string, float> Defs(VRCAvatarDescriptor d) { var r = new Dictionary<string, float>(builtin); foreach (var p in d.expressionParameters.parameters) if (p != null && !string.IsNullOrEmpty(p.name)) r[p.name] = p.defaultValue; return r; }
            var defO = Defs(dO); var defM = Defs(dM);
            void SetAll(AnimatorControllerPlayable pl, AnimatorController ac, Dictionary<string, float> defs, Dictionary<string, float> ov, bool ma)
            {
                foreach (var p in ac.parameters)
                {
                    float v;
                    if (ov != null && ov.TryGetValue(p.name, out v)) { if (ma && remaps.TryGetValue(p.name, out var s)) v *= s; }
                    else if (!defs.TryGetValue(p.name, out v)) v = p.type == AnimatorControllerParameterType.Float ? p.defaultFloat : p.type == AnimatorControllerParameterType.Int ? p.defaultInt : (p.defaultBool ? 1f : 0f);
                    if (p.type == AnimatorControllerParameterType.Float) pl.SetFloat(p.name, v);
                    else if (p.type == AnimatorControllerParameterType.Int) pl.SetInteger(p.name, (int)Math.Round(v));
                    else if (p.type == AnimatorControllerParameterType.Bool) pl.SetBool(p.name, v > 0.5f);
                    else { if (v > 0.5f) pl.SetTrigger(p.name); else pl.ResetTrigger(p.name); }
                }
            }
            var binds = new List<EditorCurveBinding>(); var bkeys = new HashSet<string>();
            foreach (var ac in new[] { cO, cM })
                foreach (var clip in ac.animationClips)
                {
                    if (clip == null) continue;
                    foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    {
                        if (b.type == typeof(Animator)) continue;
                        if (def.DropObjects.Any(p => b.path == p || b.path.StartsWith(p + "/"))) continue;
                        if (bkeys.Add(b.path + "|" + b.type.Name + "|" + b.propertyName)) binds.Add(b);
                    }
                }
            float[] Read(GameObject go) { var arr = new float[binds.Count]; for (int i = 0; i < binds.Count; i++) arr[i] = AnimationUtility.GetFloatValue(go, binds[i], out var v) ? v : float.NaN; return arr; }
            string BName(EditorCurveBinding b) => b.path + " :" + b.type.Name + "." + b.propertyName;
            var anO = o.GetComponent<Animator>(); var anM = m.GetComponent<Animator>();
            anO.runtimeAnimatorController = null; anM.runtimeAnimatorController = null;
            anO.cullingMode = AnimatorCullingMode.AlwaysAnimate; anM.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var gO = PlayableGraph.Create("chkO"); var gM = PlayableGraph.Create("chkM");
            gO.SetTimeUpdateMode(DirectorUpdateMode.Manual); gM.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var outO = AnimationPlayableOutput.Create(gO, "o", anO); var outM = AnimationPlayableOutput.Create(gM, "o", anM);
            var pO = AnimatorControllerPlayable.Create(gO, cO); var pM = AnimatorControllerPlayable.Create(gM, cM);
            outO.SetSourcePlayable(pO); outM.SetSourcePlayable(pM);
            gO.Play(); gM.Play();
            var lines = new List<string>();
            int nCases = 0, nDiffCases = 0;
            try
            {
                float[][] RunCase(Dictionary<string, float> ov)
                {
                    SetAll(pO, cO, defO, null, false); SetAll(pM, cM, defM, null, true);
                    for (int f = 0; f < 5; f++) { gO.Evaluate(0.1f); gM.Evaluate(0.1f); }
                    SetAll(pO, cO, defO, ov, false); SetAll(pM, cM, defM, ov, true);
                    for (int f = 0; f < 20; f++) { gO.Evaluate(0.1f); gM.Evaluate(0.1f); }
                    return new[] { Read(o), Read(m) };
                }
                string KeyOf(Dictionary<string, float> ov) => string.Join(" & ", ov.Select(kv => kv.Key + "=" + kv.Value.ToString("R")).OrderBy(x => x, StringComparer.Ordinal));
                var empty = new Dictionary<string, float>();
                var noise = new HashSet<int>();
                var b0 = RunCase(empty);
                for (int r = 0; r < 6; r++) { var br = RunCase(empty); for (int i = 0; i < binds.Count; i++) if (!float.IsNaN(b0[0][i]) && Math.Abs(br[0][i] - b0[0][i]) >= Eps) noise.Add(i); }
                HashSet<int> Judge(string label, Dictionary<string, float> ov, float[][] r, float[][] bs)
                {
                    nCases++;
                    var ch = new HashSet<int>(); int dcount = 0; var dl = new StringBuilder();
                    for (int i = 0; i < binds.Count; i++)
                    {
                        float a = r[0][i], b = r[1][i];
                        if (!noise.Contains(i) && !float.IsNaN(a) && !float.IsNaN(bs[0][i]) && Math.Abs(a - bs[0][i]) >= Eps) ch.Add(i);
                        bool d = (float.IsNaN(a) != float.IsNaN(b)) || (!float.IsNaN(a) && Math.Abs(a - b) >= Eps);
                        if (d && !noise.Contains(i)) { dcount++; if (dcount <= 8) dl.AppendLine("     " + BName(binds[i]) + " 元=" + a + " MA=" + b); }
                    }
                    if (dcount > 0) { nDiffCases++; lines.Add("差 " + label + " [" + KeyOf(ov) + "] 違い " + dcount); lines.Add(dl.ToString()); }
                    return ch;
                }
                var cases = new List<Dictionary<string, float>>(); var labels = new List<string>(); var seen = new HashSet<string>();
                void Add(string lab, Dictionary<string, float> ov) { if (ov.Count == 0) return; if (seen.Add(KeyOf(ov))) { cases.Add(ov); labels.Add(lab); } }
                var fxParams = new HashSet<string>(cO.parameters.Select(p => p.name));
                var queue = new List<KeyValuePair<string, VRCExpressionsMenu>> { new KeyValuePair<string, VRCExpressionsMenu>("", dO.expressionsMenu) };
                var visited = new HashSet<VRCExpressionsMenu>();
                while (queue.Count > 0)
                {
                    var kv = queue[0]; queue.RemoveAt(0);
                    if (kv.Value == null || !visited.Add(kv.Value)) continue;
                    foreach (var c in kv.Value.controls)
                    {
                        var lab = kv.Key + "/" + c.name;
                        var pn = c.parameter != null ? c.parameter.name : "";
                        var sub = c.subParameters != null ? c.subParameters.Where(s => s != null && !string.IsNullOrEmpty(s.name)).Select(s => s.name).ToList() : new List<string>();
                        switch (c.type)
                        {
                            case VRCExpressionsMenu.Control.ControlType.Toggle:
                            case VRCExpressionsMenu.Control.ControlType.Button:
                            case VRCExpressionsMenu.Control.ControlType.SubMenu:
                                if (pn != "") Add(lab, new Dictionary<string, float> { [pn] = c.value });
                                break;
                            case VRCExpressionsMenu.Control.ControlType.RadialPuppet:
                                if (sub.Count > 0) foreach (var v in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f }) { var ov = new Dictionary<string, float> { [sub[0]] = v }; if (pn != "") ov[pn] = c.value == 0 ? 1 : c.value; Add(lab + " " + v, ov); }
                                break;
                            case VRCExpressionsMenu.Control.ControlType.TwoAxisPuppet:
                                if (sub.Count > 1) foreach (var xy in new[] { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1), new Vector2(0.5f, 0.5f) }) { var ov = new Dictionary<string, float> { [sub[0]] = xy.x, [sub[1]] = xy.y }; if (pn != "") ov[pn] = c.value == 0 ? 1 : c.value; Add(lab + " " + xy, ov); }
                                break;
                            case VRCExpressionsMenu.Control.ControlType.FourAxisPuppet:
                                foreach (var s in sub) { var ov = new Dictionary<string, float> { [s] = 1 }; if (pn != "") ov[pn] = c.value == 0 ? 1 : c.value; Add(lab + " " + s, ov); }
                                break;
                        }
                        if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu && c.subMenu != null) queue.Add(new KeyValuePair<string, VRCExpressionsMenu>(lab, c.subMenu));
                    }
                }
                foreach (var p in dO.expressionParameters.parameters)
                    if (p != null && !string.IsNullOrEmpty(p.name)) Add("EP 逆 " + p.name, new Dictionary<string, float> { [p.name] = p.defaultValue == 0 ? 1 : 0 });
                void Bi(string n, float v) { if (fxParams.Contains(n)) Add("組み込み " + n + "=" + v, new Dictionary<string, float> { [n] = v }); }
                for (int g = 1; g <= 7; g++) { Bi("GestureLeft", g); Bi("GestureRight", g); }
                Bi("AFK", 1); Bi("Seated", 1); Bi("InStation", 1); Bi("Grounded", 0); Bi("IsLocal", 0); Bi("Voice", 0.5f);
                foreach (var v in new[] { 1f, 5f, 10f }) Bi("Viseme", v);
                Bi("TrackingType", 1); Bi("TrackingType", 6); Bi("VelocityMagnitude", 3); Bi("VelocityY", 3); Bi("VelocityY", -3); Bi("VelocityZ", 3); Bi("Upright", 0.5f);
                Bi("MuteSelf", 1); Bi("Earmuffs", 1); Bi("ScaleModified", 1); Bi("IsOnFriendsList", 1); Bi("AngularY", 1);
                var sw = Stopwatch.StartNew();
                var changed = new List<HashSet<int>>();
                for (int i = 0; i < cases.Count; i++)
                {
                    if (i % 20 == 0 && EditorUtility.DisplayCancelableProgressBar(Title, def.Label + ": FX 1 つずつ " + i + "/" + cases.Count, 0.25f + 0.25f * i / Math.Max(1, cases.Count))) { rep.Problem("FX の点検を途中で止めた"); return; }
                    var bs = RunCase(empty);
                    changed.Add(Judge(labels[i], cases[i], RunCase(cases[i]), bs));
                }
                long singleMs = sw.ElapsedMilliseconds;
                var layerParams = new List<HashSet<string>>();
                foreach (var L in cO.layers)
                {
                    var ps = new HashSet<string>();
                    var sms = new List<AnimatorStateMachine> { L.stateMachine };
                    while (sms.Count > 0)
                    {
                        var sm = sms[0]; sms.RemoveAt(0); if (sm == null) continue;
                        var trs = new List<AnimatorTransitionBase>(sm.anyStateTransitions); trs.AddRange(sm.entryTransitions);
                        foreach (var cs in sm.states)
                        {
                            trs.AddRange(cs.state.transitions);
                            if (cs.state.motion is BlendTree bt && bt.blendType != BlendTreeType.Direct) { ps.Add(bt.blendParameter); if (bt.blendType != BlendTreeType.Simple1D) ps.Add(bt.blendParameterY); }
                        }
                        foreach (var csm in sm.stateMachines) { sms.Add(csm.stateMachine); trs.AddRange(sm.GetStateMachineTransitions(csm.stateMachine)); }
                        foreach (var t in trs) foreach (var c in t.conditions) ps.Add(c.parameter);
                    }
                    layerParams.Add(ps);
                }
                var pairs = new List<Dictionary<string, float>>(); var pairLabels = new List<string>(); var pseen = new HashSet<string>();
                for (int i = 0; i < cases.Count; i++)
                    for (int j = i + 1; j < cases.Count; j++)
                    {
                        if (cases[i].Keys.Any(cases[j].ContainsKey)) continue;
                        bool lay = layerParams.Any(ps => cases[i].Keys.Any(ps.Contains) && cases[j].Keys.Any(ps.Contains));
                        if (!lay && !changed[i].Overlaps(changed[j])) continue;
                        var ov = new Dictionary<string, float>(cases[i]); foreach (var kv in cases[j]) ov[kv.Key] = kv.Value;
                        if (pseen.Add(KeyOf(ov))) { pairs.Add(ov); pairLabels.Add(labels[i] + " + " + labels[j]); }
                    }
                double per = (double)singleMs / Math.Max(1, cases.Count * 2);
                double est = pairs.Count * per / 1000;
                rep.Line("FX: 1 つずつ " + cases.Count + " ケース (" + (singleMs / 1000.0).ToString("F0") + " 秒)、組み合わせの候補 " + pairs.Count + " (見積もり " + est.ToString("F0") + " 秒、上限 " + opt.PairLimitSec + " 秒)");
                ProgressLine(def.Label + ": FX 1 つずつ " + cases.Count + " ケース済み、組み合わせ " + pairs.Count + " (見積もり " + est.ToString("F0") + " 秒、上限 " + opt.PairLimitSec + " 秒)");
                if (est <= opt.PairLimitSec)
                {
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        if (i % 100 == 0 && EditorUtility.DisplayCancelableProgressBar(Title, def.Label + ": FX 組み合わせ " + i + "/" + pairs.Count + " (差のケース " + nDiffCases + ")", 0.5f + 0.4f * i / Math.Max(1, pairs.Count))) { rep.Problem("FX の組み合わせを途中で止めた (" + i + "/" + pairs.Count + ")"); break; }
                        Judge(pairLabels[i], pairs[i], RunCase(pairs[i]), b0);
                    }
                }
                else rep.Problem("FX の組み合わせは見積もりが上限を超えたので回していない");
                if (fxParams.Contains("VRMode")) { var ov = new Dictionary<string, float> { ["VRMode"] = 1 }; Judge("組み込み VRMode=1 (最後)", ov, RunCase(ov), b0); }
                if (nDiffCases == 0) rep.Ok("FX: " + nCases + " ケース 差 0 (時間で揺れる値 " + noise.Count + " / " + binds.Count + " を除く)");
                else rep.Problem("FX: " + nCases + " ケース中 差のあったケース " + nDiffCases + " (fx.txt)");
            }
            finally
            {
                gO.Destroy(); gM.Destroy();
                rep.File("fx.txt", lines);
            }
        }

        static void RemovePartsTest(MARebuildAvatarDef def, GameObject maPrefab, Report rep)
        {
            var probe = (GameObject)Object.Instantiate(maPrefab);
            var keep = new HashSet<string>(def.KeepAtRoot ?? new string[0]) { "Armature", "Body", "body_b" };
            var parts = new List<string>();
            foreach (Transform ch in probe.transform)
                if (!keep.Contains(ch.name) && ch.GetComponentsInChildren<Component>(true).Any(c => c != null && ((c.GetType().Namespace ?? "").StartsWith("nadena.dev.modular_avatar") || c is MARebuildAnimatorPatch || c is MARebuildActionEntry)))
                    parts.Add(ch.name);
            Object.DestroyImmediate(probe);
            int bad = 0;
            var lines = new List<string>();
            for (int i = 0; i < parts.Count; i++)
            {
                if (EditorUtility.DisplayCancelableProgressBar(Title, def.Label + ": 部品を外したビルド " + parts[i] + " (" + i + "/" + parts.Count + ")", 0.9f + 0.1f * i / Math.Max(1, parts.Count))) { rep.Problem("部品を外したビルドを途中で止めた"); break; }
                ProgressLine(def.Label + ": 部品を外したビルド " + parts[i] + " (" + i + "/" + parts.Count + ")");
                var go = (GameObject)Object.Instantiate(maPrefab);
                var t = go.transform.Find(parts[i]);
                if (t != null) Object.DestroyImmediate(t.gameObject);
                var errs = new List<string>();
                Application.LogCallback cb = (c, st, ty) => { if (ty == LogType.Error || ty == LogType.Exception) errs.Add(c); };
                Application.logMessageReceived += cb;
                try { AvatarProcessor.ProcessAvatar(go); }
                catch (Exception e) { errs.Add(e.Message); }
                finally { Application.logMessageReceived -= cb; }
                int emptySub = 0;
                var d = go.GetComponent<VRCAvatarDescriptor>();
                void Count(VRCExpressionsMenu menu, int depth)
                {
                    if (menu == null || depth > 12) return;
                    foreach (var c in menu.controls)
                        if (c.type == VRCExpressionsMenu.Control.ControlType.SubMenu)
                        {
                            if (c.subMenu == null || c.subMenu.controls.Count == 0) emptySub++;
                            else Count(c.subMenu, depth + 1);
                        }
                }
                if (d != null) Count(d.expressionsMenu, 0);
                lines.Add(parts[i] + " を外す: エラー " + errs.Count + "・空のサブメニュー " + emptySub);
                foreach (var e in errs.Take(5)) lines.Add("    " + (e.Length > 300 ? e.Substring(0, 300) : e));
                if (errs.Count + emptySub > 0) bad++;
                Object.DestroyImmediate(go);
            }
            if (bad > 0) rep.Problem("部品を外したビルド: " + parts.Count + " とおり中 " + bad + " とおりでエラーか空のサブメニュー (parts.txt)");
            else rep.Ok("部品を外したビルド: " + parts.Count + " とおり エラー 0・空のサブメニュー 0");
            rep.File("parts.txt", lines);
        }
    }
}
