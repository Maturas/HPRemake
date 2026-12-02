using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Content
{
    /// <summary>
    /// Sky zone rendering (M1.md §1 "Sky"): a second camera at the SkyZoneInfo actor's location with the main camera's
    /// rotation and projection renders the sky zone into a texture; PF_FakeBackdrop surfaces (UE1Backdrop shader) show
    /// that texture at their screen position. This is the UE1 rule (the sky zone is drawn from its own location with the
    /// viewer's rotation, wherever backdrop polygons are visible). Not handled yet: SkyZoneInfo rotation rates
    /// (no HP1 sky zone found that uses them — to be checked when the actor logic is ported).
    /// Several rigs (split screen): each main camera gets its own sky target, bound as the global sky texture while
    /// that camera renders (RenderPipelineManager.beginCameraRendering); the sky cameras themselves render with the
    /// backdrop's own texture (they sit inside the sky zone, which has no backdrop surfaces of its own).
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class SkyZoneRig : MonoBehaviour
    {
        public Camera Main;
        public Camera Sky;
        public Vector3 SkyPosition;
        /// <summary>The level whose sky zone this rig shows (the game re-attaches when the level changes).</summary>
        public LevelInstance Level;
        RenderTexture _rt;
        /// <summary>The sky view's target (tests/diagnostics).</summary>
        public RenderTexture Target => _rt;

        static readonly int SkyTex = Shader.PropertyToID("_HPSkyTex");
        static readonly int SkyEnabled = Shader.PropertyToID("_HPSkyEnabled");

        public static SkyZoneRig Attach(Camera main, LevelInstance level)
        {
            var existing = main.GetComponent<SkyZoneRig>();
            if (level == null || level.SkyZone == null)
            {
                if (existing != null) existing.Detach();
                Shader.SetGlobalFloat(SkyEnabled, 0);
                return null;
            }
            var rig = existing != null ? existing : main.gameObject.AddComponent<SkyZoneRig>();
            rig.Main = main;
            rig.Level = level;
            rig.SkyPosition = level.SkyZone.transform.position;
            if (rig.Sky == null)
            {
                var go = new GameObject("Sky camera");
                go.transform.SetParent(level.transform, false);
                rig.Sky = go.AddComponent<Camera>();
                rig.Sky.clearFlags = CameraClearFlags.SolidColor;
                rig.Sky.backgroundColor = Color.black;
                rig.Sky.enabled = Application.isPlaying; // edit-mode capture renders it explicitly
            }
            rig.Sky.backgroundColor = ClearColorOf(level.SkyZone.Props);

            rig.Sync(main.pixelWidth, main.pixelHeight);
            return rig;
        }

        /// <summary>
        /// H3.5: the sky view's clear colour. UE2 ZoneInfo.bClearToFogColor (HP3_GroundsDADA's SkyZoneInfo0) clears the zone
        /// view to its DistanceFogColor; otherwise black (UE1/HP1/HP2). Not the original (labelled): the distance fog itself
        /// is not drawn.
        /// </summary>
        static Color ClearColorOf(ActorProps zone)
        {
            if (zone == null || !zone.Bool("bClearToFogColor") || !(zone.Get("DistanceFogColor") is Unreal.Formats.Script.StructValue s)) return Color.black;
            static float C(Unreal.Formats.Script.PropertyValue v) => v is Unreal.Formats.Script.ByteValue b ? b.Value / 255f : v is Unreal.Formats.Script.IntValue i ? i.Value / 255f : 0f;
            return new Color(C(s.Get("R")), C(s.Get("G")), C(s.Get("B")), 1f).linear;
        }

        public void Detach()
        {
            if (Sky != null) UnityObjects.Destroy(Sky.gameObject);
            if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
            Shader.SetGlobalFloat(SkyEnabled, 0);
            UnityObjects.Destroy(this);
        }

        void LateUpdate()
        {
            if (Main != null && Sky != null)
            {
                // Not the original (co-op, owner 2026-11-13): a view hidden for player 1's cut scene draws no sky either.
                if (Application.isPlaying) Sky.enabled = Main.enabled;
                Sync(Main.pixelWidth, Main.pixelHeight);
            }
        }

        void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCamera;

        void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == Main && _rt != null && Sky != null)
            {
                Shader.SetGlobalTexture(SkyTex, _rt);
                Shader.SetGlobalFloat(SkyEnabled, 1);
            }
            else if (cam == Sky) Shader.SetGlobalFloat(SkyEnabled, 0);
        }

        /// <summary>Copies the main view's rotation/projection and (re)allocates the sky target at <paramref name="w"/>×<paramref name="h"/>.</summary>
        public void Sync(int w, int h)
        {
            if (Sky == null || Main == null) return;
            w = Mathf.Max(16, w);
            h = Mathf.Max(16, h);
            if (_rt == null || _rt.width != w || _rt.height != h)
            {
                if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
                _rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "HPRemake sky zone" };
                _rt.Create();
            }
            Sky.targetTexture = _rt;
            Sky.depth = Main.depth - 1;
            Sky.transform.SetPositionAndRotation(SkyPosition, Main.transform.rotation);
            Sky.fieldOfView = Main.fieldOfView;
            Sky.aspect = (float)w / h;
            Sky.nearClipPlane = Main.nearClipPlane;
            Sky.farClipPlane = Main.farClipPlane;
            Sky.cullingMask = Main.cullingMask;
            Shader.SetGlobalTexture(SkyTex, _rt);
            Shader.SetGlobalFloat(SkyEnabled, 1);
        }

        /// <summary>Renders the sky view now (edit-mode/batch captures).</summary>
        public void RenderNow(int w, int h)
        {
            Sync(w, h);
            if (Application.isBatchMode && Application.isPlaying)
            {
                // H3.4: a -batchmode player renders its views with Camera.Render (GameApp.Shot); the sky camera the same way
                // (a render request on the disabled sky camera left the sky texture black in HP3 captures).
                Sky.targetTexture = _rt;
                Sky.Render();
                return;
            }
            CaptureUtil.Render(Sky, _rt);
        }

        void OnDestroy()
        {
            if (_rt != null) { _rt.Release(); UnityObjects.Destroy(_rt); }
        }
    }

    /// <summary>Renders a camera into a target outside the normal camera loop (batch mode / edit mode).</summary>
    public static class CaptureUtil
    {
        public static void Render(Camera cam, RenderTexture target)
        {
            var req = new RenderPipeline.StandardRequest { destination = target };
            if (RenderPipeline.SupportsRenderRequest(cam, req))
                RenderPipeline.SubmitRenderRequest(cam, req);
            else
            {
                var old = cam.targetTexture;
                cam.targetTexture = target;
                cam.Render();
                cam.targetTexture = old;
            }
        }

        /// <summary>
        /// Outside the player loop (batch/edit-mode captures) SkinnedMeshRenderers are not re-skinned before a render
        /// request, so the bind pose would show. This bakes every skinned renderer under <paramref name="root"/> into a
        /// static proxy (CPU skinning of the current bone transforms, all influences) and returns an action that undoes it.
        /// Play mode and players do not need it.
        /// </summary>
        public static Action BakeSkinned(Transform root)
        {
            var undo = new List<(SkinnedMeshRenderer smr, GameObject proxy, UnityEngine.Mesh mesh)>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                var mesh = new UnityEngine.Mesh { name = smr.sharedMesh.name + " (baked)" };
                // useScale true: vertices in the renderer's local (mesh) space, so the proxy simply inherits its transform.
                smr.BakeMesh(mesh, true);
                var go = new GameObject(smr.name + " (baked)");
                go.transform.SetParent(smr.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = smr.sharedMaterials;
                mr.shadowCastingMode = smr.shadowCastingMode;
                smr.enabled = false;
                undo.Add((smr, go, mesh));
            }
            return () =>
            {
                foreach (var (smr, go, mesh) in undo)
                {
                    if (smr != null) smr.enabled = true;
                    UnityObjects.Destroy(go);
                    UnityObjects.Destroy(mesh);
                }
            };
        }

        /// <summary>Reads a render texture back as PNG bytes (sRGB, as displayed).</summary>
        public static byte[] ReadPng(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, tmp);
            RenderTexture.active = tmp;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
            var png = tex.EncodeToPNG();
            UnityObjects.Destroy(tex);
            return png;
        }
    }
}
