using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary><see cref="MARebuildMeshParts"/> のビルドとプレビュー。</summary>
    internal static class MARebuildMeshPartsPass
    {
        const float MovedSqr = 1e-10f;

        internal static void Run(Transform root)
        {
            var comps = root.GetComponentsInChildren<MARebuildMeshParts>(true);
            if (comps.Length == 0) return;
            var keys = new HashSet<string>(root.GetComponentsInChildren<MARebuildMenuSource>(true)
                .Where(s => !IsEditorOnly(s.transform, root)).Select(s => s.key));
            foreach (var c in comps)
            {
                var smr = c.GetComponent<SkinnedMeshRenderer>();
                var shapes = MissingShapes(c, keys);
                if (smr != null && smr.sharedMesh != null && shapes.Count > 0)
                {
                    smr.sharedMesh = Remove(smr.sharedMesh, shapes, out var removed);
                    Debug.Log(MARebuildGenerator.Log + c.name + " から、外した部品の分のポリゴン " + removed + " 枚を消しました (" + string.Join(", ", shapes) + ")。");
                }
                Object.DestroyImmediate(c);
            }
        }

        static bool IsEditorOnly(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (t.CompareTag("EditorOnly")) return true;
            return false;
        }

        internal static List<string> MissingShapes(MARebuildMeshParts c, HashSet<string> keys) =>
            c.parts.Where(p => p.owners.Any(o => !keys.Contains(o))).Select(p => p.shape).ToList();

        /// <summary>mesh の写しから、shapes のどれかで 3 頂点とも動く三角形を抜く (頂点・シェイプキー・サブメッシュの並びはそのまま)。</summary>
        internal static Mesh Remove(Mesh mesh, List<string> shapes, out int removed)
        {
            var n = mesh.vertexCount;
            var copy = Object.Instantiate(mesh);
            copy.name = mesh.name + " (ReFrame MA Rebuild)";
            var marks = new List<bool[]>();
            var dv = new Vector3[n];
            foreach (var s in shapes)
            {
                var i = mesh.GetBlendShapeIndex(s);
                if (i < 0) continue;
                mesh.GetBlendShapeFrameVertices(i, mesh.GetBlendShapeFrameCount(i) - 1, dv, null, null);
                marks.Add(dv.Select(d => d.sqrMagnitude > MovedSqr).ToArray());
            }
            removed = 0;
            for (var sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                var tris = mesh.GetTriangles(sub);
                var keep = new List<int>(tris.Length);
                for (var t = 0; t < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    if (marks.Any(m => m[a] && m[b] && m[c]))
                    {
                        removed++;
                        continue;
                    }
                    keep.Add(a);
                    keep.Add(b);
                    keep.Add(c);
                }
                if (keep.Count != tris.Length) copy.SetTriangles(keep, sub, false);
            }
            copy.bounds = mesh.bounds;
            return copy;
        }
    }

    /// <summary>エディターの見た目: 部品を消した (外した) その場で、その部分が消えて見えるようにする。</summary>
    internal sealed class MARebuildMeshPartsPreview : IRenderFilter
    {
        static List<string> Missing(ComputeContext context, GameObject avatar, MARebuildMeshParts c)
        {
            var keys = new HashSet<string>();
            foreach (var s in context.GetComponentsInChildren<MARebuildMenuSource>(avatar, true))
            {
                var editorOnly = false;
                foreach (var t in context.ObservePath(s.transform))
                    editorOnly |= context.Observe(t.gameObject, g => g.CompareTag("EditorOnly"));
                if (!editorOnly) keys.Add(context.Observe(s, x => x.key));
            }
            context.Observe(c, x => string.Join("|", x.parts.Select(p => p.shape + ":" + string.Join(",", p.owners))));
            return MARebuildMeshPartsPass.MissingShapes(c, keys);
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var res = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var avatar in context.GetAvatarRoots())
            foreach (var c in context.GetComponentsInChildren<MARebuildMeshParts>(avatar, true))
            {
                var missing = Missing(context, avatar, c);
                var smr = context.GetComponent<SkinnedMeshRenderer>(c.gameObject);
                if (missing.Count == 0 || smr == null || smr.sharedMesh == null) continue;
                res.Add(RenderGroup.For(smr).WithData(string.Join("\n", missing)));
            }
            return res.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(RenderGroup group, IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context)
        {
            var proxy = proxyPairs.First().Item2 as SkinnedMeshRenderer;
            Mesh mesh = null;
            if (proxy != null && proxy.sharedMesh != null)
            {
                mesh = MARebuildMeshPartsPass.Remove(proxy.sharedMesh, group.GetData<string>().Split('\n').ToList(), out _);
                mesh.hideFlags = HideFlags.HideAndDontSave;
            }
            return Task.FromResult<IRenderFilterNode>(new Node(mesh));
        }

        sealed class Node : IRenderFilterNode
        {
            Mesh mesh;
            public Node(Mesh m) => mesh = m;
            public RenderAspects WhatChanged => mesh != null ? RenderAspects.Mesh : 0;

            public void OnFrame(Renderer original, Renderer proxy)
            {
                if (mesh != null && proxy is SkinnedMeshRenderer smr) smr.sharedMesh = mesh;
            }

            public void Dispose()
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                mesh = null;
            }
        }
    }

    [CustomEditor(typeof(MARebuildMeshParts))]
    internal sealed class MARebuildMeshPartsEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var c = (MARebuildMeshParts)target;
            EditorGUILayout.HelpBox("部品を消すと、このメッシュの中のその部品の分も消えます (元のメッシュは変えません)。", MessageType.Info);
            var avatar = nadena.dev.ndmf.runtime.RuntimeUtil.FindAvatarInParents(c.transform);
            var keys = new HashSet<string>((avatar != null ? avatar : c.transform.root).GetComponentsInChildren<MARebuildMenuSource>(true).Select(s => s.key));
            foreach (var p in c.parts)
            {
                var gone = p.owners.Any(o => !keys.Contains(o));
                MARebuildUI.Title(p.shape);
                MARebuildUI.Text((gone ? "消える ← " : "残る ← ") + string.Join(" と ", p.owners), 12);
            }
        }
    }
}
