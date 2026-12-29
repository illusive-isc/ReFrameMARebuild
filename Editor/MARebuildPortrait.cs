using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace jp.illusive_isc.ReFrame.MARebuild.Editor
{
    /// <summary>プロジェクトにあるアバターの顔を、その場で撮る。</summary>
    internal static class MARebuildPortrait
    {
        const int Size = 192;
        static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        /// <summary>顔の画像 (撮れなければ null)。</summary>
        internal static Texture2D Get(MARebuildAvatarDef def)
        {
            if (Cache.TryGetValue(def.Key, out var t)) return t;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MARebuildGuid.PathOf(def.PrefabGuid) ?? "");
            return prefab == null ? null : Cache[def.Key] = Shoot(prefab);
        }

        /// <summary>まだ撮っていないか。</summary>
        internal static bool Pending(MARebuildAvatarDef def) => !Cache.ContainsKey(def.Key);

        /// <summary>シェーダーのエラーの色 (ピンク) が目立つか。</summary>
        static bool Broken(Texture2D tex) => tex.GetPixels32().Count(c => c.r > 250 && c.g < 5 && c.b > 250) > Size * Size / 50;

        static Texture2D Shoot(GameObject prefab)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var async = ShaderUtil.allowAsyncCompilation;
            var active = RenderTexture.active;
            RenderTexture rt = null;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var animator = go.GetComponent<Animator>();
                var head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                if (head == null) return null;
                var scale = head.position.y;

                var light = new GameObject("Light").AddComponent<Light>();
                SceneManager.MoveGameObjectToScene(light.gameObject, scene);
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(30, 165, 0);

                var cam = new GameObject("Camera").AddComponent<Camera>();
                SceneManager.MoveGameObjectToScene(cam.gameObject, scene);
                cam.enabled = false;
                cam.scene = scene;
                cam.cameraType = CameraType.Preview;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.86f, 0.87f, 0.91f, 1);
                cam.orthographic = true;
                cam.orthographicSize = scale * 0.165f;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 10;
                var center = new Vector3(head.position.x, head.position.y + scale * 0.075f, head.position.z);
                cam.transform.position = center + Vector3.forward * 3;
                cam.transform.LookAt(center);

                rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(Size, Size, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
                tex.Apply();
                cam.targetTexture = null;
                if (!Broken(tex)) return tex;
                Object.DestroyImmediate(tex);
                return null;
            }
            finally
            {
                RenderTexture.active = active;
                ShaderUtil.allowAsyncCompilation = async;
                EditorSceneManager.ClosePreviewScene(scene);
                if (rt != null)
                {
                    rt.Release();
                    Object.DestroyImmediate(rt);
                }
            }
        }
    }
}
