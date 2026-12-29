using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>部品の中身が入る空のレイヤーの一覧。</summary>
    [AddComponentMenu("")]
    public sealed class MARebuildLayerSockets : MonoBehaviour, IEditorOnly
    {
        /// <summary>場所取りのステートの名前。</summary>
        public const string Placeholder = "(部品の中身が入る場所)";

        public VRCAvatarDescriptor.AnimLayerType layerType = VRCAvatarDescriptor.AnimLayerType.Base;
        [Tooltip("部品が中身を入れるレイヤー。部品が無ければビルドで消える。")]
        public List<string> layerNames = new List<string>();
        [Tooltip("部品が持ち主のステート「レイヤー/ステート」。持ち主 (MARebuildStateOwner) が居なければビルドで消える。")]
        public List<string> stateNames = new List<string>();
    }
}
