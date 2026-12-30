using System;
using System.Collections.Generic;
using UnityEditor.Animations;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>1 体分の組み直しの定義 (配布物の GUID、ひな形、部品にするメニュー)。</summary>
    public sealed class MARebuildAvatarDef
    {
        public string Key;
        public string Label;
        /// <summary>ウィンドウのカードの色 (#RRGGBB)。</summary>
        public string Accent = "#CFC6DC";
        public string FolderGuid;
        public string PrefabGuid;
        public string FxGuid;
        public string Template;
        /// <summary>ひな形をまとめたファイル (.bytes) の GUID。空ならパッケージの Templates~/&lt;Template&gt;/ を使う。</summary>
        public string TemplateArchiveGuid;
        /// <summary>「部品を選んで外す」に出す日本語の名前 (部品のパス → 名前)。</summary>
        public Dictionary<string, string> PartLabels = new Dictionary<string, string>();
        public string TemplateVariantGuid;
        /// <summary>作る前の確認で示すアバターの利用規約のページ。</summary>
        public string TermsUrl;
        /// <summary>作る前の確認に並べる規約のリンク。</summary>
        public TermsLinkRow[] TermsLinks = new TermsLinkRow[0];
        /// <summary>同期パラメーターのビット幅を使われ方から決める。</summary>
        public bool OptimizeBitWidths;
        /// <summary>番号を Float の刻みで送っている姿勢の、刻みを送れる値に合わせ直す。</summary>
        public PoseRemap[] PoseRemaps = new PoseRemap[0];
        /// <summary>高さ調整などの 0〜1 のブレンドツリーの、上へ動ける幅を広げる。</summary>
        public HeightRange[] HeightRanges = new HeightRange[0];
        public string BaseName = "Base (MA)";
        public string TemplateCommonTreeGuid;
        public string TemplateFxGuid;
        public string[] UnitMenus = new string[0];
        /// <summary>この下の物は部品の下へ移さない (元の場所のまま)。</summary>
        public string[] KeepObjectsUnder = new string[0];
        /// <summary>自動では決まらない物の持ち主の指定。</summary>
        public System.Collections.Generic.Dictionary<string, string> ObjectUnits =
            new System.Collections.Generic.Dictionary<string, string>();
        /// <summary>どの部品のパラメーターも読まない木の枝 (元は「共通」) のカーブの持ち主の指定。</summary>
        public System.Collections.Generic.Dictionary<string, string> BranchOwners =
            new System.Collections.Generic.Dictionary<string, string>();
        /// <summary>いくつもの部品のパラメーターを読む木の枝の中の、カーブの持ち主の指定。</summary>
        public System.Collections.Generic.Dictionary<string, string> CurveOwners =
            new System.Collections.Generic.Dictionary<string, string>();
        /// <summary>部品の下に子として置かず、部品の GameObject そのものに持たせる物。</summary>
        public string[] ObjectsOnPart = new string[0];
        /// <summary>1 つのメッシュの一部がどの部品の物か。</summary>
        public MeshPartRule[] MeshParts = new MeshPartRule[0];
        /// <summary>アバター直下に残す物 (素体)。</summary>
        public string[] KeepAtRoot = new string[0];
        /// <summary>いくつもの機能が使う物を入れる部品 (メニューを持たない、外さない前提)。</summary>
        public string SharedPartName = "土台";
        /// <summary>土台の部品の GUID を決める名前 (空なら SharedPartName)。</summary>
        public string SharedPartGuidName;
        /// <summary>中継のコンストレイントをたたむ。</summary>
        public bool FoldRelayConstraints;
        /// <summary>アバター直下の素体 (KeepAtRoot の最後) のすぐ下へ移す物 (元のパス)。</summary>
        public string[] RootObjects = new string[0];
        /// <summary>物を移し終えた後、中が空 (子なし・Transform だけ) になっていれば消す物の名前。</summary>
        public string[] RemoveIfEmpty = new string[0];
        /// <summary>物を移し終えた後、部品の中に残る空の入れ物 (中も Transform だけ) のうち消す物の元のパス。</summary>
        public string[] RemoveHollowPaths = new string[0];
        /// <summary>生成したコントローラーから消すパラメーター。</summary>
        public string[] DropParameters = new string[0];
        /// <summary>動かす物がもう無く、いつもオフの Bool。</summary>
        public string[] AlwaysOffParameters = new string[0];
        /// <summary>どこからも行けないステートを消す FX の層。</summary>
        public string[] DropDeadStateLayers = new string[0];
        /// <summary>消す空の物の元のパス。</summary>
        public string[] DropObjects = new string[0];
        /// <summary>Gesture が見ているパラメーターの名前の直し。</summary>
        public Dictionary<string, string> GestureParameterFixes = new Dictionary<string, string>();
        /// <summary>Base の遷移のうち、オンとオフが逆に書かれている条件の直し。</summary>
        public BoolConditionFix[] BaseConditionFixes = new BoolConditionFix[0];
        /// <summary>アバターのアニメーター (Base / Gesture / FX など) と、部品に入らないパラメーターを、アバター記述子ではなく土台の部品の MA (Merge Animator の Replace・MA Parameters) で入れる。</summary>
        public bool BaseInShared;
        public string MainLayer = "MainCtrlTree";
        public string SplitParameter = "VRMode";
        public string CommonName = "共通";
        /// <summary>アニメーションから MA Shape Changer へ置き換えるシェイプキー (元の FX を Play で測って解いた組み方)。</summary>
        public ShapeRule[] ShapeRules = new ShapeRule[0];
        /// <summary>アニメーションから MA Blendshape Sync へ置き換えるシェイプキー。</summary>
        public SyncRule[] SyncRules = new SyncRule[0];
        public string MenuName = "メニュー";
        /// <summary>大項目のほかに、空プレハブにする部品 (部品のパス)。</summary>
        public string[] PrefabUnits = new string[0];
        /// <summary>部品のパスは 親/名前。</summary>
        public ItemUnit[] ItemUnits = new ItemUnit[0];
        /// <summary>大項目のプレハブを、別の大項目のプレハブの中に入れる。</summary>
        public System.Collections.Generic.Dictionary<string, string> UnitHomes =
            new System.Collections.Generic.Dictionary<string, string>();
        /// <summary>いちばん上のメニューの並びを元の順に固定する入れ物の名前 (アバター直下)。</summary>
        public string MenuOrderName = "メニューの並び";
        public string FxName = "paryi_FX (MA)";

        /// <summary>FX は分けないが、メニュー・Gesture・Action を部品にする大項目 (FX の割り振りではこの中のパラメーターを今までどおり土台扱い)。</summary>
        public string[] ExtraUnitMenus = new string[0];
        /// <summary>Gesture を部品ごとの上書きの層に分ける。</summary>
        public bool SplitGesture;
        /// <summary>Base のうち、部品ごとの差分に分ける層の名前。</summary>
        public string[] SplitBaseLayers = new string[0];
        /// <summary>Base には順番を保つ空の層だけを残し、ビルドで部品の中身を同じ名前の層へ戻す。</summary>
        public Dictionary<string, string[]> BaseLayerUnits = new Dictionary<string, string[]>();
        /// <summary>部品を外すと同期の枠も空く。</summary>
        public Dictionary<string, string> ExtraParamUnits = new Dictionary<string, string>();
        /// <summary>項目 1 つずつの部品 (<see cref="MARebuildMotion"/>) に分けるブレンドツリー。</summary>
        public MotionTree[] MotionTrees = new MotionTree[0];
        /// <summary>番号ごとに 1 つのステートになっている物 (エモート・手の形) のうち、項目 1 つずつに分けるパラメーター。</summary>
        public string[] ItemStateParams = new string[0];
        public Dictionary<string, string[]> StateOwners = new Dictionary<string, string[]>();
        /// <summary>Action を部品ごとの差分に分ける。</summary>
        public bool SplitAction;
        public string ActionLayer = "Action";
        /// <summary>独自の AFK を持たせる部品 (空なら AFK は分けない)。</summary>
        public string CustomAfkUnit = "";
        /// <summary>AFK の入口のステート (標準と同じ名前)。</summary>
        public string AfkEntryState = "Afk Init";
        /// <summary>独自の AFK の続きをたどるときに止まるステート (AFK から戻る先)。</summary>
        public string[] AfkStopStates = { "BlendOut", "WaitForActionOrAFK" };
        /// <summary>標準の AFK のループのステート名 (vrc_AvatarV3ActionLayer)。</summary>
        public string StandardAfkLoopState = "AFK";
        /// <summary>VRChat SDK の vrc_AvatarV3ActionLayer.controller。</summary>
        public string StandardActionGuid = "3e479eeb9db24704a828bffb15406520";
        /// <summary>部品の外にあって、その部品のアニメーションだけがオン・オフする物 (GameObject の表示・コンポーネントの有効) は、Variant で最初オフにする。</summary>
        public string[] KeepDefaultOn = new string[0];
        public string GestureName = "paryi_Gesture (MA)";
        public string ActionName = "paryi_Action (MA)";

        /// <summary>元の Action を見本と比べ、違いを塊へ振り分ける。</summary>
        public ActionChunk[] ActionChunks = new ActionChunk[0];
    }

    /// <summary>Action の違いの塊 (MARebuildActionDiff)。</summary>
    public sealed class ActionChunk
    {
        /// <summary>表示名 (差分のコントローラーの名前にも使う)。</summary>
        public string Name;
        /// <summary>差分を付ける部品のパス。</summary>
        public string Unit;
        /// <summary>どの塊にも当たらない違いを受け持つ (1 つだけ)。</summary>
        public bool Default;
        /// <summary>Unit を名前にした、メニューを持たない部品をアバター直下に作って差分を付ける (外せる)。</summary>
        public bool OwnPart;
        /// <summary>OwnPart の部品をアバター直下でなく土台の部品の中に置く。</summary>
        public bool InShared;
        /// <summary>OwnPart の部品を Action レイヤーの部品 (Playable Layers/Action レイヤー) の子に置く。</summary>
        public bool UnderAction;
        /// <summary>OwnPart の部品を、別の部品 (HomeUnit) のプレハブの中の HomePath の下に置く (いちばん後ろ)。</summary>
        public string HomeUnit;
        public string HomePath;
        /// <summary>差分を当てる順 (小さいほど先)。</summary>
        public int Order;
        /// <summary>この塊が Write Defaults を元の値にそろえる (Default の塊で、元の全部のステートが同じ値のとき)。</summary>
        public bool OwnsWriteDefaults;
        /// <summary>条件・パラメータードライバーにこのパラメーターが出てくる違いは、この塊。</summary>
        public string[] Params = new string[0];
        /// <summary>この Int パラメーターの、この範囲の値 (Min-1〜Max) を条件で使う違いは、この塊 (エモートの番号など)。</summary>
        public string RangeParam;
        public int RangeMin, RangeMax;
        /// <summary>RangeParam の値がこの一覧にちょうど一致する条件 (Equals / NotEqual) の違いは、この塊 (範囲より先に見る)。</summary>
        public int[] Values = new int[0];
        /// <summary>見本のこのステートから見本の中でたどれるステートは、この塊が丸ごと持つ (置き換え・消す)。</summary>
        public string[] SampleRootStates = new string[0];

        public ActionChunk(string name, string unit) { Name = name; Unit = unit; }
    }

    public sealed class BoolConditionFix
    {
        public string Layer, From, To, Parameter;
        public bool When;
    }
}

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>番号を Float の 0.01 刻みなどで送っている姿勢を、同期で丸められても値が変わらない刻み (符号なし Bits ビットの 1/(2^Bits-2)) に合わせ直す。</summary>
    public struct PoseRemap
    {
        public string Local;
        public string Synced;
        public float OldStep;
        public int Bits;

        public PoseRemap(string local, string synced, float oldStep, int bits)
        {
            Local = local;
            Synced = synced;
            OldStep = oldStep;
            Bits = bits;
        }

        public float Scale => 1f / (OldStep * ((1 << Bits) - 2));
    }

    /// <summary>0〜1 の Float で 2 つのクリップ (0 = 下の端、1 = 上の端) を混ぜるブレンドツリーの、既定値から上へ動ける幅を Up 倍にする。</summary>
    public struct HeightRange
    {
        public string Param;
        public float Up;
        public int Bits;

        public HeightRange(string param, float up, int bits)
        {
            Param = param;
            Up = up;
            Bits = bits;
        }
    }

    /// <summary>メニューの番号で選ぶブレンドツリー。</summary>
    public sealed class MotionTree
    {
        public readonly string Param, Layer;
        public readonly string[] States;

        public MotionTree(string param, string layer, params string[] states)
        {
            Param = param;
            Layer = layer;
            States = states;
        }
    }

    /// <summary>パラメーターの値の付け替え。</summary>
    internal sealed class ValueRemap
    {
        /// <summary>掛ける倍率 (Map が無いとき)。</summary>
        public float Scale = 1f;
        /// <summary>折れ線の付け替え (高さの範囲)。</summary>
        public Func<float, float> Map;
        /// <summary>0 より大きければ、書き込まれる値がすべて OldStep の刻みの上にある (番号)。</summary>
        public float OldStep;
        public float NewStep;
        /// <summary>高さの範囲 (ブレンドツリーを 3 点に作り替える)。</summary>
        public HeightRange? Height;
        public float HeightMid;
        public float HeightDefault;

        public float Apply(float v) => Map != null ? Map(v) : v < 0f ? v : v * Scale;

        public float Condition(AnimatorConditionMode mode, float t)
        {
            if (Map == null && t < 0f) return t;
            if (OldStep > 0f && (mode == AnimatorConditionMode.Greater || mode == AnimatorConditionMode.Less))
            {
                var x = t / OldStep;
                var k = mode == AnimatorConditionMode.Less ? Math.Ceiling(x - 1e-4) - 0.5 : Math.Floor(x + 1e-4) + 0.5;
                return (float)(k * NewStep);
            }
            return Apply(t);
        }

        public bool SameAs(ValueRemap o) => o != null && (Map != null || o.Map != null ? ReferenceEquals(this, o) || Map == o.Map : Math.Abs(Scale - o.Scale) <= 1e-6f);
    }

    /// <summary>規約のリンクの 1 行 (見出し + リンクの文言と URL の組、Note は行の下の小さい注記)。</summary>
    public struct TermsLinkRow
    {
        public string Label;
        public string[] Texts;
        public string[] Urls;
        public string Note;

        public TermsLinkRow(string label, string note, params string[] textUrl)
        {
            Label = label;
            Note = note;
            Texts = new string[textUrl.Length / 2];
            Urls = new string[textUrl.Length / 2];
            for (var i = 0; i < Texts.Length; i++)
            {
                Texts[i] = textUrl[i * 2];
                Urls[i] = textUrl[i * 2 + 1];
            }
        }
    }

    /// <summary>メッシュ Mesh のシェイプキー Shape を、既定値 Default + メニュー項目ごとの Shape Changer で表す。</summary>
    public struct ShapeRule
    {
        public string Mesh;
        public string Shape;
        public float Default;
        public ShapeOp[] Ops;

        public ShapeRule(string mesh, string shape, float def, params ShapeOp[] ops)
        {
            Mesh = mesh;
            Shape = shape;
            Default = def;
            Ops = ops;
        }
    }

    /// <summary>メッシュ Mesh の、シェイプキー Shape で動く部分の持ち主の部品 (全部そろっているときだけ残す)。</summary>
    public struct MeshPartRule
    {
        public string Mesh;
        public string Shape;
        public string[] Owners;

        public MeshPartRule(string mesh, string shape, params string[] owners)
        {
            Mesh = mesh;
            Shape = shape;
            Owners = owners;
        }
    }

    /// <summary>トグル Param のメニュー項目に置く Shape Changer (Delete か Set Value)。</summary>
    public struct ShapeOp
    {
        public string Param;
        public bool Delete;
        public float Value;
        /// <summary>トグルがオフのときに効く (MA の Shape Changer の「反転」)。</summary>
        public bool Inverted;

        public static ShapeOp Set(string param, float value) => new ShapeOp { Param = param, Value = value };
        public static ShapeOp SetWhenOff(string param, float value) => new ShapeOp { Param = param, Value = value, Inverted = true };
        public static ShapeOp Del(string param) => new ShapeOp { Param = param, Delete = true, Value = 100 };
    }

    /// <summary>親の部品 Parent のメニューの項目 Items (項目の名前) をまとめた部品 Name。</summary>
    public struct ItemUnit
    {
        public string Parent;
        public string Name;
        public string[] Items;

        public ItemUnit(string parent, string name, params string[] items)
        {
            Parent = parent;
            Name = name;
            Items = items;
        }
    }

    /// <summary>Targets のシェイプキー Shapes を Source のものに合わせる (Blendshape Sync)。</summary>
    public struct SyncRule
    {
        public string Source;
        public string[] Targets;
        public string[] Shapes;
    }
}
