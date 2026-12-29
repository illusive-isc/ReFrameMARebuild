using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRC.SDK3.Avatars.Components;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary><see cref="MARebuildMotion"/> を Play に入らずに再生する。</summary>
    [InitializeOnLoad]
    internal static class MARebuildMotionPreview
    {
        internal sealed class Item
        {
            public MARebuildMotion Motion;
            public bool Mirror;
            public readonly List<Track> Tracks = new List<Track>();
        }

        /// <summary>再生する層 1 枚。</summary>
        internal sealed class Track
        {
            public AnimationClip Clip;
            public bool Temp;
            public AvatarMask Mask;
            public int Order;
        }

        static readonly List<Item> items = new List<Item>();
        static Animator animator;
        static PlayableGraph graph;
        static readonly List<AnimationClipPlayable> clips = new List<AnimationClipPlayable>();
        static double start;
        static readonly Dictionary<SkinnedMeshRenderer, bool> forced = new Dictionary<SkinnedMeshRenderer, bool>();
        static int drawnFrames, lastFrame;
        static bool ownsMode;

        internal static IReadOnlyList<Item> Items => items;

        static MARebuildMotionPreview()
        {
            AssemblyReloadEvents.beforeAssemblyReload += StopAll;
            EditorApplication.playModeStateChanged += _ => StopAll();
            EditorSceneManager.sceneSaving += (_, __) => StopAll();
            EditorSceneManager.sceneClosing += (_, __) => StopAll();
            EditorApplication.quitting += StopAll;
        }

        /// <summary>VRChat SDK の proxy_stand_still。</summary>
        const string StandStill = "91e5518865a04934b82b8aba11398609";
        const string Emote = "全身 (エモート)";

        internal static string SlotOf(MARebuildMotion m) =>
            m.entries.Any(e => e.layerType == VRCAvatarDescriptor.AnimLayerType.Action) ? Emote : m.entries.Any(e => e.mask != null) ? "腕と指" : "全身 (姿勢)";

        static bool Conflict(MARebuildMotion a, MARebuildMotion b)
        {
            string x = SlotOf(a), y = SlotOf(b);
            return x == y || x == Emote || y == Emote;
        }

        internal static Item Find(MARebuildMotion m) => items.FirstOrDefault(i => i.Motion == m);

        /// <summary>再生に使うクリップ。</summary>
        internal static AnimationClip ClipOf(Motion m)
        {
            for (var guard = 0; m is BlendTree bt && guard < 16; guard++)
            {
                var ch = bt.children.Where(c => c.motion != null).ToArray();
                if (ch.Length == 0) return null;
                m = (bt.blendType == BlendTreeType.Simple1D ? ch.OrderBy(c => Mathf.Abs(c.threshold)) : ch.OrderBy(c => c.position.sqrMagnitude)).First().motion;
            }
            return m as AnimationClip;
        }

        /// <summary>再生する分。</summary>
        internal static List<MARebuildMotion.Entry> EntriesOf(MARebuildMotion m, bool mirror) =>
            m.entries.Where(e => e.motion != null && (e.wholeState || e.stateMirror == mirror)).ToList();

        /// <summary>再生を始める。</summary>
        internal static string Play(MARebuildMotion m, bool mirror)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "Play 中は使えません。";
            var desc = m.GetComponentInParent<VRCAvatarDescriptor>(true);
            var a = desc != null ? desc.GetComponent<Animator>() : null;
            if (a == null || a.avatar == null) return "アバターの中に置いてあるときだけ再生できます。";
            if (!a.gameObject.activeInHierarchy) return "アバターが非表示です。";
            var es = EntriesOf(m, mirror).Where(e => ClipOf(e.motion) != null).ToList();
            if (es.Count == 0) return "再生できるモーションがありません。";
            if (AnimationMode.InAnimationMode() && !ownsMode) return "Animation ウィンドウのプレビューを止めてから押してください。";
            if (animator != null && animator != a) StopAll();
            Remove(i => i.Motion == null || i.Motion == m || Conflict(i.Motion, m));
            var item = new Item { Motion = m, Mirror = mirror };
            foreach (var e in es)
            {
                var t = new Track { Clip = ClipOf(e.motion), Mask = e.mask, Order = (int)e.layerType * 2 + (e.mask != null ? 1 : 0) };
                if (mirror != e.childMirror)
                {
                    t.Clip = Object.Instantiate(t.Clip);
                    t.Clip.hideFlags = HideFlags.HideAndDontSave;
                    var st = AnimationUtility.GetAnimationClipSettings(t.Clip);
                    st.mirror = !st.mirror;
                    AnimationUtility.SetAnimationClipSettings(t.Clip, st);
                    t.Temp = true;
                }
                item.Tracks.Add(t);
            }
            items.Add(item);
            animator = a;
            Rebuild();
            return null;
        }

        internal static void Stop(MARebuildMotion m)
        {
            Remove(i => i.Motion == null || i.Motion == m);
            if (items.Count == 0) StopAll();
            else Rebuild();
        }

        static void Remove(System.Predicate<Item> p)
        {
            foreach (var i in items.Where(i => p(i)).ToList())
            {
                foreach (var t in i.Tracks.Where(t => t.Temp && t.Clip != null)) Object.DestroyImmediate(t.Clip);
                items.Remove(i);
            }
        }

        internal static void StopAll()
        {
            EditorApplication.update -= Tick;
            if (graph.IsValid()) graph.Destroy();
            clips.Clear();
            Remove(_ => true);
            if (ownsMode) ForceSkinning();
            animator = null;
            if (!ownsMode) return;
            ownsMode = false;
            if (AnimationMode.InAnimationMode()) AnimationMode.StopAnimationMode();
            BeginRelease();
            SceneView.RepaintAll();
        }

        /// <summary>アバターと、その骨で描く NDMF のプレビューの代理を、描くたびに計算し直す。</summary>
        static void ForceSkinning()
        {
            EndRelease();
            if (animator == null) return;
            foreach (var r in Resources.FindObjectsOfTypeAll<SkinnedMeshRenderer>())
            {
                if (EditorUtility.IsPersistent(r) || forced.ContainsKey(r)) continue;
                if (!r.transform.IsChildOf(animator.transform) && !r.bones.Any(b => b != null && b.IsChildOf(animator.transform))) continue;
                forced[r] = r.forceMatrixRecalculationPerRender;
                r.forceMatrixRecalculationPerRender = true;
            }
        }

        static void BeginRelease()
        {
            EndRelease();
            drawnFrames = 0;
            Camera.onPostRender += Drawn;
            EditorApplication.update += Release;
        }

        static void EndRelease()
        {
            Camera.onPostRender -= Drawn;
            EditorApplication.update -= Release;
        }

        static void Drawn(Camera c)
        {
            if (c.cameraType == CameraType.SceneView || c.cameraType == CameraType.Game) drawnFrames++;
        }

        static void Release()
        {
            if (drawnFrames < 3)
            {
                if (++lastFrame % 20 == 0) SceneView.RepaintAll();
                return;
            }
            EndRelease();
            foreach (var kv in forced) if (kv.Key != null) kv.Key.forceMatrixRecalculationPerRender = kv.Value;
            forced.Clear();
        }

        static void Rebuild()
        {
            ForceSkinning();
            if (graph.IsValid()) graph.Destroy();
            clips.Clear();
            graph = PlayableGraph.Create("MARebuildMotionPreview");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var order = items.SelectMany(i => i.Tracks).OrderBy(t => t.Order).ToList();
            if (order.All(t => t.Mask != null))
            {
                var stand = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(StandStill));
                if (stand != null) order.Insert(0, new Track { Clip = stand });
            }
            var mixer = AnimationLayerMixerPlayable.Create(graph, order.Count);
            for (var i = 0; i < order.Count; i++)
            {
                var p = AnimationClipPlayable.Create(graph, order[i].Clip);
                p.SetApplyFootIK(false);
                graph.Connect(p, 0, mixer, i);
                mixer.SetInputWeight(i, 1f);
                if (order[i].Mask != null) mixer.SetLayerMaskFromAvatarMask((uint)i, order[i].Mask);
                clips.Add(p);
            }
            AnimationPlayableOutput.Create(graph, "out", animator).SetSourcePlayable(mixer);
            if (!ownsMode)
            {
                AnimationMode.StartAnimationMode();
                ownsMode = true;
                start = EditorApplication.timeSinceStartup;
                EditorApplication.update += Tick;
            }
            Sample(EditorApplication.timeSinceStartup - start);
        }

        static void Tick()
        {
            if (animator == null || !AnimationMode.InAnimationMode()) { StopAll(); return; }
            if (items.Any(i => i.Motion == null))
            {
                Remove(i => i.Motion == null);
                if (items.Count == 0) { StopAll(); return; }
                Rebuild();
                return;
            }
            Sample(EditorApplication.timeSinceStartup - start);
        }

        internal static void Sample(double t)
        {
            if (!graph.IsValid() || animator == null) return;
            foreach (var p in clips)
            {
                var len = p.GetAnimationClip().length;
                p.SetTime(len > 0.001f ? t % len : 0);
            }
            AnimationMode.BeginSampling();
            AnimationMode.SamplePlayableGraph(graph, 0, (float)t);
            AnimationMode.EndSampling();
            SceneView.RepaintAll();
        }
    }

    [CustomEditor(typeof(MARebuildMotion))]
    internal sealed class MARebuildMotionEditor : UnityEditor.Editor
    {
        string message;
        bool details;

        public override bool RequiresConstantRepaint() => MARebuildMotionPreview.Items.Count > 0;

        public override void OnInspectorGUI()
        {
            var m = (MARebuildMotion)target;
            var normal = MARebuildMotionPreview.EntriesOf(m, false).FirstOrDefault();
            var mirror = MARebuildMotionPreview.EntriesOf(m, true).FirstOrDefault();
            var main = normal ?? mirror;
            MARebuildUI.Title(main != null ? main.motion.name : "モーションなし");
            MARebuildUI.Small("使う場所: " + MARebuildMotionPreview.SlotOf(m));
            EditorGUILayout.Space(2);
            var now = MARebuildMotionPreview.Find(m);
            var play = MARebuildUI.Pair(now != null && !now.Mirror ? "▶ 再生中" : "▶ 再生", normal != null,
                                        now != null && now.Mirror ? "▶ 反転 再生中" : "▶ 反転で再生", mirror != null);
            if (play >= 0) message = MARebuildMotionPreview.Play(m, play == 1);
            var stop = MARebuildUI.Pair("■ これを停止", now != null, "■ 全部停止", MARebuildMotionPreview.Items.Count > 0);
            if (stop == 0) MARebuildMotionPreview.Stop(m);
            if (stop == 1) MARebuildMotionPreview.StopAll();
            if (stop >= 0) message = null;
            if (!string.IsNullOrEmpty(message)) EditorGUILayout.HelpBox(message, MessageType.Info);
            var others = MARebuildMotionPreview.Items.Where(i => i.Motion != null && i.Motion != m).ToList();
            if (others.Count > 0)
            {
                MARebuildUI.Title("一緒に再生中");
                foreach (var i in others) MARebuildUI.Text(i.Motion.name + " (" + MARebuildMotionPreview.SlotOf(i.Motion) + ")", 12);
            }
            EditorGUILayout.HelpBox("消すとこの番号だけ欠番になります。ほかの番号は変わりません。", MessageType.None);
            details = MARebuildUI.Foldout(details, "詳しい中身 (自動で入る値)", false, null);
            if (!details) return;
            foreach (var e in m.entries)
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    MARebuildUI.Title(e.layerType + " / " + e.layerName);
                    MARebuildUI.Text("ステート: " + e.state + (e.wholeState ? "" : "　番号: " + e.threshold.ToString("0.###")));
                    MARebuildUI.Text("モーション: " + (e.motion != null ? e.motion.name : "なし"));
                    MARebuildUI.Text("マスク: " + (e.mask != null ? e.mask.name : "なし (全身)"));
                    MARebuildUI.Text("速さ: " + e.timeScale.ToString("0.###") + "　ずらし: " + e.cycleOffset.ToString("0.###") +
                                     "　反転: " + (e.stateMirror != e.childMirror ? "あり" : "なし"));
                }
        }
    }
}
