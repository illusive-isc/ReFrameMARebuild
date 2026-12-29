using System.Collections.Generic;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>アバターのアニメーターの 1 枚のレイヤーへ、差分のコントローラー (patch の最初のレイヤー) のステートを差し込む。</summary>
    [AddComponentMenu("ReFrame MA Rebuild/アニメーターの差分 (Animator Patch)")]
    public sealed class MARebuildAnimatorPatch : MonoBehaviour, IEditorOnly
    {
        [Tooltip("差し込む先のアニメーター (Playable Layer)。")]
        public VRCAvatarDescriptor.AnimLayerType layerType = VRCAvatarDescriptor.AnimLayerType.Action;

        [Tooltip("差し込む先のレイヤー名。空なら最初のレイヤー。")]
        public string layerName = "Action";

        [Tooltip("差分のコントローラー。最初のレイヤーのステートを差し込む。パラメーターも足す。")]
        public RuntimeAnimatorController patch;

        [Tooltip("中身を差分のもので置き換えるステート (名前、サブの中なら「サブ/名前」)。")]
        public List<string> replaceStates = new List<string>();

        [Tooltip("アバター側から消すステート (入ってくる遷移も消す)。")]
        public List<string> removeStates = new List<string>();

        [Tooltip("当てる順 (小さいほど先)。同じなら階層の順。")]
        public int order;

        [Tooltip("中身 (モーション・ビヘイビア・設定) だけを差分のもので置き換えるステート。出ていく遷移はアバター側のまま。")]
        public List<string> replaceContentStates = new List<string>();

        [Tooltip("アバター側から消す遷移「ステート|行き先|条件」(行き先は Exit も可、条件は「パラメーター モード しきい値」を & でつなぐ)。")]
        public List<string> removeTransitions = new List<string>();

        [Tooltip("オン: つなぎ目の遷移をアバター側の遷移の後ろに足す (アバター側の並びは変えない)。名前が「~ステート|行き先|条件」の遷移は、アバター側の同じ遷移をその場で置き換える。つなぎ目のビヘイビアは足す。\nオフ: 今までどおり (番号順に並べ直す)。")]
        public bool keepTargetOrder;

        [Tooltip("-1: 変えない / 0: レイヤーの全部のステートの Write Defaults をオフ / 1: オン (差分を当てる前のステートに)。")]
        public int writeDefaults = -1;

        [Tooltip("中身 (モーション) をメニューの項目 (MARebuildMotion) が持つステート。項目が無ければビルドで消える。")]
        public List<string> itemStates = new List<string>();

        [Tooltip("オン: 差分のコントローラーの全部のレイヤーを、アバター側の同じ名前の空のレイヤーへ丸ごと入れる (順番・重み・マスクはアバター側)。ほかの設定は使わない。")]
        public bool wholeLayers;
    }
}
