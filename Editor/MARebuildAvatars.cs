using System;
using System.Collections.Generic;
using System.Linq;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>
    /// 組み直せるアバターの一覧。アバターごとの設定 (別に入れるスクリプト) が、読み込まれたときに <see cref="Register"/> で足す。
    /// </summary>
    public static class MARebuildAvatars
    {
        static readonly List<MARebuildAvatarDef> Defs = new List<MARebuildAvatarDef>();

        /// <summary>登録されているアバター (Key の順)。</summary>
        public static IReadOnlyList<MARebuildAvatarDef> All => Defs;

        /// <summary>アバターの設定を足す。同じ Key があれば入れ替える。</summary>
        public static void Register(MARebuildAvatarDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.Key)) throw new ArgumentException("Key の無い設定は登録できません。");
            Defs.RemoveAll(d => d.Key == def.Key);
            Defs.Add(def);
            Defs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        }

        /// <summary>親のメニューの中の項目を 1 つずつ項目の部品にする (部品の名前 = 項目の名前)。</summary>
        public static ItemUnit[] Each(string parent, params string[] items) => items.Select(i => new ItemUnit(parent, i, i)).ToArray();
    }
}
