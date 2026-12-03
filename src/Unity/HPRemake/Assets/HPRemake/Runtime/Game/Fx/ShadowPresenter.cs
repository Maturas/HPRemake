using System;
using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Game
{
    /// <summary>
    /// Blob shadows (Engine.ActorShadow / HarryShadow / baseChar shadows): the decal ActorShadow.Update attaches under
    /// its owner every rendered frame, drawn as one textured quad on the floor hit below the owner, with the shadow
    /// actor's texture (Engine.ShadowT) and style (STY_Modulated: 2·src·dst, the MaterialLibrary device state).
    ///
    /// Size: ActorShadow.Update sets DrawScale = max(RenderExtent.X, RenderExtent.Y)·ShadowSizeFactor(0.75)/max(USize,
    /// VSize), i.e. the decal spans 0.75 × the owner's larger horizontal render extent; the render extent is taken from
    /// the owner's drawn mesh bounds (half sizes). **Approximation**: AttachDecal clips the decal onto every surface
    /// within reach (stairs, ledges); here it is a single flat quad on the first floor hit, lifted 1 UU (the script's
    /// Loc.Z += 1) along the floor normal.
    /// </summary>
    public sealed class ShadowPresenter : MonoBehaviour
    {
        public GameSession Session;
        public const float ShadowSizeFactor = 0.75f;
        public int Drawn { get; private set; }

        readonly List<ShadowSource> _read = new List<ShadowSource>();
        readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        Mesh _mesh;
        readonly List<Vector3> _pos = new List<Vector3>();
        readonly List<Vector2> _uv = new List<Vector2>();
        readonly List<Vector2> _corner = new List<Vector2>();
        readonly List<Color> _col = new List<Color>();
        readonly Dictionary<string, List<int>> _idx = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        GameContentSource _content;
        object _lastSim;

        void LateUpdate()
        {
            Drawn = 0;
            var sim = Session != null ? Session.FxFeed : null;
            if (sim == null || Session.Presenter == null) return;
            var content = Session.Level != null ? Session.Level.Source : null;
            // A level change destroys the content's textures (ClearUnityObjects): rebuild materials for a new simulation.
            if (content != _content || sim.FxEpoch != _lastSim) { ClearMaterials(); _content = content; _lastSim = sim.FxEpoch; }
            _read.Clear();
            sim.ReadShadows(_read);
            _pos.Clear(); _uv.Clear(); _corner.Clear(); _col.Clear();
            foreach (var l in _idx.Values) l.Clear();
            foreach (var s in _read)
            {
                if (!s.Hit || s.Texture == null) continue;
                var go = Session.Presenter.VisualOf(s.OwnerId);
                if (go == null || !go.activeInHierarchy) continue;
                var r = go.GetComponentInChildren<Renderer>();
                if (r == null) continue;
                var ext = r.bounds.extents;
                float half = ShadowSizeFactor * Mathf.Max(ext.x, ext.z); // half side = 0.75 × the larger half extent: the decal spans 0.75 of the owner's width
                var n = UnrealSpace.DirToUnity(s.NX, s.NY, s.NZ).normalized;
                if (n.sqrMagnitude < 0.5f) n = Vector3.up;
                var centre = UnrealSpace.ToUnity(s.HitX, s.HitY, s.HitZ) + n * UnrealSpace.UnitScale;
                var t = Vector3.Cross(n, Mathf.Abs(n.z) < 0.9f ? Vector3.forward : Vector3.right).normalized;
                var b = Vector3.Cross(n, t);
                if (!_idx.TryGetValue(s.Texture, out var idx)) _idx[s.Texture] = idx = new List<int>();
                int v0 = _pos.Count;
                for (int k = 0; k < 4; k++)
                {
                    float x = (k == 0 || k == 3) ? -half : half, y = k < 2 ? -half : half;
                    _pos.Add(centre + t * x + b * y);
                    _corner.Add(Vector2.zero);
                    _uv.Add(new Vector2((k == 0 || k == 3) ? 0f : 1f, k < 2 ? 0f : 1f));
                    _col.Add(Color.white);
                }
                idx.Add(v0); idx.Add(v0 + 1); idx.Add(v0 + 2); idx.Add(v0 + 2); idx.Add(v0 + 3); idx.Add(v0);
                Drawn++;
            }
            if (_mesh == null) { _mesh = new Mesh { name = "blob shadows", indexFormat = IndexFormat.UInt32 }; _mesh.MarkDynamic(); }
            _mesh.Clear();
            if (Drawn == 0) return;
            _mesh.SetVertices(_pos);
            _mesh.SetUVs(0, _uv);
            _mesh.SetUVs(1, _corner);
            _mesh.SetColors(_col);
            var subs = new List<(Material m, List<int> idx)>();
            foreach (var kv in _idx) if (kv.Value.Count > 0) { var m = MaterialFor(kv.Key); if (m != null) subs.Add((m, kv.Value)); }
            _mesh.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) _mesh.SetTriangles(subs[i].idx, i);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            for (int i = 0; i < subs.Count; i++)
            {
                ProceduralTextures.MarkDrawn(subs[i].m.mainTexture); // PERF round 4: an animated texture steps only while drawn
                Graphics.RenderMesh(new RenderParams(subs[i].m) { layer = gameObject.layer }, _mesh, i, Matrix4x4.identity);
            }
        }

        Material MaterialFor(string tex)
        {
            if (_materials.TryGetValue(tex, out var m)) return m;
            m = null;
            var shader = Shader.Find("HPRemake/UE1Particle") ?? Resources.Load<Shader>("HPRemake/UE1Particle");
            TextureAsset t = null;
            try { t = _content?.Textures.Get(tex); }
            catch (Exception ex) { Debug.LogWarning($"[Shadows] {tex}: {ex.Message}"); }
            if (shader != null && t?.Texture != null)
            {
                m = new Material(shader) { name = $"blob shadow {tex}" };
                m.SetTexture("_MainTex", t.Texture);
                MaterialLibrary.ApplyDeviceState(m, 0x40u /* PF_Modulated (STY_Modulated) */, SurfaceKind.Sprite);
            }
            _materials[tex] = m;
            return m;
        }

        void ClearMaterials()
        {
            foreach (var m in _materials.Values) if (m != null) Destroy(m);
            _materials.Clear();
        }

        void OnDestroy()
        {
            ClearMaterials();
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
