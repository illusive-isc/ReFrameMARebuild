using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>部品の物の置き場 (どの部品の物か)。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/物の置き場")]
    public sealed class MARebuildSlot : MonoBehaviour, IEditorOnly
    {
        public string unitPath = "";

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
