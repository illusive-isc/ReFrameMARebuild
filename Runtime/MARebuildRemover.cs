using System;
using System.Collections.Generic;
using UnityEngine;
using VRC.SDKBase;

namespace jp.illusive_isc.ReFrame.MARebuild
{
    /// <summary>「部品を選んで外す」(<see cref="MARebuildRemoverTool"/>) で外した物の一覧。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class MARebuildRemover : MonoBehaviour, IEditorOnly
    {
        [Serializable]
        public sealed class Entry
        {
            public string key = "";
            public bool wasActive = true;
            public string tag = "Untagged";
        }

        public List<Entry> entries = new List<Entry>();
    }
}
