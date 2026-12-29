using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>いちばん上のメニューの並びの入れ物の目印。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/メニューの並び")]
    public sealed class MARebuildMenuOrder : MonoBehaviour, IEditorOnly
    {
        /// <summary>ボタンで作った動かせる入れ物 (シーンの追加オブジェクト)。</summary>
        public bool movable;
    }
}
