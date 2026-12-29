using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>メニュー項目 1 つ分のモーション。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/モーション (Motion)")]
    public sealed class MARebuildMotion : MonoBehaviour, IEditorOnly
    {
        [Serializable]
        public sealed class Entry
        {
            public VRCAvatarDescriptor.AnimLayerType layerType = VRCAvatarDescriptor.AnimLayerType.Base;
            public string layerName = "";
            [Tooltip("レイヤーのマスク (再生用の控え)。空なら全身。")]
            public AvatarMask mask;
            [Tooltip("入れる先のステート (サブの中なら「サブ/名前」)。")]
            public string state = "";
            [Tooltip("オン: ステートのモーションそのもの (エモート・手の形)。項目が無ければステートごと消える。\nオフ: ステートの中のブレンドツリーの 1 つ (姿勢)。")]
            public bool wholeState;
            [Tooltip("ブレンドツリーの中の番号 (しきい値)。")]
            public float threshold;
            public Motion motion;
            public float timeScale = 1f;
            public float cycleOffset;
            public bool childMirror;
            [Tooltip("ステートの左右反転 (再生用の控え)。")]
            public bool stateMirror;
        }

        public List<Entry> entries = new List<Entry>();
    }
}
