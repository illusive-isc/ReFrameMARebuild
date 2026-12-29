using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDK3.Avatars.Components;
using Object = UnityEngine.Object;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>「メニューの並び」の Inspector。</summary>
    [CustomEditor(typeof(MARebuildMenuOrder))]
    internal sealed class MARebuildMenuOrderEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var order = (MARebuildMenuOrder)target;
            var holder = order.gameObject;
            EditorGUILayout.HelpBox(
                "アクションメニューの並びです (元のメニューの木)。目印 (MA Menu Install Target) 1 つが、部品か項目 1 つのメニューです。\n" +
                "部品を含むサブメニュー (closet・Gimmick など) はここにあり、中に目印が並んでいます。\n" +
                "目印を並べ替えるとメニューの順が変わり、別のサブメニューの中へ動かすとそこに入ります。部品を外して空になったサブメニューはビルドで消えます。",
                MessageType.Info);
            if (targets.Length != 1) return;

            if (!order.movable)
            {
                EditorGUILayout.HelpBox("今はプレハブの中に固定されているので、シーンでは並べ替えられません。", MessageType.None);
                if (GUILayout.Button("動かせるようにする (追加オブジェクトにする)", GUILayout.Height(28))) MakeMovable(holder);
                return;
            }

            EditorGUILayout.HelpBox("動かせます。目印をドラッグで並べ替え・移動してください。\n" +
                                    "プレハブの中の並びは隠してあり、ビルドでは使いません。Variant を作り直しても、この並びのままです。", MessageType.None);
        }

        static void MakeMovable(GameObject holder)
        {
            var parent = holder.transform.parent;
            var avatar = holder.GetComponentInParent<VRCAvatarDescriptor>(true);
            var existing = (avatar != null ? avatar.transform : holder.transform.root).GetComponentsInChildren<MARebuildMenuOrder>(true).FirstOrDefault(o => o.movable);
            if (existing != null)
            {
                Selection.activeGameObject = existing.gameObject;
                EditorGUIUtility.PingObject(existing.gameObject);
                return;
            }
            Undo.SetCurrentGroupName("メニューの並びを動かせるようにする");
            var group = Undo.GetCurrentGroup();
            var copy = Object.Instantiate(holder, parent);
            copy.name = holder.name;
            copy.hideFlags = HideFlags.None;
            copy.GetComponent<MARebuildMenuOrder>().movable = true;
            Undo.RegisterCreatedObjectUndo(copy, "メニューの並びを動かせるようにする");
            copy.transform.SetSiblingIndex(holder.transform.GetSiblingIndex() + 1);
            Undo.CollapseUndoOperations(group);
            MARebuildMenuOrderHider.Refresh();
            Selection.activeGameObject = copy;
            EditorGUIUtility.PingObject(copy);
        }
    }

    /// <summary>動かせる入れ物を消せば (Ctrl+Z を含む) プレハブの入れ物はまた見える。</summary>
    [InitializeOnLoad]
    internal static class MARebuildMenuOrderHider
    {
        static readonly List<GameObject> hidden = new List<GameObject>();
        static double nextCheck;

        static MARebuildMenuOrderHider()
        {
            EditorApplication.hierarchyChanged -= Refresh;
            EditorApplication.hierarchyChanged += Refresh;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorApplication.update -= Watch;
            EditorApplication.update += Watch;
            EditorApplication.delayCall += Refresh;
        }

        static void OnSceneOpened(Scene scene, OpenSceneMode mode) => Refresh();

        /// <summary>保存の直前に置き場所を覚える (ドラッグを Unity が裏にいる間にスクリプトでした場合など、hierarchyChanged が来なかった分)。</summary>
        static void OnSceneSaving(Scene scene, string path)
        {
            foreach (var mt in SceneTargets().Where(m => m.gameObject.scene == scene))
                MARebuildMenuPlace.Remember(mt, AvatarOf(mt.transform), false);
        }

        /// <summary>隠したはずの入れ物が見えていたら付け直す (同期し直しで外れる分)。</summary>
        static void Watch()
        {
            if (hidden.Count == 0 || EditorApplication.timeSinceStartup < nextCheck) return;
            nextCheck = EditorApplication.timeSinceStartup + 1;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (hidden.Any(go => go == null || (go.hideFlags & HideFlags.HideInHierarchy) == 0)) Refresh();
        }

        /// <summary>Variant を作り直す前に、シーンにある目印の置き場所を全部覚える。</summary>
        internal static void RememberAll()
        {
            foreach (var mt in SceneTargets()) MARebuildMenuPlace.Remember(mt, AvatarOf(mt.transform), true);
        }

        static IEnumerable<MARebuildMenuTarget> SceneTargets() =>
            Object.FindObjectsOfType<MARebuildMenuTarget>(true)
                .Where(mt => !EditorUtility.IsPersistent(mt) && !PrefabUtility.IsPartOfPrefabInstance(mt));

        internal static void Refresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var changed = false;
            hidden.Clear();
            var all = Object.FindObjectsOfType<MARebuildMenuOrder>(true);
            foreach (var g in all.GroupBy(o => AvatarOf(o.transform)))
            {
                var hide = g.Any(o => o.movable);
                foreach (var o in g.Where(o => !o.movable))
                {
                    var go = o.gameObject;
                    if (hide) hidden.Add(go);
                    var want = hide ? go.hideFlags | HideFlags.HideInHierarchy : go.hideFlags & ~HideFlags.HideInHierarchy;
                    if (go.hideFlags == want) continue;
                    go.hideFlags = want;
                    changed = true;
                }
            }
            foreach (var mt in SceneTargets())
            {
                var avatar = AvatarOf(mt.transform);
                if (MARebuildMenuPlace.Restore(mt, avatar)) { changed = true; continue; }
                MARebuildMenuPlace.Remember(mt, avatar, true);
            }
            if (changed) EditorApplication.RepaintHierarchyWindow();
        }

        static Transform AvatarOf(Transform t)
        {
            var d = t.GetComponentInParent<VRCAvatarDescriptor>(true);
            return d != null ? d.transform : t.root;
        }
    }

    /// <summary>入れ物の外 (ほかのメニューの中) へ動かした目印の置き場所を覚えて戻す。</summary>
    internal static class MARebuildMenuPlace
    {
        /// <summary>直下へ落ちた目印を、覚えた場所へ戻す。</summary>
        internal static bool Restore(MARebuildMenuTarget mt, Transform avatar)
        {
            var t = mt.transform;
            if (t.parent != avatar || string.IsNullOrEmpty(mt.parentPath)) return false;
            var dest = avatar.Find(mt.parentPath);
            if (dest == null || dest == t || dest.IsChildOf(t)) return false;
            t.SetParent(dest, false);
            if (string.IsNullOrEmpty(mt.afterName)) t.SetSiblingIndex(0);
            else
            {
                var prev = dest.Cast<Transform>().FirstOrDefault(c => c != t && c.name == mt.afterName);
                if (prev != null) t.SetSiblingIndex(prev.GetSiblingIndex() + 1);
            }
            Debug.Log(MARebuildGenerator.Log + "メニューの目印 " + t.name + " を " + mt.parentPath + " へ戻しました (Variant の作り直しでアバターの直下へ落ちていた)。", t);
            return true;
        }

        /// <summary>今の置き場所を覚える (入れ物の中なら空に)。</summary>
        internal static bool Remember(MARebuildMenuTarget mt, Transform avatar, bool markDirty)
        {
            var t = mt.transform;
            var p = t.parent;
            if (p == null || p == avatar) return false;
            string path = "", after = "";
            if (t.GetComponentInParent<MARebuildMenuOrder>(true) == null)
            {
                path = AnimationUtility.CalculateTransformPath(p, avatar);
                var i = t.GetSiblingIndex();
                after = i > 0 ? p.GetChild(i - 1).name : "";
            }
            if ((mt.parentPath ?? "") == path && (mt.afterName ?? "") == after) return false;
            mt.parentPath = path;
            mt.afterName = after;
            if (markDirty && mt.gameObject.scene.IsValid()) EditorSceneManager.MarkSceneDirty(mt.gameObject.scene);
            return true;
        }
    }
}
