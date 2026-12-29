using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>パッケージの Templates~/&lt;名前&gt;/ を、.meta ごと (GUID そのまま) アバターのフォルダへ写す。</summary>
    internal static class MARebuildTemplates
    {
        static readonly Regex GuidRe = new Regex(@"^guid: ([0-9a-f]{32})", RegexOptions.Multiline);

        static string Root
        {
            get
            {
                var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(MARebuildTemplates).Assembly);
                return info == null ? null : Path.Combine(info.resolvedPath, "Templates~");
            }
        }

        /// <summary>ひな形の relFolder 以下のファイルで、プロジェクトに同じ GUID があるものをひな形の中身で上書きする。</summary>
        public static int ResetFolder(string template, string relFolder)
        {
            var root = Root;
            var src = root == null ? null : Path.Combine(root, template, relFolder);
            if (src == null || !Directory.Exists(src)) return 0;
            var n = 0;
            foreach (var meta in Directory.GetFiles(src, "*.meta", SearchOption.AllDirectories))
            {
                var file = meta.Substring(0, meta.Length - ".meta".Length);
                if (!File.Exists(file)) continue;
                var dst = MARebuildGuid.PathOf(GuidRe.Match(File.ReadAllText(meta)).Groups[1].Value);
                if (dst == null || !File.Exists(dst)) continue;
                File.Copy(file, dst, true);
                MARebuildGuid.Import(dst);
                n++;
            }
            return n;
        }

        /// <summary>ひな形の relFolder 以下のファイルの GUID。</summary>
        public static HashSet<string> Guids(string template, string relFolder)
        {
            var root = Root;
            var src = root == null ? null : Path.Combine(root, template, relFolder);
            var set = new HashSet<string>();
            if (src == null || !Directory.Exists(src)) return set;
            foreach (var meta in Directory.GetFiles(src, "*.meta", SearchOption.AllDirectories))
                set.Add(GuidRe.Match(File.ReadAllText(meta)).Groups[1].Value);
            return set;
        }

        /// <summary>ひな形の中で guid を持つファイルのパス (無ければ null)。</summary>
        public static string FindFile(string template, string guid)
        {
            var root = Root;
            var src = root == null ? null : Path.Combine(root, template);
            if (src == null || !Directory.Exists(src)) return null;
            foreach (var meta in Directory.GetFiles(src, "*.meta", SearchOption.AllDirectories))
            {
                if (GuidRe.Match(File.ReadAllText(meta)).Groups[1].Value != guid) continue;
                var file = meta.Substring(0, meta.Length - ".meta".Length);
                return File.Exists(file) ? file : null;
            }
            return null;
        }

        public static List<string> CopyMissing(string template, string avatarFolder)
        {
            var root = Root;
            var src = root == null ? null : Path.Combine(root, template);
            if (src == null || !Directory.Exists(src))
                throw new DirectoryNotFoundException("ひな形がありません: Templates~/" + template);

            var metas = Directory.GetFiles(src, "*.meta", SearchOption.AllDirectories)
                .Select(p => p.Replace('\\', '/'))
                .OrderBy(p => p.Count(ch => ch == '/'))
                .ToArray();
            var srcPrefix = src.Replace('\\', '/').TrimEnd('/') + "/";
            var resolved = new Dictionary<string, string> { [""] = avatarFolder };
            var copied = new List<string>();

            foreach (var meta in metas)
            {
                var rel = meta.Substring(srcPrefix.Length, meta.Length - srcPrefix.Length - ".meta".Length);
                var parentRel = rel.Contains("/") ? rel.Substring(0, rel.LastIndexOf('/')) : "";
                if (!resolved.TryGetValue(parentRel, out var parentDst)) parentDst = avatarFolder + "/" + parentRel;
                var dst = parentDst + "/" + rel.Substring(rel.LastIndexOf('/') + 1);

                var text = File.ReadAllText(meta);
                var guid = GuidRe.Match(text).Groups[1].Value;
                var isFolder = text.Contains("folderAsset: yes");
                var existing = MARebuildGuid.PathOf(guid);
                if (existing != null)
                {
                    if (isFolder) resolved[rel] = existing;
                    continue;
                }
                if (isFolder ? Directory.Exists(dst) : File.Exists(dst))
                {
                    Debug.LogWarning(MARebuildGenerator.Log + dst + " に別の物があるので、ひな形を置きませんでした。");
                    if (isFolder) resolved[rel] = dst;
                    continue;
                }
                if (isFolder)
                {
                    Directory.CreateDirectory(dst);
                    resolved[rel] = dst;
                }
                else
                {
                    File.Copy(meta.Substring(0, meta.Length - ".meta".Length), dst);
                }
                File.Copy(meta, dst + ".meta");
                copied.Add(dst);
            }
            if (copied.Count > 0) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            return copied;
        }
    }
}
