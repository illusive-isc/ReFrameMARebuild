using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>この部品があるときだけ残すステート。</summary>
    [AddComponentMenu("")]
    public sealed class MARebuildStateOwner : MonoBehaviour, IEditorOnly
    {
        public VRCAvatarDescriptor.AnimLayerType layerType = VRCAvatarDescriptor.AnimLayerType.Base;
        [Tooltip("「レイヤー/ステート」")]
        public List<string> stateNames = new List<string>();
    }
}
