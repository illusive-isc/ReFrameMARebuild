using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>Action の登録先。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/Action の登録先")]
    public sealed class MARebuildActionHost : MonoBehaviour, IEditorOnly
    {
    }
}
