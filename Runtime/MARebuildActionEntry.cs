using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>Action への登録。</summary>
    [AddComponentMenu("ReFrame MA Rebuild/Action への登録")]
    public sealed class MARebuildActionEntry : MonoBehaviour, IEditorOnly
    {
        [Tooltip("登録の名前 (AFK・エモートなど)。")]
        public string entryName = "";
        [Tooltip("差し込むステートを持つコントローラー (最初のレイヤー)。")]
        public RuntimeAnimatorController patch;
        [Tooltip("当てる順 (小さいほど先)。同じなら階層の順。")]
        public int order;
        [HideInInspector] public string layerName = "Action";
        [Tooltip("中身と出ていく遷移を置き換えるステート。")]
        public List<string> replaceStates = new List<string>();
        [Tooltip("消すステート。")]
        public List<string> removeStates = new List<string>();
        [Tooltip("中身だけを置き換えるステート (遷移は Action 側のまま)。")]
        public List<string> replaceContentStates = new List<string>();
        [Tooltip("消す遷移「ステート|行き先|条件」。")]
        public List<string> removeTransitions = new List<string>();
        [Tooltip("オン: 足す遷移を Action 側の遷移の後ろに足す (並びを変えない)。")]
        public bool keepTargetOrder = true;
        [Tooltip("-1: 変えない / 0: Action の全部のステートの Write Defaults をオフ / 1: オン。")]
        public int writeDefaults = -1;

        [Tooltip("中身 (モーション) をメニューの項目 (MARebuildMotion) が持つステート。項目が無ければビルドで消える。")]
        public List<string> itemStates = new List<string>();
    }
}
