using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>どのアバターを作る・作り直すかを選ぶウィンドウ。</summary>
    internal sealed class MARebuildWindow : EditorWindow
    {
        const string StylePath = "Packages/jp.illusive-isc.reframe-ma-rebuild/Editor/UI/MARebuildWindow.uss";

        readonly HashSet<string> _on = new HashSet<string>();
        readonly HashSet<string> _animationsOnly = new HashSet<string>();
        readonly Dictionary<string, (bool ok, string text)> _results = new Dictionary<string, (bool ok, string text)>();
        List<(MARebuildAvatarDef def, MARebuildTargetState state)> _states;
        static readonly string[] FontNames = { "Yu Gothic UI", "Meiryo UI", "Meiryo", "Hiragino Sans", "Noto Sans CJK JP" };
        static FontAsset _font;
        VisualElement _list, _footer;
        bool _muted;

        [MenuItem("Tools/ReFrame MA Rebuild/アバターを選んで作る・作り直す", false, 0)]
        internal static void Open()
        {
            var w = GetWindow<MARebuildWindow>(true, "ReFrame MA Rebuild", true);
            w.minSize = new Vector2(500, 420);
            w.Refresh(true);
            w.Draw();
        }

        void OnEnable() => Refresh(true);

        void OnFocus()
        {
            Refresh(false);
            Draw();
        }

        void OnProjectChange()
        {
            Refresh(false);
            Draw();
        }

        /// <summary>状態を読み直す。</summary>
        void Refresh(bool select)
        {
            var before = _states;
            _states = MARebuildInstaller.States();
            _muted = MARebuildInstaller.Muted;
            foreach (var (def, state) in _states)
            {
                var old = before == null ? state : before.First(x => x.def.Key == def.Key).state;
                if (old != state && state != MARebuildTargetState.Ready) _results.Remove(def.Key);
                if (!CanBuild(state)) _on.Remove(def.Key);
                else if ((select || old != state) && state != MARebuildTargetState.Ready) _on.Add(def.Key);
            }
        }

        static bool CanBuild(MARebuildTargetState s) =>
            s == MARebuildTargetState.NotCreated || s == MARebuildTargetState.VariantLost || s == MARebuildTargetState.Ready;

        static string StateText(MARebuildTargetState s)
        {
            switch (s)
            {
                case MARebuildTargetState.Missing: return "入っていません";
                case MARebuildTargetState.Incomplete: return "ファイルが足りません";
                case MARebuildTargetState.NotCreated: return "まだ作っていません";
                case MARebuildTargetState.VariantLost: return "作ったプレハブが見つかりません";
                default: return "作成済み";
            }
        }

        void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(StylePath);
            if (style != null) root.styleSheets.Add(style);
            root.AddToClassList("mar-root");
            ApplyFont();
            root.Add(Text("どの子を組み直す？", "mar-title"));
            root.Add(Text("元のプレハブはそのまま、隣に作ります", "mar-sub"));
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("mar-list");
            root.Add(scroll);
            _list = scroll.contentContainer;
            _footer = new VisualElement();
            root.Add(_footer);
            root.schedule.Execute(ApplyFont).Every(500);
            Draw();
        }

        /// <summary>日本語のフォントを当てる (文字の画像が片づけられていたら作り直す)。</summary>
        void ApplyFont()
        {
            if (_font == null || _font.material == null || _font.atlasTextures.Any(t => t == null))
            {
                var installed = new HashSet<string>(Font.GetOSInstalledFontNames());
                var name = FontNames.FirstOrDefault(installed.Contains);
                _font = name == null ? null : FontAsset.CreateFontAsset(name, "");
                if (_font == null) return;
            }
            _font.hideFlags = _font.material.hideFlags = HideFlags.HideAndDontSave;
            foreach (var t in _font.atlasTextures) t.hideFlags = HideFlags.HideAndDontSave;
            if (rootVisualElement.style.unityFontDefinition.value.fontAsset != _font)
                rootVisualElement.style.unityFontDefinition = new StyleFontDefinition(_font);
        }

        /// <summary>今の状態で描き直す。</summary>
        void Draw()
        {
            ApplyFont();
            if (_list == null || _states == null) return;
            _list.Clear();
            _footer.Clear();
            if (_states.Count == 0)
                _list.Add(new HelpBox("アバターの設定が入っていません。使いたいアバター用の ReFrame MA Rebuild の unitypackage を入れてください。", HelpBoxMessageType.Warning));
            else if (_states.All(x => x.state == MARebuildTargetState.Missing))
                _list.Add(new HelpBox("対応するアバターがプロジェクトにありません。アバターの unitypackage を入れてください。", HelpBoxMessageType.Warning));
            foreach (var (def, state) in _states) _list.Add(Card(def, state));
            DrawFooter();
        }

        static Label Text(string text, params string[] classes)
        {
            var l = new Label(text);
            foreach (var c in classes) l.AddToClassList(c);
            return l;
        }

        static VisualElement Box(string cls)
        {
            var v = new VisualElement();
            v.AddToClassList(cls);
            return v;
        }

        static void Border(VisualElement v, Color c) =>
            v.style.borderLeftColor = v.style.borderRightColor = v.style.borderTopColor = v.style.borderBottomColor = c;

        static VisualElement Check(bool on, Color color)
        {
            var v = Box("mar-check");
            Border(v, color);
            if (!on) return v;
            v.style.backgroundColor = color;
            v.Add(Text("✓", "mar-mark"));
            return v;
        }

        VisualElement Card(MARebuildAvatarDef def, MARebuildTargetState state)
        {
            if (!ColorUtility.TryParseHtmlString(def.Accent, out var color)) color = Color.gray;
            var dark = new Color(0.176f, 0.169f, 0.188f);
            var can = CanBuild(state);
            var on = can && _on.Contains(def.Key);

            var card = Box("mar-card");
            var stripe = Box("mar-stripe");
            stripe.style.backgroundColor = color;
            card.Add(stripe);
            card.EnableInClassList("mar-card--off", !can);
            if (can)
                card.AddManipulator(new Clickable(() =>
                {
                    if (!_on.Remove(def.Key)) _on.Add(def.Key);
                    Draw();
                }));

            card.Add(Check(on, color));
            var pic = Box("mar-pic");
            Border(pic, color);
            var shoot = state != MARebuildTargetState.Missing && MARebuildPortrait.Pending(def);
            var face = state == MARebuildTargetState.Missing || shoot ? null : MARebuildPortrait.Get(def);
            if (shoot)
                pic.schedule.Execute(() =>
                {
                    MARebuildPortrait.Get(def);
                    Draw();
                }).ExecuteLater(100);
            if (face != null) pic.style.backgroundImage = face;
            else
            {
                var q = Text("?");
                q.style.color = color;
                pic.Add(q);
            }
            card.Add(pic);

            var body = Box("mar-body");
            card.Add(body);
            body.Add(Text(def.Label, "mar-name"));
            var chip = Text(StateText(state), "mar-chip");
            if (can && state != MARebuildTargetState.Ready)
            {
                chip.style.backgroundColor = color;
                chip.style.color = dark;
            }
            body.Add(chip);
            if (state == MARebuildTargetState.Incomplete) body.Add(Text(def.Label + " の unitypackage を入れ直してください。", "mar-note"));
            if (state != MARebuildTargetState.Ready) body.Add(Terms(def, color));
            else if (on)
            {
                body.Add(Modes(def, color, dark));
                body.Add(Text(_animationsOnly.Contains(def.Key) ? "プレハブと部品に加えた変更は残ります。" : "プレハブと部品に加えた変更は消えます。", "mar-note"));
            }
            if (_results.TryGetValue(def.Key, out var r))
            {
                var note = Text(r.text, "mar-note");
                note.style.color = r.ok ? color : new Color(1f, 0.55f, 0.5f);
                body.Add(note);
            }

            if (state == MARebuildTargetState.Ready)
            {
                var pick = new Button(() => Ping(def)) { text = "選ぶ", tooltip = "Project ウィンドウで、作ったプレハブを選びます" };
                pick.AddToClassList("mar-button");
                pick.AddToClassList("mar-button--mini");
                Border(pick, color);
                card.Add(pick);
            }
            return card;
        }

        /// <summary>全部作り直すか、アニメーションだけかの切り替え。</summary>
        VisualElement Modes(MARebuildAvatarDef def, Color color, Color dark)
        {
            var seg = Box("mar-seg");
            Border(seg, color);
            for (var i = 0; i < 2; i++)
            {
                var only = i == 1;
                var item = Text(only ? "アニメーションだけ" : "全部作り直す", "mar-seg-item");
                if (_animationsOnly.Contains(def.Key) == only)
                {
                    item.style.backgroundColor = color;
                    item.style.color = dark;
                }
                OnPress(item, () =>
                {
                    if (only) _animationsOnly.Add(def.Key); else _animationsOnly.Remove(def.Key);
                    Draw();
                });
                seg.Add(item);
            }
            return seg;
        }

        /// <summary>カードの選択を切り替えずに押せるようにする。</summary>
        static void OnPress(VisualElement v, System.Action action)
        {
            v.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
            v.RegisterCallback<PointerUpEvent>(e =>
            {
                e.StopPropagation();
                action();
            });
        }

        static VisualElement Terms(MARebuildAvatarDef def, Color color)
        {
            var box = new VisualElement();
            var rows = def.TermsLinks != null && def.TermsLinks.Length > 0 ? def.TermsLinks
                : string.IsNullOrEmpty(def.TermsUrl) ? new TermsLinkRow[0]
                : new[] { new TermsLinkRow("商品ページ", null, def.TermsUrl, def.TermsUrl) };
            var line = Box("mar-row");
            box.Add(line);
            foreach (var r in rows)
                for (var i = 0; i < r.Texts.Length; i++)
                {
                    var url = r.Urls[i];
                    var link = Text(r.Texts.Length > 1 ? r.Label + " " + r.Texts[i] : r.Label, "mar-link");
                    link.tooltip = r.Texts[i] + "\n" + url + (string.IsNullOrEmpty(r.Note) ? "" : "\n" + r.Note);
                    link.style.color = color;
                    link.style.borderBottomColor = color;
                    OnPress(link, () => Application.OpenURL(url));
                    line.Add(link);
                }
            return box;
        }

        void DrawFooter()
        {
            var picked = _states.Where(x => _on.Contains(x.def.Key) && CanBuild(x.state)).ToList();
            if (picked.Any(x => x.state != MARebuildTargetState.Ready))
                _footer.Add(Text("利用規約と特記事項を守れる方だけ、作ってください", "mar-terms"));
            var buttons = Box("mar-buttons");
            _footer.Add(buttons);
            var verb = picked.Count > 0 && picked.All(x => x.state != MARebuildTargetState.NotCreated) ? "作り直す" : "作る";
            var go = new Button(() => EditorApplication.delayCall += () => Build(picked)) { text = picked.Count == 0 ? "選んでください" : "選んだ " + picked.Count + " 体を" + verb };
            go.AddToClassList("mar-button");
            go.AddToClassList("mar-button--go");
            go.SetEnabled(picked.Count > 0);
            buttons.Add(go);
            var close = new Button(Close) { text = "閉じる" };
            close.AddToClassList("mar-button");
            close.AddToClassList("mar-button--close");
            buttons.Add(close);

            var mute = Box("mar-mute");
            mute.tooltip = "Tools → ReFrame MA Rebuild → アバターを選んで作る・作り直す から、いつでも開けます";
            mute.Add(Check(_muted, new Color(0.812f, 0.776f, 0.863f)));
            mute.Add(Text("起動時に通知しない"));
            mute.AddManipulator(new Clickable(() =>
            {
                MARebuildInstaller.Muted = _muted = !_muted;
                Draw();
            }));
            _footer.Add(mute);
        }

        void Build(List<(MARebuildAvatarDef def, MARebuildTargetState state)> picked)
        {
            var lose = picked.Where(x => x.state == MARebuildTargetState.Ready && !_animationsOnly.Contains(x.def.Key)).Select(x => x.def.Label).ToList();
            if (lose.Count > 0 && !EditorUtility.DisplayDialog("ReFrame MA Rebuild",
                    string.Join("・", lose) + " を全部作り直します。プレハブと部品に加えた変更は消えます。", "作り直す", "やめる")) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
            {
                EditorUtility.DisplayDialog("ReFrame MA Rebuild", "Play 中とコンパイル中は作れません。", "OK");
                return;
            }
            Run(picked);
        }

        internal void Run(List<(MARebuildAvatarDef def, MARebuildTargetState state)> picked)
        {
            _results.Clear();
            MARebuildAvatarDef last = null;
            foreach (var (def, state) in picked)
            {
                var ok = MARebuildInstaller.Build(def, state, _animationsOnly.Contains(def.Key));
                var path = MARebuildGuid.PathOf(def.TemplateVariantGuid);
                _results[def.Key] = ok
                    ? (true, (state == MARebuildTargetState.NotCreated ? "作りました: " : "作り直しました: ") + path)
                    : (false, "失敗しました。コンソールのエラーを見てください。");
                if (!ok) continue;
                _on.Remove(def.Key);
                last = def;
            }
            Refresh(false);
            Draw();
            if (last != null) Ping(last);
        }

        static void Ping(MARebuildAvatarDef def)
        {
            var a = AssetDatabase.LoadAssetAtPath<GameObject>(MARebuildGuid.PathOf(def.TemplateVariantGuid));
            if (a == null) return;
            Selection.activeObject = a;
            EditorGUIUtility.PingObject(a);
        }
    }
}
