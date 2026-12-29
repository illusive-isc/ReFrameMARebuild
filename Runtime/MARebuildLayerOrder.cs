using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>元の FX の層の順番。</summary>
    [AddComponentMenu("")]
    public sealed class MARebuildLayerOrder : MonoBehaviour, IEditorOnly
    {
        public List<string> layerNames = new List<string>();
        [Tooltip("並べ直す層を入れる MA Merge Animator (部品の FX)。ほかの商品の層は動かさない。コントローラーは NDMF がビルドの始めに複製するので、部品の側で覚える。")]
        public List<Component> parts = new List<Component>();
        /// <summary>ビルドの最初に数えた、残っている部品の層の数 (層の名前ごと)。</summary>
        [System.NonSerialized] public Dictionary<string, int> counts;

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
