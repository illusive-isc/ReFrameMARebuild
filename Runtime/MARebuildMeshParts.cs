using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>1 つのメッシュにまとまっている物 (アクセ・サイドの髪・袖など) の、どの部分がどの部品の物か。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SkinnedMeshRenderer))]
    [AddComponentMenu("")]
    public sealed class MARebuildMeshParts : MonoBehaviour, IEditorOnly
    {
        [Serializable]
        public sealed class Part
        {
            /// <summary>この部分を隠すシェイプキー。</summary>
            public string shape = "";
            /// <summary>持ち主の部品の鍵 (全部そろっているときだけ残す)。</summary>
            public List<string> owners = new List<string>();
        }

        public List<Part> parts = new List<Part>();
    }
}
