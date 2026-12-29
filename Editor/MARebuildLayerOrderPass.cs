using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf.animator;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>部品へ分けた FX の層を、ビルドで元の順番に並べ直す (<see cref="MARebuildLayerOrder"/>)。</summary>
    internal static class MARebuildLayerOrderPass
    {
        /// <summary>MA が部品を片付ける前に、残っている部品の層を名前ごとに数える。</summary>
        internal static void Count(Transform root)
        {
            var o = root.GetComponentInChildren<MARebuildLayerOrder>(true);
            if (o == null) return;
            o.counts = o.parts.OfType<ModularAvatarMergeAnimator>()
                .Where(m => m != null && m.animator is AnimatorController)
                .SelectMany(m => ((AnimatorController)m.animator).layers.Select(l => l.name))
                .Where(o.layerNames.Contains).GroupBy(n => n).ToDictionary(g => g.Key, g => g.Count());
        }

        /// <summary>部品の層だけを、部品の層が占めている位置の中で元の順に入れ替える。</summary>
        internal static void Sort(AnimatorServicesContext asc, Transform root)
        {
            var o = root.GetComponentInChildren<MARebuildLayerOrder>(true);
            if (o == null) return;
            if (o.counts != null && asc.ControllerContext.Controllers.TryGetValue(VRCAvatarDescriptor.AnimLayerType.FX, out var fx) && fx != null)
            {
                var layers = fx.Layers.ToList();
                var left = new Dictionary<string, int>(o.counts);
                var slots = new List<int>();
                for (var i = 0; i < layers.Count; i++)
                {
                    if (!left.TryGetValue(layers[i].Name, out var n) || n == 0) continue;
                    left[layers[i].Name] = n - 1;
                    slots.Add(i);
                }
                var sorted = slots.Select(i => layers[i]).OrderBy(l => o.layerNames.IndexOf(l.Name)).ToList();
                if (!sorted.SequenceEqual(slots.Select(i => layers[i])))
                {
                    for (var i = 0; i < slots.Count; i++) layers[slots[i]] = sorted[i];
                    fx.Layers = layers;
                }
            }
            Object.DestroyImmediate(o);
        }
    }
}
