using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>メニューを入れる物 (MA Menu Installer と同じ GameObject) の鍵。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class MARebuildMenuSource : MonoBehaviour, IEditorOnly
    {
        public string key = "";

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
