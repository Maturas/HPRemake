using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Content
{
    /// <summary>One PF_Mirrored plane of a level (its polygons drawn by the UE1Mirror overlay renderer).</summary>
    public sealed class MirrorSurface
    {
        /// <summary>Unity-space plane (normal towards the reflecting side, i.e. the BSP polygon's front).</summary>
        public Vector3 Normal, Point;
        public Renderer Renderer;
        public Bounds Bounds;
    }

    /// <summary>
    /// Mirrors (owner feedback L13, 2026-11-14: the mirror in Harry's bedroom in PrivetDr was solid black). UE1 draws a
    /// PF_Mirrored BSP surface by rendering the world again reflected in the surface's plane (URender's mirror pass); its
    /// texture is not shown over an opaque mirror. Here: per main camera, a reflection camera with the reflected view
    /// matrix and an oblique near plane on the mirror plane renders into a target of the view's size, which the mirror
    /// overlay (UE1Mirror shader) reads at its screen position — the same scheme as <see cref="SkyZoneRig"/>.
    /// Not the original in detail: one mirror per view at a time (the nearest visible one), no mirror-in-mirror recursion
    /// (the reflection draws other mirrors as their plain BSP surface), and the reflection is not limited to the mirror's
    /// screen rectangle. The reflection camera only renders while its mirror is in view.
    /// </summary>
    [DefaultExecutionOrder(1001)]
    public sealed class MirrorRig : MonoBehaviour
    {
        public Camera Main;
        public Camera Reflection;
        public LevelInstance Level;
        public MirrorSurface Active;
        RenderTexture _rt;
        readonly Plane[] _frustum = new Plane[6];

        static readonly int MirrorTex = Shader.PropertyToID("_HPMirrorTex");
        static readonly int MirrorEnabled = Shader.PropertyToID("_HPMirrorEnabled");

        /// <summary>Attaches a rig to <paramref name="main"/> for <paramref name="level"/>'s mirrors (removes it when there are none).</summary>
        public static MirrorRig Attach(Camera main, LevelInstance level)
        {
            var existing = main.GetComponent<MirrorRig>();
            if (level == null || level.Mirrors.Count == 0)
            {
                if (existing != null) existing.Detach();
                return null;
            }
            var rig = existing != null ? existing : main.gameObject.AddComponent<MirrorRig>();
            rig.Main = main;
            rig.Level = level;
            if (rig.Reflection == null)
            {
                var go = new GameObject("Mirror camera");
                go.transform.SetParent(level.transform, false);
                rig.Reflection = go.AddComponent<Camera>();
                rig.Reflection.clearFlags = CameraClearFlags.SolidColor;
                rig.Reflection.backgroundColor = Color.black;
                rig.Reflection.enabled = false;
            }
            return rig;
        }

        public void Detach()
        {
            if (Reflection != null) UnityObjects.Destroy(Reflection.gameObject);
            if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
            UnityObjects.Destroy(this);
        }

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
        }

        void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == Reflection)
            {
                // The reflected view matrix mirrors the image: front faces turn into back faces.
                GL.invertCulling = true;
                Shader.SetGlobalFloat(MirrorEnabled, 0);
            }
            else if (cam == Main)
            {
                bool on = Active != null && _rt != null && Reflection != null && Reflection.enabled;
                Shader.SetGlobalFloat(MirrorEnabled, on ? 1 : 0);
                if (on) Shader.SetGlobalTexture(MirrorTex, _rt);
            }
        }

        void OnEndCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == Reflection) GL.invertCulling = false;
            else if (cam == Main) Shader.SetGlobalFloat(MirrorEnabled, 0);
        }

        void LateUpdate()
        {
            if (Main == null || Reflection == null || Level == null) return;
            Active = Main.enabled ? Pick() : null;
            Reflection.enabled = Active != null;
            if (Active == null) return;
            int w = Mathf.Max(16, Main.pixelWidth), h = Mathf.Max(16, Main.pixelHeight);
            if (_rt == null || _rt.width != w || _rt.height != h)
            {
                if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
                _rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "HPRemake mirror" };
                _rt.Create();
            }
            Place(Active);
        }

        /// <summary>The nearest mirror whose front faces the camera and whose bounds are in the view frustum.</summary>
        MirrorSurface Pick()
        {
            GeometryUtility.CalculateFrustumPlanes(Main, _frustum);
            var eye = Main.transform.position;
            MirrorSurface best = null;
            float bestD = float.MaxValue;
            foreach (var m in Level.Mirrors)
            {
                if (m.Renderer == null || !m.Renderer.gameObject.activeInHierarchy) continue;
                float side = Vector3.Dot(eye - m.Point, m.Normal);
                if (side <= 0.01f) continue;
                if (!GeometryUtility.TestPlanesAABB(_frustum, m.Bounds)) continue;
                float d = (m.Bounds.ClosestPoint(eye) - eye).sqrMagnitude;
                if (d < bestD) { bestD = d; best = m; }
            }
            return best;
        }

        void Place(MirrorSurface m)
        {
            var n = m.Normal.normalized;
            float d = -Vector3.Dot(n, m.Point);
            var r = Reflect(new Vector4(n.x, n.y, n.z, d));
            Reflection.CopyFrom(Main);
            Reflection.targetTexture = _rt;
            Reflection.enabled = true;
            Reflection.depth = Main.depth - 0.5f;
            Reflection.clearFlags = CameraClearFlags.SolidColor;
            Reflection.backgroundColor = Color.black;
            var eye = Main.transform.position;
            Reflection.transform.position = r.MultiplyPoint(eye);
            Reflection.transform.rotation = Main.transform.rotation;
            Reflection.worldToCameraMatrix = Main.worldToCameraMatrix * r;
            // Oblique near plane on the mirror plane (nothing behind the mirror shows in the reflection).
            var cp = CameraSpacePlane(Reflection.worldToCameraMatrix, m.Point, n, 0.05f);
            Reflection.projectionMatrix = Main.CalculateObliqueMatrix(cp);
        }

        static Vector4 CameraSpacePlane(Matrix4x4 worldToCamera, Vector3 pos, Vector3 normal, float offset)
        {
            var cpos = worldToCamera.MultiplyPoint(pos + normal * offset);
            var cn = worldToCamera.MultiplyVector(normal).normalized;
            return new Vector4(cn.x, cn.y, cn.z, -Vector3.Dot(cpos, cn));
        }

        static Matrix4x4 Reflect(Vector4 p)
        {
            var m = new Matrix4x4();
            m.m00 = 1f - 2f * p.x * p.x; m.m01 = -2f * p.x * p.y; m.m02 = -2f * p.x * p.z; m.m03 = -2f * p.w * p.x;
            m.m10 = -2f * p.y * p.x; m.m11 = 1f - 2f * p.y * p.y; m.m12 = -2f * p.y * p.z; m.m13 = -2f * p.w * p.y;
            m.m20 = -2f * p.z * p.x; m.m21 = -2f * p.z * p.y; m.m22 = 1f - 2f * p.z * p.z; m.m23 = -2f * p.w * p.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
            return m;
        }

        void OnDestroy()
        {
            if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
            GL.invertCulling = false;
        }
    }
}
