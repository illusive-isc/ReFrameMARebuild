using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>作るときに消した入れ物 (中を部品へ移して空になった物、def.RemoveIfEmpty) の元の場所。</summary>
    [AddComponentMenu("")]
    public sealed class MARebuildRemovedParent : MonoBehaviour, IEditorOnly
    {
        public string path = "";
        public int siblingIndex;
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localScale = Vector3.one;

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
