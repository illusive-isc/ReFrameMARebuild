using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    internal static class MARebuildGuid
    {
        const string Seed = "jp.illusive-isc.reframe-ma-rebuild/";

        public static string Make(string avatarKey, string slot)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(Seed + avatarKey + "/" + slot));
            var sb = new StringBuilder(32);
            foreach (var b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public static string PathOf(string guid)
        {
            var p = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(p)) return null;
            if (!File.Exists(p) && !Directory.Exists(p)) return null;
            return p;
        }

        public static string EnsureFolder(string parent, string name, string guid)
        {
            var existing = PathOf(guid);
            if (existing != null) return existing;
            var path = parent + "/" + name;
            if (AssetDatabase.IsValidFolder(path)) return path;
            Directory.CreateDirectory(path);
            File.WriteAllText(path + ".meta",
                "fileFormatVersion: 2\nguid: " + guid + "\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        static List<string> queue;

        /// <summary>この間に書いたファイルの取り込みを最後にまとめて 1 回で行う。</summary>
        public sealed class Batch : System.IDisposable
        {
            readonly bool outer;
            public Batch()
            {
                outer = queue == null;
                if (outer) queue = new List<string>();
            }

            public void Dispose()
            {
                if (!outer || queue == null) return;
                var paths = queue.Distinct().ToList();
                queue = null;
                if (paths.Count == 0) return;
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var p in paths) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
                finally { AssetDatabase.StopAssetEditing(); }
            }
        }

        /// <summary>取り込む (<see cref="Batch"/> の間は後でまとめて)。</summary>
        public static void Import(string path)
        {
            if (queue != null) queue.Add(path);
            else AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }

        /// <summary>すぐに同じ GUID で作り直す資産を消す。</summary>
        public static void RemoveForRewrite(string path)
        {
            File.Delete(path);
            File.Delete(path + ".meta");
        }

        static void ForgetOldPath(string guid, string finalPath)
        {
            var old = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(old) && old != finalPath && !File.Exists(old)) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        static readonly Regex ObjectHead = new Regex(@"^--- !u!(\d+) &(-?\d+)", RegexOptions.Multiline);
        static readonly Regex LocalRef = new Regex(@"\{fileID: (-?\d+)\}");

        /// <summary>main と subs を 1 つのアセットに入れ、GUID を guid にして finalPath に置く。</summary>
        public static void CreateWithGuid(UnityEngine.Object main, IEnumerable<UnityEngine.Object> subs, string finalPath, string guid)
        {
            if (File.Exists(finalPath)) throw new IOException("既にファイルがあります: " + finalPath);
            ForgetOldPath(guid, finalPath);
            var all = new List<UnityEngine.Object> { main };
            if (subs != null) all.AddRange(subs.Where(s => s != null && s != main).Distinct());
            const string temp = "Temp/ReFrameMARebuild_write.asset";
            main.name = Path.GetFileNameWithoutExtension(finalPath);
            UnityEditorInternal.InternalEditorUtility.SaveToSerializedFileAndForget(all.ToArray(), temp, true);
            var text = File.ReadAllText(temp).Replace("\r\n", "\n");
            File.Delete(temp);
            var heads = ObjectHead.Matches(text);
            if (heads.Count != all.Count) throw new IOException("書き出しの数が合いません (" + heads.Count + " / " + all.Count + "): " + finalPath);
            var ids = new Dictionary<string, string>();
            string mainId = null;
            for (var i = 0; i < heads.Count; i++)
            {
                if (i == 0) mainId = heads[i].Groups[1].Value + "00000";
                ids.Add(heads[i].Groups[2].Value, i == 0 ? mainId : StableId(guid + "/" + i));
            }
            text = ObjectHead.Replace(text, m => "--- !u!" + m.Groups[1].Value + " &" + ids[m.Groups[2].Value]);
            text = LocalRef.Replace(text, m => ids.TryGetValue(m.Groups[1].Value, out var id) ? "{fileID: " + id + "}" : m.Value);
            File.WriteAllText(finalPath, text);
            File.WriteAllText(finalPath + ".meta",
                "fileFormatVersion: 2\nguid: " + guid + "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: " + mainId +
                "\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            foreach (var o in all) if (o != null) UnityEngine.Object.DestroyImmediate(o, true);
            Import(finalPath);
        }

        static string StableId(string key)
        {
            using var md5 = MD5.Create();
            var v = System.BitConverter.ToInt64(md5.ComputeHash(Encoding.UTF8.GetBytes(Seed + key)), 0) & long.MaxValue;
            return (v < 100000000000L ? v + 100000000000L : v).ToString();
        }

        /// <summary>中身の無いプレハブを書く (GUID 固定)。</summary>
        public static void WriteEmptyPrefab(string path, string guid)
        {
            string go = StableId(guid + "/go"), tr = StableId(guid + "/transform");
            if (File.Exists(path))
            {
                foreach (var block in Regex.Split(File.ReadAllText(path).Replace("\r\n", "\n"), @"^(?=--- !u!)", RegexOptions.Multiline))
                {
                    var head = Regex.Match(block, @"\A--- !u!4 &(-?\d+)\n");
                    var owner = Regex.Match(block, @"^  m_GameObject: \{fileID: (-?\d+)\}", RegexOptions.Multiline);
                    if (!head.Success || !owner.Success || !Regex.IsMatch(block, @"^  m_Father: \{fileID: 0\}", RegexOptions.Multiline)) continue;
                    tr = head.Groups[1].Value;
                    go = owner.Groups[1].Value;
                    break;
                }
            }
            var name = YamlName(path);
            const string none = "  m_ObjectHideFlags: 0\n  m_CorrespondingSourceObject: {fileID: 0}\n  m_PrefabInstance: {fileID: 0}\n  m_PrefabAsset: {fileID: 0}\n";
            File.WriteAllText(path, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!1 &" + go + "\nGameObject:\n" + none +
                "  serializedVersion: 6\n  m_Component:\n  - component: {fileID: " + tr + "}\n  m_Layer: 0\n  m_Name: " + name +
                "\n  m_TagString: Untagged\n  m_Icon: {fileID: 0}\n  m_NavMeshLayer: 0\n  m_StaticEditorFlags: 0\n  m_IsActive: 1\n--- !u!4 &" + tr +
                "\nTransform:\n" + none + "  m_GameObject: {fileID: " + go +
                "}\n  serializedVersion: 2\n  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}\n  m_LocalPosition: {x: 0, y: 0, z: 0}\n  m_LocalScale: {x: 1, y: 1, z: 1}\n" +
                "  m_ConstrainProportionsScale: 0\n  m_Children: []\n  m_Father: {fileID: 0}\n  m_LocalEulerAnglesHint: {x: 0, y: 0, z: 0}\n");
            if (!File.Exists(path + ".meta"))
                File.WriteAllText(path + ".meta",
                    "fileFormatVersion: 2\nguid: " + guid + "\nPrefabImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            Import(path);
        }

        /// <summary>ファイル名を YAML の m_Name の書き方にする。</summary>
        static string YamlName(string path)
        {
            var name = new StringBuilder("\"");
            foreach (var c in Path.GetFileNameWithoutExtension(path))
                if (c == '"' || c == '\\') name.Append('\\').Append(c);
                else if (c < 32 || c > 126) name.Append("\\u").Append(((int)c).ToString("X4"));
                else name.Append(c);
            return name.Append('"').ToString();
        }

        static readonly Regex ControllerName = new Regex(@"(^--- !u!91 &9100000\r?\nAnimatorController:\r?\n(?:  (?!m_Name:).*\n)*  m_Name: ).*?(?=\r?\n)", RegexOptions.Multiline);

        /// <summary>コントローラーのファイルを写す。</summary>
        public static void CopyController(string sourcePath, string finalPath)
        {
            var name = YamlName(finalPath);
            File.WriteAllText(finalPath, ControllerName.Replace(File.ReadAllText(sourcePath), m => m.Groups[1].Value + name, 1));
        }

        /// <summary>コントローラーのファイルを写し、GUID を guid にして finalPath に置く。</summary>
        public static void CopyControllerWithGuid(string sourcePath, string finalPath, string guid)
        {
            ForgetOldPath(guid, finalPath);
            CopyController(sourcePath, finalPath);
            File.WriteAllText(finalPath + ".meta",
                "fileFormatVersion: 2\nguid: " + guid + "\nNativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 9100000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            AssetDatabase.ImportAsset(finalPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
