using System.Linq;
using jp.illusive_isc.ReFrame.MARebuild.Editor;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEngine;

[assembly: ExportsPlugin(typeof(MARebuildRestorePlugin))]

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>部品の下にまとめた物を、元の親・並び順・位置へ戻す。</summary>
    internal sealed class MARebuildRestorePlugin : Plugin<MARebuildRestorePlugin>
    {
        public override string QualifiedName => "jp.illusive-isc.reframe-ma-rebuild";
        public override string DisplayName => "ReFrame MA Rebuild";

        protected override void Configure()
        {
            InPhase(BuildPhase.FirstChance).Run("選んで外した部品を消す", ctx => MARebuildRemoverTree.Build(ctx.AvatarRootObject));
            InPhase(BuildPhase.Resolving)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("メニューの並びを決める", ctx => ResolveMenuOrder(ctx.AvatarRootTransform))
                .Then.Run("FX の層を数える", ctx => MARebuildLayerOrderPass.Count(ctx.AvatarRootTransform))
                .Then.Run("外した部品のポリゴンを消す", ctx => MARebuildMeshPartsPass.Run(ctx.AvatarRootTransform))
                .PreviewingWith(new MARebuildMeshPartsPreview());
            InPhase(BuildPhase.Transforming)
                .AfterPlugin("nadena.dev.modular-avatar")
                .WithRequiredExtension(typeof(AnimatorServicesContext), seq =>
                {
                    seq.Run("部品の物を元の場所へ戻す", ctx => Restore(ctx.AvatarRootTransform));
                });
        }

        internal static void Restore(Transform root)
        {
            foreach (var h in root.GetComponentsInChildren<MARebuildHome>(true).Where(x => x.onPart).ToList())
            {
                var part = new GameObject(h.name).transform;
                part.SetParent(h.transform.parent, false);
                part.localPosition = h.transform.localPosition;
                part.localRotation = h.transform.localRotation;
                part.localScale = h.transform.localScale;
                part.SetSiblingIndex(h.transform.GetSiblingIndex());
                foreach (var ch in h.transform.Cast<Transform>().ToList()) ch.SetParent(part, false);
                var rend = h.GetComponent<Renderer>();
                if (h.hiddenByRenderer && rend != null)
                {
                    if (!rend.enabled) h.gameObject.SetActive(false);
                    rend.enabled = true;
                }
            }
            var homes = root.GetComponentsInChildren<MARebuildHome>(true)
                .OrderBy(h => h.parentPath, System.StringComparer.Ordinal)
                .ThenBy(h => h.siblingIndex)
                .ToList();
            foreach (var h in homes)
            {
                if (h == null) continue;
                var parent = string.IsNullOrEmpty(h.parentPath) ? root : root.Find(h.parentPath) ?? RecreateRemoved(root, h.parentPath);
                if (parent == null)
                {
                    Debug.Log(MARebuildGenerator.Log + h.objectName + " の元の親 " + h.parentPath + " が無い (外した部品の中) ので、一緒に外しました。");
                    Object.DestroyImmediate(h.gameObject);
                    continue;
                }
                var t = h.transform;
                t.SetParent(parent, false);
                t.localPosition = h.localPosition;
                t.localRotation = h.localRotation;
                t.localScale = h.localScale;
                t.name = h.objectName;
                if (h.hiddenByParent) h.gameObject.SetActive(true);
                t.SetSiblingIndex(Mathf.Min(h.siblingIndex, parent.childCount - 1));
                Object.DestroyImmediate(h);
            }
            foreach (var s in root.GetComponentsInChildren<MARebuildRemovedParent>(true)) Object.DestroyImmediate(s);
            foreach (var s in root.GetComponentsInChildren<MARebuildSlot>(true)) Object.DestroyImmediate(s);
            foreach (var s in root.GetComponentsInChildren<MARebuildMenuSource>(true)) Object.DestroyImmediate(s);
            RemoveMenuOrderHolders(root);
        }

        /// <summary>作るときに消した入れ物 を、戻し先の親の道筋に当たる分だけ空の物として作り直す。</summary>
        static Transform RecreateRemoved(Transform root, string parentPath)
        {
            var marks = root.GetComponents<MARebuildRemovedParent>()
                .Where(m => m != null && !string.IsNullOrEmpty(m.path) && (parentPath == m.path || parentPath.StartsWith(m.path + "/")))
                .OrderBy(m => m.path.Length).ToList();
            if (marks.Count == 0) return null;
            foreach (var m in marks)
            {
                if (root.Find(m.path) != null) continue;
                var i = m.path.LastIndexOf('/');
                var p = i < 0 ? root : root.Find(m.path.Substring(0, i));
                if (p == null) return null;
                var go = new GameObject(i < 0 ? m.path : m.path.Substring(i + 1));
                go.transform.SetParent(p, false);
                go.transform.localPosition = m.localPosition;
                go.transform.localRotation = m.localRotation;
                go.transform.localScale = m.localScale;
                go.transform.SetSiblingIndex(Mathf.Min(m.siblingIndex, p.childCount - 1));
            }
            return root.Find(parentPath);
        }

        /// <summary>メニューの並びを決める。</summary>
        internal static void ResolveMenuOrder(Transform root)
        {
            var holders = root.GetComponentsInChildren<MARebuildMenuOrder>(true);
            if (holders.Any(h => h.movable))
                foreach (var h in holders.Where(h => !h.movable))
                    Object.DestroyImmediate(h.gameObject);
            foreach (var mt in root.GetComponentsInChildren<MARebuildMenuTarget>(true))
                MARebuildMenuPlace.Restore(mt, root);
            var installers = root.GetComponentsInChildren<nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller>(true)
                .Where(i => i.GetComponent<MARebuildMenuOrder>() == null)
                .ToList();
            var byKey = new System.Collections.Generic.Dictionary<string, nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller>();
            foreach (var i in installers)
            {
                var s = i.GetComponent<MARebuildMenuSource>();
                if (s != null && !string.IsNullOrEmpty(s.key) && !byKey.ContainsKey(s.key)) byKey[s.key] = i;
            }
            foreach (var mt in root.GetComponentsInChildren<MARebuildMenuTarget>(true))
            {
                var target = mt.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().FullName == InstallTargetType);
                if (target == null || string.IsNullOrEmpty(mt.partName)) continue;
                var so = new UnityEditor.SerializedObject(target);
                var prop = so.FindProperty("installer");
                var now = prop.objectReferenceValue as nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller;
                nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller found;
                if (!byKey.TryGetValue(mt.partName, out found))
                {
                    if (now != null && now.gameObject.name == mt.partName && now.transform.IsChildOf(root)) continue;
                    found = installers.FirstOrDefault(i => i.gameObject.name == mt.partName);
                }
                if (now == found) continue;
                prop.objectReferenceValue = found;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            PruneEmptyPages(root);
            PruneEmptyShells(root);
        }

        /// <summary>項目を全部外して空になった部品のページ (サブメニュー) をメニューから消す。</summary>
        static void PruneEmptyPages(Transform root)
        {
            var pages = root.GetComponentsInChildren<nadena.dev.modular_avatar.core.ModularAvatarMenuItem>(true)
                .Where(i => i.GetComponentInParent<MARebuildMenuSource>(true) != null && i.menuSource_otherObjectChildren == null &&
                            i.MenuSource == nadena.dev.modular_avatar.core.SubmenuSource.Children &&
                            i.Control.type == VRC.SDK3.Avatars.ScriptableObjects.VRCExpressionsMenu.Control.ControlType.SubMenu)
                .Reverse().ToList();
            foreach (var p in pages)
            {
                if (HasMenuContent(p.transform)) continue;
                var installer = p.GetComponent<nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller>();
                if (installer != null) Object.DestroyImmediate(installer);
                Object.DestroyImmediate(p);
            }
        }

        /// <summary>子にメニューの部品 (Menu Item・Menu Group など) があるか。</summary>
        static bool HasMenuContent(Transform t)
        {
            foreach (Transform ch in t)
            {
                var target = ch.GetComponents<Component>().FirstOrDefault(c => c != null && c.GetType().FullName == InstallTargetType);
                if (target != null)
                {
                    if (new UnityEditor.SerializedObject(target).FindProperty("installer").objectReferenceValue != null) return true;
                    continue;
                }
                if (ch.GetComponents<Component>().Any(c => c is nadena.dev.modular_avatar.core.menu.MenuSource)) return true;
            }
            return false;
        }

        /// <summary>中身が空になった殻のサブメニューを消す。</summary>
        static void PruneEmptyShells(Transform root)
        {
            bool IsShell(Component c) => c.GetComponent<MARebuildMenuTarget>() != null &&
                                         c.GetComponent<nadena.dev.modular_avatar.core.ModularAvatarMenuItem>() != null &&
                                         !c.GetComponents<Component>().Any(x => x != null && x.GetType().FullName == InstallTargetType);
            var shells = root.GetComponentsInChildren<MARebuildMenuTarget>(true).Where(IsShell).Reverse().ToList();
            foreach (var s in shells)
            {
                if (!HasMenuContent(s.transform)) Object.DestroyImmediate(s.gameObject);
            }
        }

        const string InstallTargetType = "nadena.dev.modular_avatar.core.ModularAvatarMenuInstallTarget";

        /// <summary>「メニューの並び」の入れ物を片付ける。</summary>
        static void RemoveMenuOrderHolders(Transform root)
        {
            foreach (var mo in root.GetComponentsInChildren<MARebuildMenuOrder>(true))
            {
                var go = mo.gameObject;
                Object.DestroyImmediate(mo);
                if (go.transform == root) continue;
                var rest = go.GetComponentsInChildren<Component>(true).Count(c => c != null && !(c is Transform) && !IsMenuComponent(c));
                if (rest == 0) Object.DestroyImmediate(go);
            }
            foreach (var mt in root.GetComponentsInChildren<MARebuildMenuTarget>(true).Reverse())
            {
                var go = mt.gameObject;
                Object.DestroyImmediate(mt);
                if (go.transform == root || go.transform.childCount > 0) continue;
                if (go.GetComponents<Component>().All(c => c == null || c is Transform || IsMenuComponent(c))) Object.DestroyImmediate(go);
            }
        }

        static bool IsMenuComponent(Component c) =>
            c is nadena.dev.modular_avatar.core.ModularAvatarMenuInstaller ||
            c is nadena.dev.modular_avatar.core.ModularAvatarMenuGroup ||
            c is nadena.dev.modular_avatar.core.ModularAvatarMenuItem ||
            c.GetType().FullName == InstallTargetType ||
            c is MARebuildMenuTarget;
    }
}
