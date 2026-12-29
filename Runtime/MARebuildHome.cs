using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>部品の下にまとめた物の元の場所。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/元の場所")]
    public sealed class MARebuildHome : MonoBehaviour, IEditorOnly
    {
        public string parentPath = "";
        public int siblingIndex;
        public string objectName = "";
        public Vector3 localPosition;
        public Quaternion localRotation = Quaternion.identity;
        public Vector3 localScale = Vector3.one;
        /// <summary>部品の GameObject そのものが、この物を兼ねている。</summary>
        public bool onPart;
        /// <summary>onPart の物が元は非表示だった (hair_bob など)。</summary>
        public bool hiddenByRenderer;
        /// <summary>自分はオンだが、元は非表示の物の中にあって見えなかった (スマホのライトの面など)。</summary>
        public bool hiddenByParent;

#if UNITY_EDITOR
        void OnValidate() => hideFlags |= HideFlags.HideInInspector;
        void Reset() => hideFlags |= HideFlags.HideInInspector;
#endif
    }
}
