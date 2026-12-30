using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>入れた直後 (とアバターを後から入れたとき) に、まだ作っていないアバターの分を組み直す。</summary>
    [InitializeOnLoad]
    internal static class MARebuildInstaller
    {
        const string StateDir = "ProjectSettings/Packages/jp.illusive-isc.reframe-ma-rebuild";
        const string StateFile = StateDir + "/generated.txt";

        /// <summary>組み直しの途中のアバター (終わると消える)。</summary>
        const string PendingFile = StateDir + "/pending.txt";

        /// <summary>「起動時に通知しない」をオンにしたら置く印。</summary>
        const string MutedFile = StateDir + "/muted.txt";

        const string CheckedKey = "jp.illusive-isc.reframe-ma-rebuild.checked";
        const string ImportedKey = "jp.illusive-isc.reframe-ma-rebuild.imported";
        /// <summary>前に調べたときに登録されていたアバター (設定が後から入ったら、もう一度調べる)。</summary>
        const string KeysKey = "jp.illusive-isc.reframe-ma-rebuild.keys";

        static MARebuildInstaller() => Schedule();

        internal static void Schedule()
        {
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
        }

        /// <summary>対応アバターを取り込んだときに、もう一度調べる。</summary>
        internal static void ScheduleImported()
        {
            SessionState.SetBool(ImportedKey, true);
            Schedule();
        }

        /// <summary>起動時などの通知を出さない。</summary>
        internal static bool Muted
        {
            get => File.Exists(MutedFile);
            set => WriteState(MutedFile, value ? new HashSet<string> { "muted" } : new HashSet<string>());
        }

        static void Tick()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
                EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorApplication.update -= Tick;
            if (Application.isBatchMode) return;
            var keys = string.Join(",", MARebuildAvatars.All.Select(d => d.Key));
            var added = SessionState.GetString(KeysKey, "") != keys;
            SessionState.SetString(KeysKey, keys);
            if (SessionState.GetBool(CheckedKey, false) && !SessionState.GetBool(ImportedKey, false) && !added) return;
            SessionState.SetBool(CheckedKey, true);
            SessionState.SetBool(ImportedKey, false);
            if (!Muted && NeedsNotice(States())) MARebuildWindow.Open();
        }

        /// <summary>対応アバターと、その状態。</summary>
        internal static List<(MARebuildAvatarDef def, MARebuildTargetState state)> States()
        {
            var done = ReadState(StateFile);
            return MARebuildAvatars.All.Select(d => (d, MARebuildGenerator.CheckTarget(d, done.Contains(d.Key)))).ToList();
        }

        /// <summary>知らせることがあるか (まだ作っていない・消えた・足りない・対応アバターが 1 体も無い)。</summary>
        internal static bool NeedsNotice(List<(MARebuildAvatarDef def, MARebuildTargetState state)> states) =>
            states.All(x => x.state == MARebuildTargetState.Missing) ||
            states.Any(x => x.state == MARebuildTargetState.NotCreated || x.state == MARebuildTargetState.VariantLost || x.state == MARebuildTargetState.Incomplete);

        /// <summary>1 体を作る・作り直す。</summary>
        internal static bool Build(MARebuildAvatarDef def, MARebuildTargetState state, bool animationsOnly)
        {
            if (state == MARebuildTargetState.NotCreated)
            {
                if (!Run(def, false)) return false;
            }
            else
            {
                MARebuildMenuOrderHider.RememberAll();
                var ok = animationsOnly && state == MARebuildTargetState.Ready ? Run(def, true) : RebuildVariant(def);
                MARebuildMenuOrderHider.Refresh();
                MARebuildRemoverTree.ReapplyAll();
                if (!ok) return false;
            }
            var done = ReadState(StateFile);
            done.Add(def.Key);
            WriteState(StateFile, done);
            return true;
        }

        static bool Run(MARebuildAvatarDef def, bool rebuildAnimations)
        {
            var pending = ReadState(PendingFile);
            if (!pending.Add(def.Key)) rebuildAnimations = true;
            WriteState(PendingFile, pending);
            try
            {
                var log = MARebuildGenerator.Generate(def, rebuildAnimations);
                pending.Remove(def.Key);
                WriteState(PendingFile, pending);
                Debug.Log(MARebuildGenerator.Log + def.Label + " を組み直しました。\n" + log);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError(MARebuildGenerator.Log + def.Label + " の組み直しに失敗しました: " + e.Message);
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Variant と部品をひな形に戻して、アニメーションと一緒に作り直す。</summary>
        static bool RebuildVariant(MARebuildAvatarDef def)
        {
            using (new MARebuildGuid.Batch())
            {
                MARebuildTemplates.ResetFolder(def.Template, "CreateByReFrame/Parts");
                MARebuildGenerator.EmptyGeneratedParts(def);
            }
            var variant = MARebuildGenerator.EnsureVariantPlace(def, null);
            var tpl = MARebuildTemplates.FindFile(def.Template, def.TemplateVariantGuid);
            if (variant != null && tpl != null)
            {
                File.Copy(tpl, variant, true);
                AssetDatabase.ImportAsset(variant, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
            return Run(def, true);
        }

        static HashSet<string> ReadState(string file) =>
            File.Exists(file)
                ? new HashSet<string>(File.ReadAllLines(file).Where(l => l.Length > 0))
                : new HashSet<string>();

        static void WriteState(string file, HashSet<string> keys)
        {
            Directory.CreateDirectory(StateDir);
            if (keys.Count == 0 && file != StateFile)
            {
                if (File.Exists(file)) File.Delete(file);
                return;
            }
            File.WriteAllLines(file, keys.OrderBy(x => x));
        }
    }

    internal sealed class MARebuildPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (var p in imported)
            {
                var g = AssetDatabase.AssetPathToGUID(p);
                if (MARebuildAvatars.All.Any(d => d.PrefabGuid == g))
                {
                    MARebuildInstaller.ScheduleImported();
                    return;
                }
            }
        }
    }
}
