using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Game
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §1): the stylised crosshair of
    /// the over-the-shoulder aim camera, our own art drawn procedurally by the HPRemake/ModernCrosshair shader on a quad
    /// just in front of one player's camera (screen centre = the simulation's aim ray, PlayerView.ApplyShoulderCamera).
    /// It is drawn by its own camera only (other splitscreen cameras skip it), so it is part of that view's image and of
    /// its captures. <see cref="Show"/> sets the opacity and the locked-on look (gold, ticks turned, ring), eased.
    /// </summary>
    public sealed class ModernCrosshair : MonoBehaviour
    {
        /// <summary>The crosshair's size as a share of the view height.</summary>
        public const float ViewShare = 0.06f;
        Camera _owner;
        MeshRenderer _renderer;
        Material _material;
        float _alpha, _lock, _lockGoal, _lastShow = -1f;

        /// <summary>Opacity now (0..1; tests and evidence).</summary>
        public float Alpha => _alpha;
        /// <summary>Locked-on blend now (0..1).</summary>
        public float Lock => _lock;

        static Mesh _quad;
        static readonly int AlphaId = Shader.PropertyToID("_Alpha"), LockId = Shader.PropertyToID("_Lock");

        static Mesh Quad()
        {
            if (_quad != null) return _quad;
            _quad = new Mesh { name = "ModernCrosshairQuad" };
            _quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) };
            _quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            _quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
            return _quad;
        }

        public static ModernCrosshair Create(Camera owner)
        {
            var shader = Shader.Find("HPRemake/ModernCrosshair") ?? Resources.Load<Shader>("HPRemake/ModernCrosshair");
            var go = new GameObject("Modern crosshair");
            go.transform.SetParent(owner.transform, false);
            var c = go.AddComponent<ModernCrosshair>();
            c._owner = owner;
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            c._renderer = go.AddComponent<MeshRenderer>();
            c._renderer.shadowCastingMode = ShadowCastingMode.Off;
            c._renderer.receiveShadows = false;
            c._renderer.enabled = false;
            if (shader != null)
            {
                c._material = new Material(shader) { name = "ModernCrosshair", renderQueue = 4000 };
                c._renderer.sharedMaterial = c._material;
            }
            return c;
        }

        /// <summary>Target opacity and locked-on state (called every frame by the view; eased here).</summary>
        public void Show(float alpha, bool locked)
        {
            float now = Time.unscaledTime, dt = _lastShow < 0f ? 1f : Mathf.Clamp(now - _lastShow, 0f, 0.1f);
            _lastShow = now;
            _alpha = Mathf.Clamp01(alpha);
            _lockGoal = locked ? 1f : 0f;
            _lock = Mathf.MoveTowards(_lock, _lockGoal, dt / 0.12f);
            if (_material != null)
            {
                _material.SetFloat(AlphaId, _alpha);
                _material.SetFloat(LockId, _lock);
            }
            Place();
        }

        /// <summary>Just beyond the near plane, sized to <see cref="ViewShare"/> of the view height.</summary>
        void Place()
        {
            if (_owner == null) return;
            float d = Mathf.Max(_owner.nearClipPlane * 2.5f, 0.1f);
            float h = 2f * d * Mathf.Tan(_owner.fieldOfView * 0.5f * Mathf.Deg2Rad) * ViewShare;
            transform.localPosition = new Vector3(0f, 0f, d);
            transform.localRotation = Quaternion.identity;
            transform.localScale = new Vector3(h, h, 1f);
        }

        void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBegin;
            RenderPipelineManager.endCameraRendering += OnEnd;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBegin;
            RenderPipelineManager.endCameraRendering -= OnEnd;
            if (_renderer != null) _renderer.enabled = false;
        }

        void OnBegin(ScriptableRenderContext ctx, Camera cam)
        {
            if (_renderer != null) _renderer.enabled = cam == _owner && _alpha > 0.01f && _material != null;
        }

        void OnEnd(ScriptableRenderContext ctx, Camera cam)
        {
            if (_renderer != null) _renderer.enabled = false;
        }

        void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
