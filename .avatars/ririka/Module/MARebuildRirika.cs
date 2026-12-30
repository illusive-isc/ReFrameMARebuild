using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using jp.illusive_isc.ReFrame.MARebuild.Editor;

namespace jp.illusive_isc.ReFrame.MARebuild.Avatars
{
    /// <summary>りりか (IKUSIA) の組み直しの設定。ReFrame MA Rebuild のコアに登録する。</summary>
    [InitializeOnLoad]
    static class MARebuildRirika
    {
        static MARebuildRirika() => MARebuildAvatars.Register(Def());

        static ItemUnit[] Each(string parent, params string[] items) => MARebuildAvatars.Each(parent, items);

        static MARebuildAvatarDef Def() =>
            new MARebuildAvatarDef
            {
                TemplateArchiveGuid = "2994a5923e648a5e04313bf435c9ab3e",
                Key = "ririka",
                Label = "りりか",
                Accent = "#F29AB2",
                FolderGuid = "4256e5964b4077140a9cd0e9366dbe8c",
                PrefabGuid = "ad44ac2e3d055034da3e6760294c8bea",
                FxGuid = "6ec3e46fdb4814d458625e1ba58e10f0",
                Template = "ririka",
                TemplateVariantGuid = "52d5c04e3049b136411c7a2be7356292",
                TermsUrl = "https://booth.pm/ja/items/6373683",
                OptimizeBitWidths = true,
                PoseRemaps = new[]
                {
                    new PoseRemap("paryi_change_Standing", "paryi_change_Standing_M", 0.01f, 5),
                    new PoseRemap("paryi_change_Crouching", "paryi_change_Crouching_M", 0.01f, 5),
                    new PoseRemap("paryi_change_Prone", "paryi_change_Prone_M", 0.01f, 5),
                    new PoseRemap("paryi_floating", "paryi_floating_M", 0.01f, 6),
                    new PoseRemap("paryi_chang_Loco_M", "paryi_chang_Loco", 0.01f, 7),
                },
                BaseName = "paryi_Loco (MA)",
                TermsLinks = new[]
                {
                    new TermsLinkRow("利用規約", null, "利用規約 (日本語)", "https://drive.google.com/file/d/1KpzIak2-PxSsn9QRl_oYb5Egjh6DHzz0/view?usp=sharing"),
                    new TermsLinkRow("特記事項", null,
                        "特記事項 (Google ドキュメント)", "https://docs.google.com/document/d/1ktqOVhCCsX8UtKxNlodk2YI8O6HeS38Yz12HwpxY9zM/edit?usp=sharing"),
                    new TermsLinkRow("商品ページ", null, "BOOTH: りりか", "https://booth.pm/ja/items/6373683"),
                    new TermsLinkRow("規約のひな形", null, "VN3 ライセンス", "https://www.vn3.org/"),
                },
                TemplateCommonTreeGuid = "37cb0539080a8e227e9dadd59a6bed2b",
                TemplateFxGuid = "4efb4639b90870cda95cb13db0730a1f",
                UnitMenus = new[] { "closet", "Gimmick", "Particle", "Jump&Dash" },
                ExtraUnitMenus = new[] { "IKUSIA_emote" },
                SplitGesture = true,
                SplitBaseLayers = new[] { "hand animetion" },
                BaseLayerUnits = new Dictionary<string, string[]>
                {
                    ["IKUSIA_emote/IKUSIA_Loco"] = new[] { "takasa", "posespace", "takasalimit", "pose", "pose_reset", "motioncontrl", "defo", "Action_Mode_off", "Copy_SetVew_Loco", "Copy_SetVew_Loco_Reset" },
                    ["IKUSIA_emote/姿勢変更/standing"] = new[] { "Copy_SetVew_standing" },
                    ["IKUSIA_emote/姿勢変更/crouching"] = new[] { "Copy_SetVew_Crouching" },
                    ["IKUSIA_emote/姿勢変更/prone"] = new[] { "Copy_SetVew_Prone" },
                    ["IKUSIA_emote/姿勢変更/floating"] = new[] { "Copy_SetVew_huyuu" },
                    ["IKUSIA_emote/姿勢変更/allreset"] = new[] { "All_reset" },
                },
                MotionTrees = new[]
                {
                    new MotionTree("paryi_change_Standing", "Locomotion", "standing", "standingMirror"),
                    new MotionTree("paryi_change_Crouching", "Locomotion", "Crouching", "Crouching_Mirror"),
                    new MotionTree("paryi_change_Prone", "Locomotion", "Prone", "Prone_Mirror"),
                    new MotionTree("paryi_floating", "Locomotion", "huyuu_standing", "huyuu_Mirror"),
                    new MotionTree("paryi_chang_Loco", "pose", "Loco", "Loco_Mirror"),
                },
                ItemStateParams = new[] { "VRCEmote", "hand_animation" },
                StateOwners = new Dictionary<string, string[]>
                {
                    ["IKUSIA_emote/姿勢変更/standing"] = new[] { "Locomotion/standingMirror" },
                    ["IKUSIA_emote/姿勢変更/crouching"] = new[] { "Locomotion/Crouching_Mirror" },
                    ["IKUSIA_emote/姿勢変更/prone"] = new[] { "Locomotion/Prone_Mirror" },
                    ["IKUSIA_emote/姿勢変更/floating"] = new[] { "Locomotion/huyuu_standing", "Locomotion/huyuu_Mirror" },
                    ["Jump&Dash"] = new[] { "Locomotion/ColliderJump" },
                },
                ExtraParamUnits = new Dictionary<string, string>
                {
                    ["paryi_change_Standing_M"] = "IKUSIA_emote/姿勢変更/standing",
                    ["paryi_change_Crouching_M"] = "IKUSIA_emote/姿勢変更/crouching",
                    ["paryi_change_Prone_M"] = "IKUSIA_emote/姿勢変更/prone",
                    ["paryi_floating_M"] = "IKUSIA_emote/姿勢変更/floating",
                },
                SplitAction = true,
                CustomAfkUnit = "IKUSIA_emote",
                ActionChunks = new[]
                {
                    new ActionChunk("標準エモート", "標準エモート") { Default = true, Order = -100, OwnsWriteDefaults = true, OwnPart = true, HomeUnit = "IKUSIA_emote", HomePath = "姿勢変更" },
                    new ActionChunk("AFK", "AFK (Action)") { Params = new[] { "paryi_AFK", "InStation", "AFK2" }, SampleRootStates = new[] { "Afk Init" }, OwnPart = true, HomeUnit = "IKUSIA_emote", HomePath = "姿勢変更" },
                    new ActionChunk("エモート nyan&sit", "IKUSIA_emote/姿勢変更/VRCEmote/nyan&sit") { RangeParam = "VRCEmote", Values = new[] { 15, 16, 17, 18, 19, 20, 21, 22 } },
                    new ActionChunk("エモート mesugaki", "IKUSIA_emote/姿勢変更/VRCEmote/mesugaki") { RangeParam = "VRCEmote", Values = new[] { 23, 24, 25, 26, 27, 28, 29, 30 } },
                    new ActionChunk("エモート genki", "IKUSIA_emote/姿勢変更/VRCEmote/genki") { RangeParam = "VRCEmote", Values = new[] { 31, 32, 33, 34, 35, 36, 37, 38 } },
                    new ActionChunk("エモート piece", "IKUSIA_emote/姿勢変更/VRCEmote/piece") { RangeParam = "VRCEmote", Values = new[] { 39, 40, 41, 42, 43, 44, 45, 46 } },
                    new ActionChunk("エモート piece2", "IKUSIA_emote/姿勢変更/VRCEmote/piece2") { RangeParam = "VRCEmote", Values = new[] { 47, 48, 49, 50, 51, 52, 53, 54 } },
                    new ActionChunk("エモート etc..", "IKUSIA_emote/姿勢変更/VRCEmote/etc..") { RangeParam = "VRCEmote", Values = new[] { 9, 10, 11, 12, 13, 14, 55, 56 } },
                    new ActionChunk("エモート", "IKUSIA_emote/姿勢変更/VRCEmote") { RangeParam = "VRCEmote", RangeMin = 9, RangeMax = 56 },
                    new ActionChunk("左右反転", "IKUSIA_emote/姿勢変更/VRCEmote/Mirror") { Params = new[] { "EmoteMirror" } },
                },
                KeepObjectsUnder = new string[0],
                KeepAtRoot = new[] { "Armature", "Body", "body_b" },
                SharedPartName = "Playable Layers",
                SharedPartGuidName = "土台",
                FoldRelayConstraints = true,
                RootObjects = new[] { "Advanced/AvatarHight" },
                RemoveIfEmpty = new[] { "Advanced" },
                RemoveHollowPaths = new[] { "Advanced/Particle", "Advanced/Gimmick2", "Advanced/food" },
                DropParameters = new[]
                {
                    "AngularY", "TrackingType", "TrackingToggle", "LocomotionMode", "Viseme", "Object6", "blink", "up", "down", "test", "Camera_eye_hide",
                    "AFK2", "takasaiji", "Paryi_KeyJump", "Paryi_KeySpeed",
                },
                AlwaysOffParameters = new[] { "Paryi_KeyJump", "Paryi_KeySpeed" },
                DropDeadStateLayers = new[] { "ColliderCtrl", "LeftHand", "RightHand" },
                DropObjects = new[] { "Advanced/Particle/7/3", "Advanced/Particle/7/5" },
                GestureParameterFixes = new Dictionary<string, string> { { "beer", "drink" } },
                BaseConditionFixes = new[]
                {
                    new BoolConditionFix { Layer = "Locomotion", From = "Crouching_Mirror", To = "standingMirror", Parameter = "paryi_change_Mirror_S", When = true },
                },
                BaseInShared = true,
                ObjectUnits =
                {
                    { "hair_main", "closet/Hair" },
                    { "cloth_Accessories", "closet/acce" },
                    { "Bra", "closet/cloth" },
                    { "Advanced/Hair rotation", "closet/Hair" },
                    { "Advanced/Ground", "closet/cloth/tail off" },
                },
                BranchOwners =
                {
                    { "Armature/Hips/Spine/Chest/Neck/Head/Hair_root/long_root", "closet/Hair" },
                },
                CurveOwners =
                {
                    { "Outer", "closet/cloth/outer on" },
                    { "Bag", "closet/cloth/bag off" },
                    { "Armature/Hips/Spine/Chest/Z_Bag_root", "closet/cloth/bag off" },
                    { "hair_back_long", "closet/Hair/hair long" },
                    { "Armature/Hips/Spine/Chest/Neck/Head/Hair_root/long_root/long_root.003/long_root.001", "closet/Hair/hair long" },
                },
                ObjectsOnPart = new[]
                {
                    "cloth_Accessories", "Outer", "Bag", "Tail", "cover_arm", "Cloth", "Over knee socks", "Boots", "Bra",
                    "hair_main", "hair_back_long", "hair_bob",
                },
                MeshParts = new[]
                {
                    new MeshPartRule("cloth_Accessories", "earring", "closet/acce/head acce"),
                    new MeshPartRule("cloth_Accessories", "ribbon", "closet/acce/head acce", "closet/Hair/side off"),
                    new MeshPartRule("cloth_Accessories", "hairpin", "closet/acce/head acce", "closet/Hair/side off"),
                    new MeshPartRule("cloth_Accessories", "back ribbon", "closet/acce/head acce", "closet/Hair/hair long"),
                    new MeshPartRule("cloth_Accessories", "wing", "closet/acce/wing acce"),
                    new MeshPartRule("cloth_Accessories", "choker", "closet/acce/neck acce"),
                    new MeshPartRule("cloth_Accessories", "Leg_acce", "closet/acce/leg acce"),
                    new MeshPartRule("hair_main", "side_off", "closet/Hair/side off"),
                    new MeshPartRule("hair_main", "twintail_on", "closet/Hair/twintail"),
                    new MeshPartRule("hair_back_long", "back_long_twin_off", "closet/Hair/long bob twin off"),
                    new MeshPartRule("hair_bob", "bob_twin_off", "closet/Hair/long bob twin off"),
                    new MeshPartRule("Cloth", "Sleeve_off", "closet/cloth/sleeve off"),
                },
                PrefabUnits = new[]
                {
                    "closet/Hair", "closet/cloth", "closet/acce",
                    "Gimmick/Face", "Gimmick/camera", "Gimmick/food", "Gimmick/loli gimmik", "Gimmick/Pet",
                    "Gimmick/camera/phone", "Gimmick/loli gimmik/neon",
                    "IKUSIA_emote/Hand Animaton", "IKUSIA_emote/姿勢変更/VRCEmote",
                    "Gimmick/Breast_size", "Particle/White_breath", "Particle/8bit", "Particle/HartGun・Pen",
                    "closet/Hair/Front short", "closet/Hair/side off", "closet/Hair/long bob twin off", "closet/Hair/hair long",
                    "closet/Hair/bob", "closet/Hair/bob short", "closet/Hair/twintail",
                    "closet/cloth/outer on", "closet/cloth/bag off", "closet/cloth/sleeve off", "closet/cloth/tail off",
                    "closet/cloth/arm cover off", "closet/cloth/cloth", "closet/cloth/knee", "closet/cloth/boots",
                    "closet/acce/head acce", "closet/acce/wing acce", "closet/acce/neck acce", "closet/acce/leg acce",
                    "Gimmick/backlight",
                    "Gimmick/Face/FaceLock", "Gimmick/Face/Face_variation", "Gimmick/Face/Blink off", "Gimmick/Face/なでなで", "Gimmick/Face/噛みつき禁止",
                    "Gimmick/camera/TPS", "Gimmick/camera/Clairvoyance",
                    "Gimmick/camera/phone/on", "Gimmick/camera/phone/light", "Gimmick/camera/phone/in camera",
                    "Gimmick/camera/phone/camera hand",
                    "Gimmick/food/gam", "Gimmick/food/doughnut", "Gimmick/food/ジュース", "Gimmick/food/candy",
                    "Gimmick/loli gimmik/鉄壁", "Gimmick/loli gimmik/ハンドハート", "Gimmick/loli gimmik/容疑者風",
                    "Gimmick/loli gimmik/mesugaki face", "Gimmick/loli gimmik/mesugaki face particle",
                    "Gimmick/loli gimmik/neon/neon1", "Gimmick/loli gimmik/neon/neon2", "Gimmick/loli gimmik/neon/neon3",
                    "Gimmick/Pet/Pet_ON", "Gimmick/Pet/pet_position", "Gimmick/Pet/pet to pet contact",
                    "IKUSIA_emote/IKUSIA_Loco",
                    "IKUSIA_emote/姿勢変更/allreset", "IKUSIA_emote/姿勢変更/standing", "IKUSIA_emote/姿勢変更/crouching",
                    "IKUSIA_emote/姿勢変更/prone", "IKUSIA_emote/姿勢変更/floating",
                    "IKUSIA_emote/姿勢変更/VRCEmote/Mirror", "IKUSIA_emote/姿勢変更/VRCEmote/nyan&sit", "IKUSIA_emote/姿勢変更/VRCEmote/mesugaki",
                    "IKUSIA_emote/姿勢変更/VRCEmote/genki", "IKUSIA_emote/姿勢変更/VRCEmote/piece", "IKUSIA_emote/姿勢変更/VRCEmote/piece2",
                    "IKUSIA_emote/姿勢変更/VRCEmote/etc..", "IKUSIA_emote/姿勢変更/VRCEmote/DefaultEmote",
                    "IKUSIA_emote/Hand Animaton/Mirror", "IKUSIA_emote/Hand Animaton/ago", "IKUSIA_emote/Hand Animaton/flont",
                    "IKUSIA_emote/Hand Animaton/love", "IKUSIA_emote/Hand Animaton/love2", "IKUSIA_emote/Hand Animaton/oshitoyaka",
                    "IKUSIA_emote/Hand Animaton/piece", "IKUSIA_emote/Hand Animaton/mesugaki",
                },
                ItemUnits = new[]
                {
                    new[]
                    {
                        new ItemUnit("Gimmick", "Breast_size", "Breast_size"),
                        new ItemUnit("Particle", "White_breath", "White_breath"),
                        new ItemUnit("Particle", "8bit", "8bit"),
                        new ItemUnit("Particle", "HartGun・Pen", "Pen", "HartGun"),
                    },
                    Each("closet/Hair", "Front short", "side off", "long bob twin off", "hair long", "bob", "bob short", "twintail"),
                    Each("closet/cloth", "outer on", "bag off", "sleeve off", "tail off", "arm cover off", "cloth", "knee", "boots"),
                    Each("closet/acce", "head acce", "wing acce", "neck acce", "leg acce"),
                    Each("Gimmick", "backlight"),
                    Each("Gimmick/Face", "FaceLock", "Face_variation", "Blink off", "なでなで", "噛みつき禁止"),
                    Each("Gimmick/camera", "TPS", "Clairvoyance"),
                    Each("Gimmick/camera/phone", "on", "light", "in camera"),
                    new[] { new ItemUnit("Gimmick/camera/phone", "camera hand", "camera hand\n(desktop only)") },
                    Each("Gimmick/food", "gam", "doughnut", "ジュース", "candy"),
                    Each("Gimmick/loli gimmik", "鉄壁", "ハンドハート", "容疑者風", "mesugaki face", "mesugaki face particle"),
                    Each("Gimmick/loli gimmik/neon", "neon1", "neon2", "neon3"),
                    Each("Gimmick/Pet", "Pet_ON", "pet_position", "pet to pet contact"),
                    Each("IKUSIA_emote/姿勢変更", "allreset"),
                    Each("IKUSIA_emote/姿勢変更/VRCEmote", "Mirror"),
                    Each("IKUSIA_emote/Hand Animaton", "Mirror"),
                }.SelectMany(x => x).ToArray(),
                UnitHomes =
                {
                    { "Jump&Dash", "Gimmick" },
                    { "Gimmick/camera/phone/light", "Gimmick/camera/phone/on" },
                    { "Gimmick/camera/phone/in camera", "Gimmick/camera/phone/on" },
                    { "Gimmick/camera/phone/camera hand", "Gimmick/camera/phone/on" },
                    { "Gimmick/loli gimmik/mesugaki face particle", "Gimmick/loli gimmik/mesugaki face" },
                    { "closet/Hair/bob short", "closet/Hair/bob" },
                    { "closet/cloth/sleeve off", "closet/cloth/cloth" },
                },
                KeepDefaultOn = new[] { "Armature/Hips/Spine/Chest/Breast_L", "Armature/Hips/Spine/Chest/Breast_R" },
                ShapeRules = new[]
                {
                    new ShapeRule("body_b", "cloth1_shrink", 0, ShapeOp.Set("cloth10", 100)),
                    new ShapeRule("body_b", "Over-the-knee socks_オーバーニー_L", 0, ShapeOp.Set("cloth11", 100)),
                    new ShapeRule("body_b", "Over-the-knee socks_オーバーニー_R", 0, ShapeOp.Set("cloth11", 100)),
                    new ShapeRule("body_b", "toe_つま先2_L", 0, ShapeOp.Set("cloth11", 100)),
                    new ShapeRule("body_b", "toe_つま先2_R", 0, ShapeOp.Set("cloth11", 100)),
                    new ShapeRule("cloth_Accessories", "choker", 100, ShapeOp.Set("cloth7", 0)),
                    new ShapeRule("cloth_Accessories", "earring", 100, ShapeOp.Set("cloth1", 0)),
                    new ShapeRule("cloth_Accessories", "Leg_acce", 100, ShapeOp.Set("cloth8", 0)),
                    new ShapeRule("cloth_Accessories", "wing", 100, ShapeOp.Set("cloth9", 0)),
                    new ShapeRule("Cloth", "Sleeve_off", 0, ShapeOp.Set("cloth2", 100), ShapeOp.SetWhenOff("cloth4", 100)),
                    new ShapeRule("hair_back_long", "back_long_twin_off", 100, ShapeOp.Set("Object3", 0)),
                    new ShapeRule("hair_bob", "bob_back_short", 0, ShapeOp.Set("Object5", 100)),
                    new ShapeRule("hair_bob", "bob_twin_off", 100, ShapeOp.Set("Object3", 0)),
                    new ShapeRule("hair_main", "front_short", 0, ShapeOp.Set("Object1", 100)),
                    new ShapeRule("hair_main", "side_off", 100, ShapeOp.Set("Object8", 0)),
                    new ShapeRule("hair_main", "twintail_on", 0, ShapeOp.Set("Object7", 100)),
                },
                SyncRules = new[]
                {
                    new SyncRule
                    {
                        Source = "body_b",
                        Targets = new[] { "Bra", "Cloth", "Outer" },
                        Shapes = new[] { "breast_big_胸大きく", "breast_small_胸小さく" },
                    },
                },
                PartLabels = new Dictionary<string, string>
                {
                ["closet"] = "服・髪・アクセサリー",
                ["closet/Hair"] = "髪",
                ["closet/Hair/Front short"] = "前髪を短くする切り替え",
                ["closet/Hair/side off"] = "横の髪 (リボン・ヘアピンも)",
                ["closet/Hair/long bob twin off"] = "ロング・ボブの後ろの房",
                ["closet/Hair/hair long"] = "ロングの後ろ髪 (後ろのリボンも)",
                ["closet/Hair/bob"] = "ボブの後ろ髪",
                ["closet/Hair/bob short"] = "ボブを短くする切り替え",
                ["closet/Hair/twintail"] = "ツインテール",
                ["closet/cloth"] = "服 全部 (下着を含む)",
                ["closet/cloth/outer on"] = "アウター",
                ["closet/cloth/bag off"] = "かばん",
                ["closet/cloth/tail off"] = "しっぽ",
                ["closet/cloth/arm cover off"] = "アームカバー",
                ["closet/cloth/cloth"] = "服 本体",
                ["closet/cloth/sleeve off"] = "服の袖",
                ["closet/cloth/knee"] = "ニーソックス",
                ["closet/cloth/boots"] = "ブーツ",
                ["closet/acce"] = "アクセサリー",
                ["closet/acce/head acce"] = "頭 (イヤリング・リボン・ヘアピン)",
                ["closet/acce/wing acce"] = "頭の羽",
                ["closet/acce/neck acce"] = "首 (チョーカー)",
                ["closet/acce/leg acce"] = "脚",
                ["IKUSIA_emote"] = "モーション",
                ["IKUSIA_emote/姿勢変更/allreset"] = "姿勢を全部リセット",
                ["IKUSIA_emote/姿勢変更/standing"] = "立ち姿勢",
                ["IKUSIA_emote/姿勢変更/crouching"] = "しゃがみ姿勢",
                ["IKUSIA_emote/姿勢変更/prone"] = "伏せ姿勢",
                ["IKUSIA_emote/姿勢変更/floating"] = "浮遊",
                ["IKUSIA_emote/姿勢変更/VRCEmote"] = "エモート",
                ["IKUSIA_emote/姿勢変更/VRCEmote/Mirror"] = "エモートの左右反転",
                ["IKUSIA_emote/姿勢変更/VRCEmote/DefaultEmote"] = "標準エモート",
                ["IKUSIA_emote/Hand Animaton"] = "手の形",
                ["IKUSIA_emote/Hand Animaton/Mirror"] = "手の形の左右反転",
                ["IKUSIA_emote/IKUSIA_Loco"] = "IKUSIA_Loco (姿勢と高さ調整)",
                ["Gimmick"] = "ギミック",
                ["Gimmick/backlight"] = "バックライト",
                ["Gimmick/Face"] = "表情",
                ["Gimmick/Face/FaceLock"] = "表情の固定",
                ["Gimmick/Face/Face_variation"] = "表情の差し替え",
                ["Gimmick/Face/Blink off"] = "まばたきを止める切り替え",
                ["Gimmick/Breast_size"] = "胸の大きさ",
                ["Gimmick/camera"] = "カメラ",
                ["Gimmick/camera/TPS"] = "TPS カメラ",
                ["Gimmick/camera/Clairvoyance"] = "透視",
                ["Gimmick/camera/phone"] = "スマホ",
                ["Gimmick/camera/phone/on"] = "スマホ 本体",
                ["Gimmick/camera/phone/light"] = "スマホのライト",
                ["Gimmick/camera/phone/in camera"] = "インカメラ",
                ["Gimmick/camera/phone/camera hand"] = "スマホを持つ手",
                ["Gimmick/food"] = "食べ物・飲み物",
                ["Gimmick/food/gam"] = "ガム",
                ["Gimmick/food/doughnut"] = "ドーナツ",
                ["Gimmick/food/candy"] = "キャンディ",
                ["Gimmick/loli gimmik/neon"] = "ネオン",
                ["Gimmick/loli gimmik/mesugaki face"] = "メスガキの表情",
                ["Gimmick/loli gimmik/mesugaki face particle"] = "メスガキの表情のセリフ",
                ["Gimmick/Pet"] = "ペット",
                ["Gimmick/Pet/Pet_ON"] = "ペットを出す切り替え",
                ["Gimmick/Pet/pet_position"] = "ペットの位置",
                ["Gimmick/Pet/pet to pet contact"] = "ペットどうしの反応",
                ["Jump&Dash"] = "ジャンプ・ダッシュ",
                ["Particle"] = "パーティクル",
                ["Particle/White_breath"] = "白い息",
                ["Particle/HartGun・Pen"] = "ハートガン・ペン",
                },
            };
    }
}
