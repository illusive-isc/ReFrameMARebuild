using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>「部品を選んで外す」のプレハブに付ける目印。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("ReFrame MA Rebuild/部品を選んで外す")]
    public sealed class MARebuildRemoverTool : MonoBehaviour, IEditorOnly
    {
    }
}
