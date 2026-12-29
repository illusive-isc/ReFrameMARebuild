using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>メニューの並びの目印 1 つ (MA Menu Install Target と同じ GameObject) が入れる部品の名前。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class MARebuildMenuTarget : MonoBehaviour, IEditorOnly
    {
        /// <summary>入れる部品 (いちばん上のメニューの項目名 = 部品の GameObject の名前)。</summary>
        public string partName;

        /// <summary>入れ物の外 (ほかのメニューの中) へ動かした目印の置き場所 (アバターからの親のパス)。</summary>
        public string parentPath;

        /// <summary><see cref="parentPath"/> の中で、すぐ前にある項目の名前 (空 = 先頭)。</summary>
        public string afterName;

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
