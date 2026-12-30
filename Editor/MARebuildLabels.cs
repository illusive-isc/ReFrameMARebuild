namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>「部品を選んで外す」に出す日本語の名前。アバターごとの設定 (<see cref="MARebuildAvatarDef.PartLabels"/>) から引く。</summary>
    internal static class MARebuildLabels
    {
        /// <summary>部品のパスの日本語の名前 (無ければ null)。</summary>
        internal static string Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            foreach (var def in MARebuildAvatars.All)
                if (def.PartLabels != null && def.PartLabels.TryGetValue(key, out var label)) return label;
            return null;
        }
    }
}
