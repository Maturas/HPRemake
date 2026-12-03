using System;
using System.Collections.Generic;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Faithful UE1 lighting (default mode): the lighting agent's engine-free LightMapBuilder/MeshLighting
    /// (docs/specs/ue1-lighting.md §11) wired into the scene.
    /// * BSP: atlas page → global _HPLightMap (RGBA8 = 2·L7, linear, bilinear, clamp, no mips), per-vertex atlas UV in
    ///   UV1, animated/dynamic light layers → _HPLayers (array, channel k%4 of slice k/4), merged per pixel in the shader
    ///   with per-frame colours AnimatedLight.ColorAt (→ _HPLightData). Vertex colour alpha 1 marks lightmapped vertices.
    /// * Meshes and movers: per-vertex UE1 mesh lighting (MeshLighting.Setup/Shade) in the vertex colour, alpha 0.5.
    /// * Screen rule: pixel = min(1, texture_srgb · 4·L7/255), converted to linear once (UE1Surface.shader).
    /// Deviations (labelled): mesh lights are not occluded (the original tests UModel::FastLineCheck light→actor; no
    /// collision world yet) and are computed once per Enable and every 2 s, from the pose at that time, with the
    /// specular eye vector along the vertex normal (no camera dependence); mover brushes get mesh lighting because the
    /// library does not build their lightmaps (spec §10); volumetric/fog maps are not drawn.
    /// </summary>
    public sealed class FaithfulLighting : ILightingMode
    {
        public LightingMode Mode => LightingMode.Faithful;
        public string Label => "Faithful (UE1)";
        public bool IsAvailable(LevelInstance level) => level != null && level.Map != null && level.Model != null;

        static readonly int LightMapId = Shader.PropertyToID("_HPLightMap");
        static readonly int LayersId = Shader.PropertyToID("_HPLayers");
        static readonly int LightDataId = Shader.PropertyToID("_HPLightData");
        static readonly int SurfLayersId = Shader.PropertyToID("_HPSurfLayers");
        static readonly int FrameId = Shader.PropertyToID("_HPFrame");
        static readonly int AtlasSizeId = Shader.PropertyToID("_HPAtlasSize");

        /// <summary>Per-level state, kept on the level object so switching modes back and forth is cheap.</summary>
        public sealed class Data : MonoBehaviour
        {
            public LevelLighting Lighting;
            public ScriptActorDefaults Defaults;
            public MeshLighting Meshes;
            public Texture2D Page, LightData, SurfLayers;
            public Texture2DArray Layers;
            public Color[] LightPixels;
            public readonly List<(Renderer r, UnityEngine.Mesh original, UnityEngine.Mesh copy)> MeshCopies = new List<(Renderer, UnityEngine.Mesh, UnityEngine.Mesh)>();
            public int Frame;
            public float NextRelight;
            /// <summary>PERF round 2: the periodic relight's progress (next level actor index; the cycle's start time).</summary>
            public int RelightCursor = -1;
            public float RelightStart;
            /// <summary>L60: mover renderers drawn with their own BSP lightmaps (no mesh/mover relight).</summary>
            public readonly HashSet<Renderer> LightmappedMovers = new HashSet<Renderer>();
            public double BuildMs;

            void OnDestroy() => Release();

            public void Release()
            {
                UnityObjects.Destroy(Page);
                UnityObjects.Destroy(LightData);
                UnityObjects.Destroy(SurfLayers);
                UnityObjects.Destroy(Layers);
                foreach (var (_, _, copy) in MeshCopies) UnityObjects.Destroy(copy);
                MeshCopies.Clear();
            }
        }

        public static Data Prepare(LevelInstance level)
        {
            var d = level.GetComponent<Data>();
            if (d != null) return d;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            d = level.gameObject.AddComponent<Data>();
            var src = level.Source ?? GameContentSource.Shared;
            // L60 (owner feedback FB1119: secret wall/floor pieces lighter or darker than the walls around them): movers are
            // BSP — each brush surface keeps its own stored lightmap (lights + shadow masks); they are built with the BSP's
            // code into the same atlas and drawn with the BSP's lightmap rule. **Not the original (labelled):** built once at
            // the brush's stored pose (UE1 relights a moving brush every frame; a mover away from its rest pose keeps it).
            var movers = new List<MoverLightInput>();
            var moverViews = new Dictionary<string, MoverSurfaceLights>();
            foreach (var view in level.Actors)
            {
                if (view == null || view.DrawType != 3) continue;
                var msl = view.GetComponentInChildren<MoverSurfaceLights>(true);
                if (msl == null || msl.Brush == null || string.IsNullOrEmpty(msl.ActorName) || moverViews.ContainsKey(msl.ActorName)) continue;
                int zone = level.Map?.MainModel != null ? MeshLighting.PointRegion(level.Map.MainModel, msl.Transform.Location).zone : 0;
                movers.Add(new MoverLightInput { Name = msl.ActorName, Brush = msl.Brush, Transform = msl.Transform, Zone = Math.Max(0, zone),
                                                 LightMapFacets = msl.LightMapFacets });
                moverViews[msl.ActorName] = msl;
            }
            src.WithClasses(reg =>
            {
                d.Defaults = new ScriptActorDefaults(reg);
                d.Lighting = LightMapBuilder.Build(level.Map, d.Defaults, new LightingOptions { PageSize = 0, Padding = 1, KeepTexels = false }, movers);
                d.Meshes = new MeshLighting(d.Lighting, d.Defaults);
                return 0;
            });
            var lit = d.Lighting;
            if (lit.Pages.Count > 1) level.Stats.Problems.Add($"faithful lighting: {lit.Pages.Count} atlas pages, only page 0 is drawn");
            foreach (var w in lit.Warnings) level.Stats.Problems.Add("faithful lighting: " + w);
            int size = lit.PageSize;
            if (lit.Pages.Count > 0)
            {
                d.Page = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                    { name = level.MapName + " lightmap atlas", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                // Row 0 = v 0 (top): uploaded as is, like every texture here, so atlas UVs apply unchanged.
                d.Page.SetPixelData(lit.Pages[0], 0);
                d.Page.Apply(false, true);
            }
            int groups = Math.Max(1, lit.LayerGroups);
            d.Layers = new Texture2DArray(Math.Max(1, size), Math.Max(1, size), groups, TextureFormat.RGBA32, false, true)
                { name = level.MapName + " light layers", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var zero = new byte[Math.Max(1, size) * Math.Max(1, size) * 4];
            for (int g = 0; g < groups; g++)
            {
                byte[] px = lit.LayerPages.Count > 0 && lit.LayerPages[0] != null && g < lit.LayerPages[0].Length ? lit.LayerPages[0][g] : null;
                d.Layers.SetPixelData(px ?? zero, 0, g);
            }
            d.Layers.Apply(false, true);

            int na = Math.Max(1, lit.Animated.Count);
            d.LightData = new Texture2D(na, 3, TextureFormat.RGBAFloat, false, true) { name = "light data", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            d.LightPixels = new Color[na * 3];

            // Layer tables: one row per lightmap rect with layers, texel k = animated light index of layer k.
            var rows = new Dictionary<SurfaceLightmap, int>();
            int maxLayers = 1;
            foreach (var s in lit.Surfaces)
                if (s.LayerLights != null && s.LayerLights.Length > 0) { rows[s] = rows.Count; maxLayers = Math.Max(maxLayers, s.LayerLights.Length); }
            d.SurfLayers = new Texture2D(maxLayers, Math.Max(1, rows.Count), TextureFormat.RFloat, false, true) { name = "surface layers", filterMode = FilterMode.Point };
            var table = new float[maxLayers * Math.Max(1, rows.Count)];
            foreach (var kv in rows)
                for (int k = 0; k < kv.Key.LayerLights.Length; k++)
                {
                    int light = kv.Key.LayerLights[k];
                    int ai = lit.AnimatedIndexOfLight != null && light >= 0 && light < lit.AnimatedIndexOfLight.Length ? lit.AnimatedIndexOfLight[light] : -1;
                    table[kv.Value * maxLayers + k] = Math.Max(0, ai);
                }
            d.SurfLayers.SetPixelData(table, 0);
            d.SurfLayers.Apply(false, true);

            // BSP vertices: atlas UV (UV1), layer row/count (UV2), colour alpha 1 = lightmapped.
            int lightmapped = 0, without = 0;
            foreach (var b in level.Bsp)
            {
                int n = b.Mesh.vertexCount;
                var uv1 = new Vector2[n];
                var uv2 = new Vector2[n];
                var col = new Color32[n];
                int v = 0;
                foreach (var list in b.Polygons)
                    foreach (var poly in list)
                    {
                        var uvs = lit.AtlasUVs(poly);
                        var sl = uvs != null ? lit.Get(poly.Surf, poly.FrontZone) : null;
                        Vector2 layer = sl != null && rows.TryGetValue(sl, out int row) ? new Vector2(row, sl.LayerLights.Length) : Vector2.zero;
                        for (int k = 0; k < poly.Vertices.Length; k++, v++)
                        {
                            if (uvs != null) { uv1[v] = new Vector2(uvs[k].X, uvs[k].Y); col[v] = new Color32(255, 255, 255, 255); }
                            uv2[v] = layer;
                        }
                        if (uvs != null) lightmapped++; else without++;
                    }
                b.Mesh.SetUVs(1, uv1);
                b.Mesh.SetUVs(2, uv2);
                b.Mesh.colors32 = col;
                b.Mesh.UploadMeshData(false);
            }
            // L60: mover meshes: the atlas UV of each vertex (its brush-space point on its surface's rect), layer row, alpha 1.
            int moversLit = 0;
            foreach (var kv in moverViews)
            {
                if (!lit.MoverRects.TryGetValue(kv.Key, out var mrects)) continue;
                var msl = kv.Value;
                var mf = msl.GetComponent<MeshFilter>();
                var mr = msl.GetComponent<Renderer>();
                var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null || mr == null || msl.VertexSurf == null || msl.VertexSurf.Length != mesh.vertexCount) continue;
                // FB1119 L63: rects per stored lightmap (the vertex's polygon's) when the brush's lightmaps were paired with
                // its polygons; else per surface (L60's rule).
                var perVertex = msl.LightMapFacets != null && msl.VertexLightMap != null && msl.VertexLightMap.Length == mesh.vertexCount
                    ? msl.VertexLightMap : msl.VertexSurf;
                var mv = mesh.vertices;
                int n = mv.Length;
                var uv1 = new Vector2[n];
                var uv2 = new Vector2[n];
                var col = new Color32[n];
                bool ok = true;
                var xf = msl.Transform;
                for (int v = 0; v < n && ok; v++)
                {
                    int s = perVertex[v];
                    var r = s >= 0 && s < mrects.Length ? mrects[s] : null;
                    if (r == null || r.Page != 0) { ok = false; break; }
                    var l = UnrealSpace.ToUnreal(mv[v]);   // brush-local: (raw − PrePivot) ⊙ MainScale
                    var raw = new Vec3(l.X / (xf.MainScale.X != 0 ? xf.MainScale.X : 1f), l.Y / (xf.MainScale.Y != 0 ? xf.MainScale.Y : 1f),
                                       l.Z / (xf.MainScale.Z != 0 ? xf.MainScale.Z : 1f)) + xf.PrePivot;
                    var uv = lit.AtlasUV(r, raw);
                    uv1[v] = new Vector2(uv.X, uv.Y);
                    uv2[v] = rows.TryGetValue(r, out int row) ? new Vector2(row, r.LayerLights.Length) : Vector2.zero;
                    col[v] = new Color32(255, 255, 255, 255);
                }
                if (!ok) continue;
                mesh.SetUVs(1, uv1);
                mesh.SetUVs(2, uv2);
                mesh.colors32 = col;
                mesh.UploadMeshData(false);
                d.LightmappedMovers.Add(mr);
                moversLit++;
            }
            d.BuildMs = sw.Elapsed.TotalMilliseconds;
            Debug.Log($"[Faithful] {level.MapName}: {lit.Stats} page {size} groups {lit.LayerGroups} animated {lit.Animated.Count}; " +
                      $"polys lit {lightmapped}, without lightmap {without}; movers lightmapped {moversLit}/{moverViews.Count}; {d.BuildMs:0} ms");
            return d;
        }

        public void Enable(LevelInstance level, LightingController c)
        {
            // H3.4: HP3 (UE2) levels carry their own lightmaps (Ue2LevelBuilder) and light meshes through Ue2MeshShading;
            // the faithful mode only switches the shaders' lit path on (HP_LIGHTING_LIGHTMAP).
            if (level != null && level.Ue2ActorLights != null) return;
            var d = Prepare(level);
            Shader.SetGlobalTexture(LightMapId, d.Page != null ? d.Page : Texture2D.blackTexture);
            Shader.SetGlobalTexture(LayersId, d.Layers);
            Shader.SetGlobalTexture(LightDataId, d.LightData);
            Shader.SetGlobalTexture(SurfLayersId, d.SurfLayers);
            Shader.SetGlobalFloat(AtlasSizeId, d.Lighting.PageSize);
            Relight(level, d, c != null ? c.TimeSeconds : 0);
            Tick(level, c != null ? c.TimeSeconds : 0);
        }

        public void Disable(LevelInstance level, LightingController c)
        {
            if (level != null && level.Ue2ActorLights != null) { Ue2MeshShading.Clear(); return; }
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null) return;
            foreach (var (r, original, _) in d.MeshCopies)
            {
                if (r is SkinnedMeshRenderer smr && smr != null) smr.sharedMesh = original;
                else if (r != null && r.GetComponent<MeshFilter>() is MeshFilter mf) mf.sharedMesh = original;
            }
            foreach (var (_, _, copy) in d.MeshCopies) UnityObjects.Destroy(copy);
            d.MeshCopies.Clear();
        }

        /// <summary>
        /// Script-controlled lights (TriggerLight and other Light subclasses whose LightBrightness the game changes, e.g.
        /// Engine.TriggerLight.Tick: LightBrightness = Alpha · InitialBrightness): their lightmap layer is scaled by the
        /// simulation's current LightBrightness over the map's stored value (AnimatedLight.ScriptScale).
        /// <paramref name="brightnessOf"/> returns the live actor's LightBrightness by object name, or a negative value when
        /// unknown (the light then keeps its stored brightness). Mesh lighting keeps the stored value (**Not the original**,
        /// meshes are relit every 2 s from the map's lights). Returns the number of lights read.
        /// </summary>
        public static int ApplyScriptLights(LevelInstance level, Func<string, float> brightnessOf)
        {
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null || d.Lighting == null || brightnessOf == null) return 0;
            int n = 0;
            foreach (var a in d.Lighting.Animated)
            {
                if (!a.ScriptControlled || string.IsNullOrEmpty(a.Light.Name)) continue;
                float b = brightnessOf(a.Light.Name);
                if (b < 0) continue;
                a.ScriptScale = a.Light.Brightness > 0 ? b / a.Light.Brightness : 0f;
                n++;
            }
            return n;
        }

        /// <summary>A moving light source of this frame (ue1-lighting.md §4 "Dynamic (Opt 2)": spell projectiles, Filch's lantern).</summary>
        public struct DynamicLight
        {
            public float X, Y, Z;
            public string ClassName;
            public float DrawScale;
            public byte Type, Effect, Brightness, Hue, Saturation, Radius;
        }

        static readonly int DynPosId = Shader.PropertyToID("_HPDynPos");
        static readonly int DynColId = Shader.PropertyToID("_HPDynCol");
        static readonly int DynParId = Shader.PropertyToID("_HPDynPar");
        static readonly int DynCountId = Shader.PropertyToID("_HPDynCount");
        public const int MaxDynamicLights = 8;
        static readonly Vector4[] _dynPos = new Vector4[MaxDynamicLights], _dynCol = new Vector4[MaxDynamicLights], _dynPar = new Vector4[MaxDynamicLights];

        /// <summary>
        /// LightPeriod / LightRadiusInner of the moving light classes HP.Sim carries no field for (class defaults:
        /// Hub4.FilchLantern LightPeriod 68, LightRadiusInner 100; HPBase.baseSpell 0/0). Others: 0.
        /// </summary>
        static (byte period, byte inner) ClassLightExtras(string cls) =>
            string.Equals(cls, "FilchLantern", StringComparison.OrdinalIgnoreCase) ? ((byte)68, (byte)100) : ((byte)0, (byte)0);

        /// <summary>
        /// Moving lights for this frame (UE1 dynamic lights: recomputed every frame, no shadow mask), drawn by UE1Surface
        /// on lightmapped BSP (surface rules of SurfaceLighting per pixel) and on mesh-lit pixels (mesh rule, §7). The
        /// nearest <see cref="MaxDynamicLights"/> to <paramref name="eye"/> are kept. **Not the original:** per pixel
        /// instead of per lightmap texel / per vertex; meshes assume ScaleGlow 1; the mesh selection rule (3 strongest)
        /// is not applied. Returns the number of lights set.
        /// </summary>
        public static int SetDynamicLights(LevelInstance level, List<DynamicLight> lights, double time, Vector3 eyeUnreal)
        {
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null || d.Lighting == null || lights == null || lights.Count == 0 || !DynamicLightsEnabled) { Shader.SetGlobalFloat(DynCountId, 0); LastDynamicLights = ""; return 0; }
            if (lights.Count > MaxDynamicLights)
                lights.Sort((a, b) => Dist2(a, eyeUnreal).CompareTo(Dist2(b, eyeUnreal)));
            int n = Math.Min(MaxDynamicLights, lights.Count);
            for (int k = 0; k < n; k++)
            {
                var l = lights[k];
                var (period, inner) = ClassLightExtras(l.ClassName);
                var la = new LightActor
                {
                    Type = (Unreal.Formats.Levels.Lighting.LightType)l.Type, Effect = (LightEffect)l.Effect, Brightness = l.Brightness, Hue = l.Hue,
                    Saturation = l.Saturation, Radius = l.Radius, RadiusInner = inner, Period = period,
                };
                float br = LightTypes.Brightness(la, time, LightFrameRandom.For(d.Frame, 1000 + k));
                LightTypes.Color(la, br, d.Lighting.LevelBrightness, out float r, out float g, out float b);
                float R = Math.Max(l.DrawScale, 1f) * (l.Radius + 1) * 25f;
                float innerR = inner * R / 256f;
                float wa = 0, wb = 0;
                if (la.Effect == LightEffect.TorchWaver) { wa = 0.95f; wb = 0.05f; }
                else if (la.Effect == LightEffect.FireWaver) { wa = 0.8f; wb = 0.2f; }
                else if (la.Effect == LightEffect.WateryShimmer) { wa = 0.6f; wb = 0.4f; }
                _dynPos[k] = new Vector4(l.X, l.Y, l.Z, R);
                _dynCol[k] = new Vector4(r, g, b, wa);
                _dynPar[k] = new Vector4(wb, la.Effect == LightEffect.NonIncidence ? 1 : 0, innerR > 0 && innerR < R ? R / (R - innerR) : 1f, 0);
            }
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < n; k++)
                sb.Append(lights[k].ClassName).Append(" t").Append(lights[k].Type).Append(" e").Append(lights[k].Effect).Append(" b").Append(lights[k].Brightness)
                  .Append(" R").Append(_dynPos[k].w.ToString("0")).Append(" c").Append(_dynCol[k].x.ToString("0.00")).Append('/').Append(_dynCol[k].y.ToString("0.00")).Append('/').Append(_dynCol[k].z.ToString("0.00"))
                  .Append(" w").Append(_dynCol[k].w.ToString("0.00")).Append('/').Append(_dynPar[k].x.ToString("0.00")).Append(" k").Append(_dynPar[k].y).Append(" i").Append(_dynPar[k].z.ToString("0.00")).Append("; ");
            LastDynamicLights = sb.ToString();
            Shader.SetGlobalVectorArray(DynPosId, _dynPos);
            Shader.SetGlobalVectorArray(DynColId, _dynCol);
            Shader.SetGlobalVectorArray(DynParId, _dynPar);
            Shader.SetGlobalFloat(DynCountId, n);
            return n;
        }

        /// <summary>The moving lights of the last <see cref="SetDynamicLights"/> (tour log).</summary>
        public static string LastDynamicLights = "";
        /// <summary>Draw moving lights (tests compare with and without).</summary>
        public static bool DynamicLightsEnabled = true;

        static float Dist2(in DynamicLight l, Vector3 e) { float dx = l.X - e.x, dy = l.Y - e.y, dz = l.Z - e.z; return dx * dx + dy * dy + dz * dz; }

        /// <summary>Object names of the level's script-controlled lights (what the host sends to online clients).</summary>
        public static void ScriptLightNames(LevelInstance level, List<string> into)
        {
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null || d.Lighting == null) return;
            foreach (var a in d.Lighting.Animated)
                if (a.ScriptControlled && !string.IsNullOrEmpty(a.Light.Name)) into.Add(a.Light.Name);
        }

        public void Tick(LevelInstance level, float time)
        {
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null) return;
            var lit = d.Lighting;
            d.Frame++;
            int na = d.LightData.width;
            for (int i = 0; i < lit.Animated.Count; i++)
            {
                var a = lit.Animated[i];
                a.ColorAt(time, lit.LevelBrightness, LightFrameRandom.For(d.Frame, a.LightIndex), out float r, out float g, out float b);
                d.LightPixels[i] = new Color(r, g, b, a.Subtractive ? 1 : 0);
                var l = a.Light;
                int phase = (SpatialEffects.WaveTime(l, time) + l.Phase * 256) & 0xffff;
                d.LightPixels[na + i] = new Color(l.Location.X, l.Location.Y, l.Location.Z, phase);
                float wa = 0, wb = 0;
                // Waver (Render.dll!0x3420, spec §6): Torch .95/.05, Fire .8/.2, Watery .6/.4.
                if (l.Effect == LightEffect.TorchWaver) { wa = 0.95f; wb = 0.05f; }
                else if (l.Effect == LightEffect.FireWaver) { wa = 0.8f; wb = 0.2f; }
                else if (l.Effect == LightEffect.WateryShimmer) { wa = 0.6f; wb = 0.4f; }
                float kind = l.Effect == LightEffect.SlowWave ? 1 : l.Effect == LightEffect.Interference ? 2 : 0;
                d.LightPixels[2 * na + i] = new Color(wa, wb, kind, 0);
            }
            d.LightData.SetPixels(d.LightPixels);
            d.LightData.Apply(false);
            Shader.SetGlobalFloat(FrameId, d.Frame & 0xffff);
            if (Application.isPlaying) RelightSlice(level, d, time);
        }

        /// <summary>
        /// PERF round 2 (docs/milestones/PERF.md; not the original, cost compromise like the 2 s period itself): the periodic
        /// relight of the placed meshes and movers is spread over the 2 s instead of done in one frame — Grandstaircase_hub's
        /// hundreds of placed meshes (skinned bakes and per-vertex lighting) made a hitch every 2 s, in single player too.
        /// Each actor is still relit once per cycle, at its own frame of it (its time effects sampled then).
        /// </summary>
        static void RelightSlice(LevelInstance level, Data d, double time)
        {
            var actors = level.Actors;
            if (d.RelightCursor < 0)
            {
                if (Time.time < d.NextRelight) return;
                d.RelightCursor = 0;
                d.RelightStart = Time.time;
                d.NextRelight = Time.time + 2f;
            }
            const float Spread = 1.5f;   // the cycle's work is done within 1.5 s of the 2 s period
            int target = Mathf.Clamp(Mathf.CeilToInt(actors.Count * Mathf.Clamp01((Time.time - d.RelightStart) / Spread)), d.RelightCursor + 1, actors.Count);
            for (; d.RelightCursor < target && d.RelightCursor < actors.Count; d.RelightCursor++) RelightOne(level, d, actors[d.RelightCursor], time);
            if (d.RelightCursor >= actors.Count) d.RelightCursor = -1;
        }

        /// <summary>Recomputes mesh lighting now (after actors were moved by hand).</summary>
        public static void Relight(LevelInstance level, double time)
        {
            var d = level.GetComponent<Data>();
            if (d != null) Relight(level, d, time);
        }

        /// <summary>UE1 mesh lighting into per-instance vertex colours (meshes and movers).</summary>
        public static void Relight(LevelInstance level, Data d, double time)
        {
            if (Application.isPlaying) d.NextRelight = Time.time + 2f;
            d.RelightCursor = -1;   // a full relight completes any spread cycle (PERF round 2)
            foreach (var view in level.Actors) RelightOne(level, d, view, time);
        }

        static void RelightOne(LevelInstance level, Data d, ActorView view, double time)
        {
            if (view == null) return;
            bool isMesh = view.Animator != null;
            bool isMover = view.DrawType == 3 && !isMesh;
            if (!isMesh && !isMover) return;
            var renderer = isMesh ? view.Animator.GetComponent<Renderer>() : view.GetComponentInChildren<MeshRenderer>();
            if (renderer == null || !renderer.enabled) return;
            if (isMover && d.LightmappedMovers.Contains(renderer)) return;   // L60: drawn with its own BSP lightmaps
            var p = view.Props;
            ActorLighting al;
            var loc = UnrealSpace.ToUnreal(view.transform.position);
            if (view.HasLightLocation) { loc.X = view.LightX; loc.Y = view.LightY; loc.Z = view.LightZ; }   // K6: Actor->Location
            lock (level.Source.Sync)
                al = d.Meshes.Setup(loc, p.Float("ScaleGlow", 1f), p.Byte("AmbientGlow"), p.Bool("bUnlit"), p.Bool("bSpecialLit"),
                    p.Float("SpecularGlow", 1f), p.Byte("SpecularWidth", 170), time);
            ShadeRenderer(d, renderer, al);
            if (isMover) LightMover(d, renderer, al.Zone, p.Bool("bSpecialLit"), time);
        }

        public const int MaxMoverLights = 8;
        static readonly Vector4[] _movPos = new Vector4[MaxMoverLights], _movCol = new Vector4[MaxMoverLights], _movPar = new Vector4[MaxMoverLights];
        static MaterialPropertyBlock _movBlock;
        /// <summary>Movers lit with the BSP surface rule (owner feedback L52; off = the former mesh rule, tests).</summary>
        public static bool MoverSurfaceRule = true;

        /// <summary>
        /// Owner feedback L52 (movable wall pieces drawn noticeably lighter than the walls around them): a mover brush is BSP
        /// in UE1 — its surfaces take the lightmap (surface) rule, 4·L7/255 with L7 = zone ambient + Σ Falloff·cos per light
        /// (ue1-lighting.md §6/§8), not the mesh rule (2·cos + specular; with our eye-along-the-normal stand-in the specular
        /// alone added up to 2·cos² per light). The shader evaluates the surface rule per pixel (UE1Surface MoverL7) from
        /// the up-to-<see cref="MaxMoverLights"/> static lights whose sphere reaches the brush (strongest first), set here
        /// per renderer. **Not the original (labelled):** the brush's stored lightmaps/shadow bits are not rebuilt (no
        /// shadows on movers; spec §10), spot cones and time effects are frozen at the relight (every 2 s).
        /// </summary>
        static void LightMover(Data d, Renderer r, int zone, bool specialLit, double time)
        {
            if (_movBlock == null) _movBlock = new MaterialPropertyBlock();
            r.GetPropertyBlock(_movBlock);
            if (!MoverSurfaceRule || d.Lighting == null) { _movBlock.SetVector("_HPMovAmbient", Vector4.zero); r.SetPropertyBlock(_movBlock); return; }
            var lit = d.Lighting;
            var b = r.bounds;
            var c = UnrealSpace.ToUnreal(b.center);
            float ext = b.extents.magnitude / UnrealSpace.UnitScale;
            var cand = new List<(LightActor l, int index, float key)>();
            // L52 round-4 follow-up (Mover5 in Grandstaircase_hub's dark corridor brighter than the walls around it): the
            // brush's own stored lighting decides which lights reach which surface (MoverLighting) — only those lights,
            // weighted per surface by their stored shadow masks; the radius rule below only for a brush without it.
            var stored = r.GetComponent<MoverSurfaceLights>();
            if (stored != null && stored.Surfaces != null && StoredMoverLights(d, r, stored, zone, time, c, ext)) return;
            for (int i = 0; i < lit.Lights.Count; i++)
            {
                var l = lit.Lights[i];
                if (l == null || l.Type == Unreal.Formats.Levels.Lighting.LightType.None || l.Brightness == 0 || l.bSpecialLit != specialLit) continue;
                if (l.Effect == LightEffect.OmniBumpMap) continue;
                float R = l.WorldRadius;
                float dx = l.Location.X - c.X, dy = l.Location.Y - c.Y, dz = l.Location.Z - c.Z;
                float dist = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist - ext >= R) continue;
                cand.Add((l, i, (1f - Mathf.Max(0f, dist - ext) / R) * l.Brightness));
            }
            cand.Sort((x, y) => y.key.CompareTo(x.key));
            int n = Math.Min(MaxMoverLights, cand.Count);
            var rnd = new LightFrameRandom { Flicker = 0.75f };
            for (int k = 0; k < n; k++)
            {
                var (l, index, _) = cand[k];
                float br = LightTypes.Brightness(l, time, rnd);
                int ai = lit.AnimatedIndexOfLight != null && index < lit.AnimatedIndexOfLight.Length ? lit.AnimatedIndexOfLight[index] : -1;
                if (ai >= 0 && ai < lit.Animated.Count) br = Math.Min(1f, br * lit.Animated[ai].ScriptScale);
                LightTypes.Color(l, br, lit.LevelBrightness, out float cr, out float cg, out float cb);
                float R = l.WorldRadius, inner = l.RadiusInner * R / 256f;
                _movPos[k] = new Vector4(l.Location.X, l.Location.Y, l.Location.Z, R);
                _movCol[k] = new Vector4(cr, cg, cb, l.bDarkLight ? 1f : 0f);
                _movPar[k] = new Vector4(0f, l.Effect == LightEffect.NonIncidence ? 1f : 0f, inner > 0 && inner < R ? R / (R - inner) : 1f, 0f);
            }
            for (int k = n; k < MaxMoverLights; k++) { _movPos[k] = Vector4.zero; _movCol[k] = Vector4.zero; _movPar[k] = Vector4.zero; }
            int ar = 0, ag = 0, ab = 0;
            if (lit.Zones != null && lit.Zones.Length > 0) lit.Zones[zone >= 0 && zone < lit.Zones.Length ? zone : 0].LightmapAmbient(out ar, out ag, out ab);
            _movBlock.SetVectorArray("_HPMovPos", _movPos);
            _movBlock.SetVectorArray("_HPMovCol", _movCol);
            _movBlock.SetVectorArray("_HPMovPar", _movPar);
            _movBlock.SetFloat("_HPMovCount", n);
            _movBlock.SetVector("_HPMovAmbient", new Vector4(ar, ag, ab, 1f));
            r.SetPropertyBlock(_movBlock);
        }

        /// <summary>Mover rule from the brush's stored per-surface lights (see <see cref="MoverSurfaceLights"/>); false: none usable.</summary>
        static bool StoredMoverLights(Data d, Renderer r, MoverSurfaceLights stored, int zone, double time, Vec3 c, float ext)
        {
            var lit = d.Lighting;
            if (_lightByRef == null || _lightByRefOf != lit)
            {
                _lightByRef = new Dictionary<int, int>();
                for (int i = 0; i < lit.Lights.Count; i++) if (lit.Lights[i] != null) _lightByRef[lit.Lights[i].ObjectRef] = i;
                _lightByRefOf = lit;
            }
            // The mover's lights: every light a surface lists (strongest stored contribution first, at most MaxMoverLights).
            var best = new Dictionary<int, float>();
            foreach (var sl in stored.Surfaces)
            {
                if (sl == null) continue;
                for (int k = 0; k < sl.LightRefs.Length; k++)
                {
                    if (!_lightByRef.TryGetValue(sl.LightRefs[k], out int li)) continue;
                    var l = lit.Lights[li];
                    if (l.Type == Unreal.Formats.Levels.Lighting.LightType.None || l.Brightness == 0) continue;
                    float R = Mathf.Max(1f, l.WorldRadius);
                    float dx = l.Location.X - c.X, dy = l.Location.Y - c.Y, dz = l.Location.Z - c.Z;
                    float key = sl.Visible[k] * l.Brightness * Mathf.Max(0.05f, 1f - Mathf.Max(0f, Mathf.Sqrt(dx * dx + dy * dy + dz * dz) - ext) / R);
                    if (!best.TryGetValue(li, out float old) || key > old) best[li] = key;
                }
            }
            var order = new List<KeyValuePair<int, float>>(best);
            order.Sort((x, y) => y.Value.CompareTo(x.Value));
            int n = Math.Min(MaxMoverLights, order.Count);
            var slotOf = new Dictionary<int, int>();
            var rnd = new LightFrameRandom { Flicker = 0.75f };
            for (int k = 0; k < n; k++)
            {
                int index = order[k].Key;
                var l = lit.Lights[index];
                slotOf[index] = k;
                float br = LightTypes.Brightness(l, time, rnd);
                int ai = lit.AnimatedIndexOfLight != null && index < lit.AnimatedIndexOfLight.Length ? lit.AnimatedIndexOfLight[index] : -1;
                if (ai >= 0 && ai < lit.Animated.Count) br = Math.Min(1f, br * lit.Animated[ai].ScriptScale);
                LightTypes.Color(l, br, lit.LevelBrightness, out float cr, out float cg, out float cb);
                float R = l.WorldRadius, inner = l.RadiusInner * R / 256f;
                _movPos[k] = new Vector4(l.Location.X, l.Location.Y, l.Location.Z, R);
                _movCol[k] = new Vector4(cr, cg, cb, l.bDarkLight ? 1f : 0f);
                _movPar[k] = new Vector4(0f, l.Effect == LightEffect.NonIncidence ? 1f : 0f, inner > 0 && inner < R ? R / (R - inner) : 1f, 1f);
            }
            for (int k = n; k < MaxMoverLights; k++) { _movPos[k] = Vector4.zero; _movCol[k] = Vector4.zero; _movPar[k] = Vector4.zero; }
            // Per-vertex weights: the vertex's surface's stored visibility of each slot's light (0 if not listed there).
            var mf = r.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh != null && stored.VertexSurf != null && stored.VertexSurf.Length == mesh.vertexCount)
            {
                var w0 = new List<Vector4>(mesh.vertexCount);
                var w1 = new List<Vector4>(mesh.vertexCount);
                var surfW = new float[stored.Surfaces.Length][];
                for (int s = 0; s < stored.Surfaces.Length; s++)
                {
                    var wt = surfW[s] = new float[MaxMoverLights];
                    var sl = stored.Surfaces[s];
                    if (sl == null) continue;
                    for (int k = 0; k < sl.LightRefs.Length; k++)
                        if (_lightByRef.TryGetValue(sl.LightRefs[k], out int li) && slotOf.TryGetValue(li, out int slot)) wt[slot] = Mathf.Max(wt[slot], sl.Visible[k]);
                }
                foreach (int s in stored.VertexSurf)
                {
                    var wt = s >= 0 && s < surfW.Length ? surfW[s] : null;
                    w0.Add(wt != null ? new Vector4(wt[0], wt[1], wt[2], wt[3]) : Vector4.zero);
                    w1.Add(wt != null ? new Vector4(wt[4], wt[5], wt[6], wt[7]) : Vector4.zero);
                }
                mesh.SetUVs(3, w0);
                mesh.SetUVs(4, w1);
            }
            int ar = 0, ag = 0, ab = 0;
            var zones = lit.Zones;
            if (zones != null && zones.Length > 0) zones[zone >= 0 && zone < zones.Length ? zone : 0].LightmapAmbient(out ar, out ag, out ab);
            _movBlock.SetVectorArray("_HPMovPos", _movPos);
            _movBlock.SetVectorArray("_HPMovCol", _movCol);
            _movBlock.SetVectorArray("_HPMovPar", _movPar);
            _movBlock.SetFloat("_HPMovCount", n);
            _movBlock.SetVector("_HPMovAmbient", new Vector4(ar, ag, ab, 1f));
            r.SetPropertyBlock(_movBlock);
            return true;
        }

        static Dictionary<int, int> _lightByRef;
        static LevelLighting _lightByRefOf;

        /// <summary>
        /// UE1 mesh lighting for a mesh the simulation spawned or a player pawn (the level's placed actors are lit by
        /// <see cref="Relight"/>): the same MeshLighting.Setup/Shade at <paramref name="position"/> (Unity space) with the
        /// actor's ScaleGlow/AmbientGlow. Before this they were drawn without the level's lights (owner/M4.5: Harry far
        /// too bright in Devil's Snare's dark pit). False when the level has no faithful lighting.
        /// </summary>
        public static bool ShadeActor(LevelInstance level, Renderer r, Vector3 position, float scaleGlow, byte ambientGlow, bool unlit, double time,
                                      bool specialLit = false, float specularGlow = 1f, byte specularWidth = 170)
        {
            if (level == null || r == null) return false;
            var d = level.GetComponent<Data>();
            if (d == null || d.Meshes == null) return false;
            ActorLighting al;
            lock (level.Source.Sync) al = d.Meshes.Setup(UnrealSpace.ToUnreal(position), scaleGlow, ambientGlow, unlit, specialLit, specularGlow, specularWidth, time);
            ShadeRenderer(d, r, al);
            return true;
        }

        /// <summary>
        /// Drops the lit mesh copy of a renderer that is going away (spawned visuals). PERF round 3: a renderer that is still
        /// alive gets its original mesh back first — before, a renderer that outlived the call kept the destroyed copy
        /// (sharedMesh == null: drawn as nothing, and the level relight threw in Instantiate every frame; PERF.md round 3).
        /// </summary>
        public static void ForgetRenderer(LevelInstance level, Renderer r)
        {
            var d = level != null ? level.GetComponent<Data>() : null;
            if (d == null) return;
            for (int i = d.MeshCopies.Count - 1; i >= 0; i--)
            {
                var (cr, original, copy) = d.MeshCopies[i];
                if (cr != r && cr != null) continue;
                if (cr is SkinnedMeshRenderer smr && smr != null && original != null && smr.sharedMesh == copy) smr.sharedMesh = original;
                else if (cr != null && original != null && cr.GetComponent<MeshFilter>() is MeshFilter mf && mf.sharedMesh == copy) mf.sharedMesh = original;
                UnityObjects.Destroy(copy);
                d.MeshCopies.RemoveAt(i);
            }
        }

        // PERF round 2 (docs/milestones/PERF.md): one scratch mesh for the skinned bake and reused vertex/normal/colour
        // buffers (before: a new Mesh plus three arrays per relight, ~5 relights a second per moving character), and the
        // renderer's matrix/rotation read once instead of a native TransformPoint/TransformDirection call per vertex.
        // Same lighting (to float rounding of the matrix product).
        static UnityEngine.Mesh _baked;
        static bool _nullMeshLogged;
        static readonly List<Vector3> _shadePos = new List<Vector3>(), _shadeNrm = new List<Vector3>();
        static readonly List<Color> _shadeCol = new List<Color>();

        static void ShadeRenderer(Data d, Renderer r, ActorLighting al)
        {
            UnityEngine.Mesh mesh, original = null;
            var smr = r as SkinnedMeshRenderer;
            var mf = smr == null ? r.GetComponent<MeshFilter>() : null;
            if (smr != null)
            {
                original = smr.sharedMesh;
                // Lead fix 2026-12-03: a skinned renderer without a (live) mesh has nothing to light. The spread relight
                // (PERF round 2) reached one every frame on UE1 levels and threw in Instantiate ~270 times a second.
                // Cause (PERF round 3): ActorPresenter.Release forgot a hidden level actor's renderer (the placed player
                // pawn after possession), destroying the lit copy it still drew; fixed there and in ForgetRenderer. Kept as a guard.
                if (original == null)
                {
                    if (!_nullMeshLogged) { _nullMeshLogged = true; Debug.LogWarning($"[FaithfulLighting] skinned renderer without a mesh skipped: {r.name} (parent {(r.transform.parent != null ? r.transform.parent.name : "-")}, actor {(r.GetComponentInParent<ActorView>(true) is ActorView av ? av.name : "-")})"); }
                    return;
                }
                if (_baked == null) _baked = new UnityEngine.Mesh { name = "FaithfulLighting bake" };
                smr.BakeMesh(_baked, true);
                _baked.GetVertices(_shadePos);
                _baked.GetNormals(_shadeNrm);
            }
            else if (mf != null)
            {
                // Mover brushes and vertex-animated LodMeshes already own their mesh instance: colour it in place.
                mesh = mf.sharedMesh;
                mesh.GetVertices(_shadePos);
                mesh.GetNormals(_shadeNrm);
                Shade(r.transform, _shadePos, _shadeNrm, al, _shadeCol);
                mesh.SetColors(_shadeCol);
                return;
            }
            else return;
            int idx = -1;
            for (int i = 0; i < d.MeshCopies.Count; i++) if (ReferenceEquals(d.MeshCopies[i].r, r)) { idx = i; break; }
            if (idx >= 0) mesh = d.MeshCopies[idx].copy;
            else
            {
                mesh = UnityEngine.Object.Instantiate(original);
                mesh.name = original.name + " (lit)";
                d.MeshCopies.Add((r, original, mesh));
                if (smr != null) smr.sharedMesh = mesh;
                else mf.sharedMesh = mesh;
            }
            Shade(r.transform, _shadePos, _shadeNrm, al, _shadeCol);
            mesh.SetColors(_shadeCol);
        }

        static void Shade(Transform tr, List<Vector3> pos, List<Vector3> nrm, ActorLighting al, List<Color> col)
        {
            col.Clear();
            var m = tr.localToWorldMatrix;
            var q = tr.rotation;
            int nn = nrm != null ? nrm.Count : 0;
            for (int i = 0; i < pos.Count; i++)
            {
                var wp = m.MultiplyPoint3x4(pos[i]);
                var wn = (i < nn ? q * nrm[i] : Vector3.up).normalized;
                var up = UnrealSpace.ToUnreal(wp);
                var un = new Vec3(wn.z, wn.x, wn.y);
                // Not the original: eye vector along the normal (no camera dependence of the specular term).
                MeshLighting.Shade(al, up, un, new Vec3(-un.X, -un.Y, -un.Z), out float cr, out float cg, out float cb);
                col.Add(new Color(cr, cg, cb, 0.5f));
            }
        }
    }
}
