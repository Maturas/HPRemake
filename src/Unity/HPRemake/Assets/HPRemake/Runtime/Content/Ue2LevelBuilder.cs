using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Levels.Lighting;
using Unreal.Formats.Script;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace HPRemake.Content
{
    /// <summary>Unity objects a UE2 level created for itself (materials, lightmap pages, per-actor meshes); freed with the level.</summary>
    public sealed class Ue2LevelResources : MonoBehaviour
    {
        public readonly List<UnityEngine.Object> Owned = new List<UnityEngine.Object>();
        public int Sections, StaticMeshActors, StaticMeshes, LightMapPages, Lights, MissingTextures, Terrains;
        internal Action<IReadOnlyDictionary<string, int>> SelectMaterialSwitches;
        IReadOnlyDictionary<string, int> _materialStates;
        int _materialRevision;

        public void PresentMaterialSwitches(IReadOnlyDictionary<string, int> states, int revision)
        {
            if (SelectMaterialSwitches == null || ReferenceEquals(_materialStates, states) && _materialRevision == revision) return;
            _materialStates = states;
            _materialRevision = revision;
            SelectMaterialSwitches(states);
        }

        public void Release()
        {
            SelectMaterialSwitches = null;
            _materialStates = null;
            foreach (var o in Owned) UnityObjects.Destroy(o);
            Owned.Clear();
        }
        void OnDestroy() => Release();
    }

    /// <summary>
    /// H3.3: builds an HP3 (KW-UE2, package v126–v129) level for presentation — docs/milestones/H3.3.md:
    /// • BSP: the level Model's render sections (FBspSection: vertices with texture and lightmap UVs), one Unity mesh per
    ///   section, polygons from the nodes (iSection, iFirstVertex, NumVertices) as fans, front faces checked against the
    ///   surface plane. Lightmaps: the pages are rebuilt from the per-light visibility bits with the UE2 light equations
    ///   (Unreal.Formats Ue2Lighting).
    /// • Static meshes: every placed actor with DrawType DT_StaticMesh (8) and a StaticMesh, drawn with its
    ///   StaticMeshInstance vertex colours (the baked UE2 static-mesh lighting), materials from the mesh's Materials or
    ///   the actor's Skins. Each gets an <see cref="ActorView"/> named after the actor so the simulation can move it.
    /// • Materials: Ue2Materials reduces the UE2 material graph to a texture + blend (**Not the original (approximation)**).
    /// • Terrain: TerrainInfo actors (BuildTerrains, Unreal.Formats Ue2TerrainGeometry).
    /// Not built yet (labelled in H3.3.md): terrain decorations, emitters/particles, sprites, the sky zone behind PF_FakeBackdrop
    /// surfaces (skipped: the camera's clear colour shows), fluid surfaces, projectors, anti-portals, distance fog.
    /// Characters (skeletal meshes) are drawn by the ActorPresenter from the simulation (MeshFactory reads UE2 meshes).
    /// </summary>
    public static class Ue2LevelBuilder
    {
        const byte DT_Mesh = 2, DT_StaticMesh = 8;
        const uint PF_Invisible = 0x1, PF_Portal = 0x04000000, PF_FakeBackdrop = 0x80, PF_Unlit = 0x400000, PF_TwoSided = 0x100;
        static Shader _shader;

        static Shader Shader => _shader != null ? _shader : (_shader = Shader.Find("HPRemake/UE2Surface") ?? Resources.Load<Shader>("HPRemake/UE2Surface"));

        sealed class SmPart
        {
            public PlacedActor Actor;
            public ActorProps Props;
            public string MeshKey;
            public StaticMesh Mesh;
            public string[] Materials;
            public uint[] Colors;
            /// <summary>H3.11: the zone the actor stands in (distance fog).</summary>
            public int Zone = -1;
        }

        sealed class ParsedSky { public string Name; public ActorProps Props; }

        sealed class Parsed
        {
            public LevelMap Map;
            public Ue2ActorLighting ActorLighting;
            public Model Model;
            public Dictionary<int, ActorProps> ByRef = new Dictionary<int, ActorProps>();
            public byte[][] Pages;
            public int[] PageSizes;
            public Ue2MaterialInfo[] SectionMaterials;
            public List<SmPart> StaticMeshes = new List<SmPart>();
            public List<Ue2TerrainGeometry> Terrains = new List<Ue2TerrainGeometry>();
            public Dictionary<string, Ue2MaterialInfo> MaterialInfos = new Dictionary<string, Ue2MaterialInfo>(StringComparer.OrdinalIgnoreCase);
            public ActorProps Start;
            /// <summary>The SkyZoneInfo the zones link to (ZoneInfo.LinkToSkybox: the last one, a bHighDetail one preferred).</summary>
            public ParsedSky Sky;
            public int Lights;
            public List<string> Problems = new List<string>();
            /// <summary>H3.11: per BSP zone, its UE2 distance fog (null = none).</summary>
            public ZoneFog[] ZoneFogs = new ZoneFog[0];
        }

        /// <summary>
        /// H3.11 (H3.7 open item): a UE2 ZoneInfo's distance fog — bDistanceFog, DistanceFogColor, DistanceFogStart/End (UU).
        /// The zone's surfaces, static meshes and terrain fade linearly to the colour between Start and End of view depth.
        /// **Uncertain (labelled):** UE2's per-zone fog state was not traced in Engine.dll; taken as: geometry of a fogged
        /// zone is fogged with that zone's settings whatever zone the viewer is in (portal rendering), view depth, linear.
        /// </summary>
        public sealed class ZoneFog { public Color Color; public float Start, End; }

        static ZoneFog ZoneFogOf(ActorProps zone)
        {
            if (zone == null || zone.Bool("bDistanceFog") != true) return null;
            float start = zone.Float("DistanceFogStart", 3000f), end = zone.Float("DistanceFogEnd", 8000f);
            if (!(end > start)) return null;
            Color c = Color.black;
            if (zone.Get("DistanceFogColor") is Unreal.Formats.Script.StructValue sv)
            {
                static float C(Unreal.Formats.Script.PropertyValue v) => v is Unreal.Formats.Script.ByteValue b ? b.Value / 255f : v is Unreal.Formats.Script.IntValue i ? i.Value / 255f : 0f;
                c = new Color(C(sv.Get("R")), C(sv.Get("G")), C(sv.Get("B")), 1f);
            }
            return new ZoneFog { Color = c, Start = start, End = end };
        }

        static readonly int ZoneFogId = Shader.PropertyToID("_ZoneFog"), ZoneFogColorId = Shader.PropertyToID("_ZoneFogColor");

        /// <summary>Applies a zone's distance fog to a renderer (per-renderer material properties).</summary>
        static void ApplyFog(Renderer r, ZoneFog fog)
        {
            if (r == null || fog == null) return;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetVector(ZoneFogId, new Vector4(fog.Start * UnrealSpace.UnitScale, fog.End * UnrealSpace.UnitScale, 1f, 0f));
            mpb.SetVector(ZoneFogColorId, new Vector4(fog.Color.r, fog.Color.g, fog.Color.b, 1f));   // raw sRGB (no linear conversion)
            r.SetPropertyBlock(mpb);
        }

        static ZoneFog FogOfZone(Parsed p, int zone) => zone >= 0 && zone < p.ZoneFogs.Length ? p.ZoneFogs[zone] : null;

        public static LevelInstance Build(GameContentSource src, string mapName)
        {
            var total = Stopwatch.StartNew();
            var stats = new LevelStats { Map = mapName };
            var sw = Stopwatch.StartNew();
            var parsed = Task.Run(() => Parse(src, mapName)).Result;
            stats.ParseMs = sw.Elapsed.TotalMilliseconds;

            // Decode every texture the level draws, in parallel.
            sw.Restart();
            var texPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mi in parsed.MaterialInfos.Values) if (mi?.Texture != null) texPaths.Add(mi.Texture);
            var texTasks = texPaths.Select(p => src.Textures.DecodeAsync(p)).ToArray();
            try { Task.WaitAll(texTasks); } catch (AggregateException) { /* reported per texture */ }
            stats.DecodeMs = sw.Elapsed.TotalMilliseconds;

            sw.Restart();
            var root = new GameObject("Level " + mapName);
            var level = root.AddComponent<LevelInstance>();
            var res = root.AddComponent<Ue2LevelResources>();
            level.Ue2Resources = res;
            level.MapName = mapName;
            level.Map = parsed.Map;
            level.Model = parsed.Model;
            level.Ue2ActorLights = parsed.ActorLighting;
            level.Source = src;
            level.Stats = stats;
            level.BspRoot = new GameObject("BSP").transform;
            level.BspRoot.SetParent(root.transform, false);
            level.ActorRoot = new GameObject("Actors").transform;
            level.ActorRoot.SetParent(root.transform, false);
            level.GizmoRoot = new GameObject("Gizmos").transform;
            level.GizmoRoot.SetParent(root.transform, false);
            level.GizmosVisible = false;

            var pages = new Texture2D[parsed.Pages.Length];
            for (int i = 0; i < pages.Length; i++)
            {
                int s = parsed.PageSizes[i];
                var t = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { name = $"{mapName} lightmap {i}", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                t.SetPixelData(parsed.Pages[i], 0);
                t.Apply(false, true);
                pages[i] = t;
                res.Owned.Add(t);
            }
            res.LightMapPages = pages.Length;
            res.Lights = parsed.Lights;

            var mats = new Dictionary<(string Switch, string Texture, Ue2Blend Blend, bool TwoSided, byte AlphaRef,
                float PanU, float PanV, int Mode, Texture2D Lightmap, uint Flags), Material>();
            var switchMaterials = new List<(Ue2MaterialInfo Initial, Material Unity, uint Flags)>();
            var problems = parsed.Problems;
            bool ApplyMaterial(Material material, Ue2MaterialInfo info, uint flags, bool initial)
            {
                TextureAsset tex = null;
                if (info?.Texture != null)
                {
                    try { tex = src.Textures.Get(info.Texture, info.Blend == Ue2Blend.Masked ? true : (bool?)null); }
                    catch (Exception ex) { problems.Add($"texture {info.Texture}: {ex.Message}"); }
                }
                if (tex == null && !initial) return false;
                material.SetTexture("_MainTex", tex != null ? tex.Texture : src.Textures.Missing);
                ApplyBlend(material, info?.Blend ?? Ue2Blend.Opaque, (info?.TwoSided ?? false) || (flags & PF_TwoSided) != 0, info?.AlphaRef ?? 128);
                material.SetVector("_Pan", new Vector4(info?.PanU ?? 0f, info?.PanV ?? 0f, 0, 0));
                return tex != null;
            }

            Material MaterialFor(Ue2MaterialInfo mi, int mode, Texture2D lightmap, uint extraFlags)
            {
                string switchRoot = mi?.SwitchCount > 1 ? mi.Material : null;
                var key = (switchRoot, mi?.Texture, mi?.Blend ?? Ue2Blend.Opaque, mi?.TwoSided ?? false, mi?.AlphaRef ?? (byte)128,
                    mi?.PanU ?? 0f, mi?.PanV ?? 0f, mode, lightmap, extraFlags);
                if (mats.TryGetValue(key, out var m)) return m;
                m = new Material(Shader) { name = mi?.Material ?? "<none>" };
                if (!ApplyMaterial(m, mi, extraFlags, initial: true)) res.MissingTextures++;
                if (lightmap != null) m.SetTexture("_LightMap", lightmap);
                m.SetFloat("_LightMode", mode);
                m.SetFloat("_LightScale", 2f);
                if (switchRoot != null) switchMaterials.Add((mi, m, extraFlags));
                mats[key] = m;
                res.Owned.Add(m);
                return m;
            }

            BuildBsp(level, parsed, pages, MaterialFor, res, stats);
            BuildStaticMeshes(level, parsed, MaterialFor, res, stats);
            BuildTerrains(level, parsed, MaterialFor, src, res);
            if (switchMaterials.Count > 0)
                res.SelectMaterialSwitches = states =>
                {
                    var resolved = new Dictionary<string, Ue2MaterialInfo>(StringComparer.OrdinalIgnoreCase);
                    foreach (var binding in switchMaterials)
                    {
                        var info = binding.Initial;
                        if (states.ContainsKey(info.SwitchPath))
                        {
                            if (!resolved.TryGetValue(info.Material, out var selected))
                            {
                                try { lock (src.Sync) selected = Ue2Materials.Resolve(src.Game.Packages, info.Material, states); }
                                catch (UFormatException ex) { problems.Add($"material {info.Material}: {ex.Message}"); }
                                resolved[info.Material] = selected;
                            }
                            info = selected;
                        }
                        ApplyMaterial(binding.Unity, info, binding.Flags, initial: false);
                    }
                };
            if (parsed.Sky != null)
            {
                // H3.3: the sky zone is drawn behind PF_FakeBackdrop surfaces by SkyZoneRig (the UE1 path: a camera at the
                // SkyZoneInfo with the view's rotation; backdrop surfaces show its picture). UE2 renders the sky zone the
                // same way (its SkyZone view from the SkyZoneInfo location, rotated with the viewer).
                var sgo = new GameObject(parsed.Sky.Name);
                sgo.transform.SetParent(level.ActorRoot, false);
                sgo.transform.localPosition = UnrealSpace.ToUnity(parsed.Sky.Props.Location);
                var sv = sgo.AddComponent<ActorView>();
                sv.ActorName = parsed.Sky.Name;
                sv.ClassName = "SkyZoneInfo";
                sv.Props = parsed.Sky.Props;
                level.Actors.Add(sv);
                level.SkyZone = sv;
                stats.SkyZone = parsed.Sky.Name;
            }

            var pb = parsed.Model.PointBounds();
            var b = new Bounds(UnrealSpace.ToUnity(pb.Min), Vector3.zero);
            b.Encapsulate(UnrealSpace.ToUnity(pb.Max));
            level.Bounds = b;
            if (parsed.Start != null)
            {
                var l = parsed.Start.Location;
                level.StartPosition = UnrealSpace.ToUnity(l);
                level.StartRotation = new Rotator(0, parsed.Start.Rotation.Yaw, 0);
                level.StartActor = parsed.Start.Name;
            }
            stats.BuildMs = sw.Elapsed.TotalMilliseconds;
            stats.LoadMs = total.Elapsed.TotalMilliseconds;
            stats.Textures = src.Textures.UploadedCount;
            stats.Materials = mats.Count;
            foreach (var p in parsed.Problems) stats.Problems.Add(p);
            stats.Errors = stats.Problems.Count;
            Debug.Log($"[HP3] {mapName}: {res.Sections} BSP sections, {res.StaticMeshActors} static-mesh actors ({res.StaticMeshes} meshes), " +
                      $"{res.LightMapPages} lightmap pages from {res.Lights} lights, {res.Terrains} terrains,{mats.Count} materials, {res.MissingTextures} without texture; " +
                      $"parse {stats.ParseMs:0} ms, decode {stats.DecodeMs:0} ms, build {stats.BuildMs:0} ms; {stats.Problems.Count} problems");
            return level;
        }

        /// <summary>UE2 blend → device state (UE1Surface conventions: additive = ONE/INVSRCCOLOR, modulate = DST/SRC colour ×2).</summary>
        static void ApplyBlend(Material m, Ue2Blend blend, bool twoSided, byte alphaRef)
        {
            BlendMode src = BlendMode.One, dst = BlendMode.Zero;
            bool zwrite = true, clip = false;
            switch (blend)
            {
                case Ue2Blend.Masked: clip = true; break;
                case Ue2Blend.AlphaBlend: src = BlendMode.SrcAlpha; dst = BlendMode.OneMinusSrcAlpha; zwrite = false; break;
                case Ue2Blend.Translucent: src = BlendMode.One; dst = BlendMode.OneMinusSrcColor; zwrite = false; break;
                case Ue2Blend.Modulate: src = BlendMode.DstColor; dst = BlendMode.SrcColor; zwrite = false; break;
                case Ue2Blend.Invisible: src = BlendMode.Zero; dst = BlendMode.One; zwrite = false; break;
            }
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_ZWrite", zwrite ? 1 : 0);
            m.SetFloat("_AlphaClip", clip ? 1 : 0);
            m.SetFloat("_Cutoff", Mathf.Clamp(alphaRef / 255f, 0.05f, 0.95f));
            m.SetFloat("_Cull", (float)(twoSided ? CullMode.Off : CullMode.Back));
            if (blend == Ue2Blend.Modulate || blend == Ue2Blend.Translucent) m.SetFloat("_LightMode", 2);
            m.renderQueue = zwrite ? (clip ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry) : (int)RenderQueue.Transparent;
            m.SetOverrideTag("RenderType", zwrite ? (clip ? "TransparentCutout" : "Opaque") : "Transparent");
            m.SetShaderPassEnabled("DepthOnly", zwrite);
        }

        // ================================================================================================ spawned static meshes

        static readonly Dictionary<string, (UnityEngine.Mesh mesh, string[] mats)> _spawnedMeshes = new Dictionary<string, (UnityEngine.Mesh, string[])>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Material> _spawnedMats = new Dictionary<string, Material>();

        /// <summary>
        /// FB1126 T16/T25 (hp3next): a static mesh for an actor the simulation spawned with DrawType DT_StaticMesh (the beans
        /// a chest spills, the wizard card a spawn point makes) - the same mesh conversion and material rules as the
        /// level's static-mesh actors, lit as unlit vertex-colour-free meshes (mode 2: no per-vertex instance lighting for
        /// spawned actors; **not the original (labelled):** UE2 lights dynamic static meshes per vertex at run time).
        /// <paramref name="skins"/> override the mesh's materials per section (Actor.Skins). Null when the mesh is unknown.
        /// </summary>
        public static GameObject BuildSpawnedStaticMesh(GameContentSource src, Transform parent, string meshPath, string[] skins, float drawScale, Vector3 drawScale3D)
        {
            if (src == null || string.IsNullOrEmpty(meshPath)) return null;
            (UnityEngine.Mesh mesh, string[] mats) entry;
            lock (_spawnedMeshes)
            {
                if (!_spawnedMeshes.TryGetValue(meshPath, out entry) || entry.mesh == null)
                {
                    entry = (null, null);
                    lock (src.Sync)
                    {
                        var set = src.Game.Packages;
                        if (set.Resolve(meshPath, "StaticMesh", out var mp, out var me) && me.ClassName == "StaticMesh")
                        {
                            StaticMesh sm = null;
                            try { sm = StaticMesh.Read(mp, me); } catch (Exception ex) { Debug.LogWarning($"[HP3] spawned static mesh {meshPath}: {ex.Message}"); }
                            var b = sm != null ? BaseOf(sm) : null;
                            if (b != null) entry = (MeshOf(meshPath + " (spawned)", b, null), StaticMeshMaterials(src, mp, me));
                        }
                    }
                    _spawnedMeshes[meshPath] = entry;
                }
            }
            if (entry.mesh == null) return null;
            var paths = (string[])entry.mats.Clone();
            if (skins != null)
                for (int i = 0; i < skins.Length && i < paths.Length; i++) if (!string.IsNullOrEmpty(skins[i])) paths[i] = skins[i];
            var materials = new Material[entry.mesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
            {
                string mp = i < paths.Length ? paths[i] : null;
                string key = mp ?? "<none>";
                if (!_spawnedMats.TryGetValue(key, out var m) || m == null)
                {
                    Ue2MaterialInfo mi = null;
                    if (mp != null) { try { lock (src.Sync) mi = Ue2Materials.Resolve(src.Game.Packages, mp); } catch (Exception) { mi = null; } }
                    m = new Material(Shader) { name = "spawned " + key };
                    TextureAsset tex = null;
                    if (mi?.Texture != null) { try { tex = src.Textures.Get(mi.Texture, mi.Blend == Ue2Blend.Masked ? true : (bool?)null); } catch (Exception) { tex = null; } }
                    m.SetTexture("_MainTex", tex != null ? tex.Texture : src.Textures.Missing);
                    m.SetFloat("_LightMode", 2);
                    m.SetFloat("_LightScale", 2f);
                    ApplyBlend(m, mi?.Blend ?? Ue2Blend.Opaque, mi?.TwoSided ?? false, mi?.AlphaRef ?? 128);
                    _spawnedMats[key] = m;
                }
                materials[i] = m;
            }
            var sgo = new GameObject("Mesh");
            sgo.transform.SetParent(parent, false);
            sgo.transform.localScale = new Vector3(drawScale3D.y, drawScale3D.z, drawScale3D.x) * (drawScale * UnrealSpace.UnitScale);
            sgo.AddComponent<MeshFilter>().sharedMesh = entry.mesh;
            var mr = sgo.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.sharedMaterials = materials;
            return sgo;
        }

        // ================================================================================================ parse (worker)

        static Parsed Parse(GameContentSource src, string mapName)
        {
            var res = new Parsed();
            var set = src.Game.Packages;
            var pkg = src.GetPackage(mapName) ?? throw new UFormatException($"map {mapName} not found");
            lock (src.Sync)
            {
                res.Map = LevelMap.Load(pkg);
                res.Model = res.Map.MainModel;
            }
            src.WithClasses(reg =>
            {
                foreach (var a in res.Map.Actors)
                {
                    var cls = reg.ClassOf(pkg, a.Export);
                    TypedProperties placed = null;
                    try { if (a.Properties != null) placed = reg.Decode(pkg, a.Properties, cls); }
                    catch (Exception ex) { res.Problems.Add($"{a.Name}: {ex.Message}"); }
                    res.ByRef[a.Export.Ref] = new ActorProps(a, cls, placed, cls != null ? reg.GetDefaults(cls) : null);
                }
                return 0;
            });

            // Lights and zone ambient → lightmap pages.
            var zoneActor = new ActorProps[res.Model.Zones.Length];
            for (int z = 0; z < zoneActor.Length; z++)
                res.ByRef.TryGetValue(res.Model.Zones[z].ZoneActor, out zoneActor[z]);
            res.ZoneFogs = new ZoneFog[zoneActor.Length];
            for (int z = 0; z < zoneActor.Length; z++) res.ZoneFogs[z] = ZoneFogOf(zoneActor[z]);
            res.Pages = Ue2Lighting.BuildPages(res.Model, r => LightOf(res, r), z => AmbientOf(z >= 0 && z < zoneActor.Length ? zoneActor[z] : null), out res.PageSizes);
            // H3.4: the same lights and zone ambient light the meshes (characters) per vertex (Ue2ActorLighting).
            int lightCount = res.Lights;
            res.ActorLighting = new Ue2ActorLighting(res.Model, r => { var l = LightOf(res, r); res.Lights = lightCount; return l; }, z => AmbientOf(z >= 0 && z < zoneActor.Length ? zoneActor[z] : null));

            lock (src.Sync)
            {
                res.SectionMaterials = new Ue2MaterialInfo[res.Model.Sections.Length];
                for (int i = 0; i < res.SectionMaterials.Length; i++)
                {
                    int mref = res.Model.Sections[i].Material;
                    if (mref == 0) continue;
                    var info = MaterialInfo(res, set, LevelMap.RefPathOf(pkg, mref), () => Ue2Materials.Resolve(set, pkg, mref));
                    res.SectionMaterials[i] = info;
                }

                // Static-mesh actors.
                var meshes = new Dictionary<string, StaticMesh>(StringComparer.OrdinalIgnoreCase);
                var meshMats = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in res.Map.Actors)
                {
                    if (a.Properties == null || !res.ByRef.TryGetValue(a.Export.Ref, out var p)) continue;
                    if (res.Start == null && (p.IsA("PlayerStart"))) res.Start = p;
                    // H3.3 sky: Engine.ZoneInfo.LinkToSkybox (UE2 as UE1): the last SkyZoneInfo, a bHighDetail one preferred.
                    if (p.IsA("SkyZoneInfo") && (res.Sky == null || res.Sky.Props.Bool("bHighDetail") != true || p.Bool("bHighDetail") == true))
                        res.Sky = new ParsedSky { Name = a.Name, Props = p };
                    if (p.DrawType != DT_StaticMesh || p.Hidden) continue;
                    int mref = a.Properties.GetObject("StaticMesh");
                    Package mp; ExportEntry me;
                    if (mref != 0) { if (!set.Resolve(pkg, mref, out mp, out me)) continue; }
                    else
                    {
                        // H3.5: the class default's StaticMesh (HGame.SmartDesk: the DADA students' desks, StudentDesk_SM).
                        string dpath = p.Object("StaticMesh");
                        if (string.IsNullOrEmpty(dpath) || !set.Resolve(dpath, "StaticMesh", out mp, out me)) continue;
                    }
                    if (me.ClassName != "StaticMesh") continue;
                    string key = mp.Name + "." + me.Path;
                    if (!meshes.TryGetValue(key, out var sm))
                    {
                        try { sm = StaticMesh.Read(mp, me); }
                        catch (Exception ex) { res.Problems.Add($"static mesh {key}: {ex.Message}"); sm = null; }
                        meshes[key] = sm;
                        meshMats[key] = sm != null ? StaticMeshMaterials(src, mp, me) : null;
                    }
                    if (sm == null) continue;
                    var part = new SmPart { Actor = a, Props = p, MeshKey = key, Mesh = sm, Materials = (string[])meshMats[key].Clone() };
                    part.Zone = MeshLighting.PointRegion(res.Model, p.Location).Item2;
                    // Actor.Skins override the mesh's materials per section.
                    if (p.Get("Skins") is ArrayValue skins)
                        for (int i = 0; i < skins.Items.Count && i < part.Materials.Length; i++)
                            if (skins.Items[i] is ObjectValue ov && !ov.IsNone) part.Materials[i] = ov.Path;
                    int ir = a.Properties.GetObject("StaticMeshInstance");
                    if (ir > 0)
                    {
                        try
                        {
                            var inst = StaticMeshInstance.Read(pkg, pkg.Export(ir));
                            if (inst.Colors.Length == sm.Positions.Length) part.Colors = inst.Colors;
                        }
                        catch (Exception ex) { res.Problems.Add($"{a.Name} instance: {ex.Message}"); }
                    }
                    // H3.5: Actor.bUnlit static meshes are drawn with the material as is (e.g. GroundsDADA's sky FogRing).
                    if (p.Bool("bUnlit") == true) part.Colors = null;
                    else if (part.Colors != null)
                    {
                        // H3.5 (GroundsDADA's black sky): the StaticMeshInstance colours hold the baked static lights only; the
                        // zone ambient (ZoneInfo AmbientBrightness/Hue/Saturation) is added at draw time. The sky zone's domes
                        // have no light of their own and AmbientBrightness 255, so without it they drew black.
                        // **Uncertain (labelled):** UE2's static-mesh render path was not traced; the ambient is added to the
                        // instance colours in the lightmap convention (colour byte = irradiance/2), as the BSP lightmaps do.
                        var (_, zone) = MeshLighting.PointRegion(res.Model, p.Location);
                        var (ar, ag, ab) = AmbientOf(zone >= 0 && zone < zoneActor.Length ? zoneActor[zone] : null);
                        if (ar > 0f || ag > 0f || ab > 0f)
                        {
                            var lit = new uint[part.Colors.Length];
                            int dr = (int)(ar * 127.5f), dg = (int)(ag * 127.5f), db = (int)(ab * 127.5f);
                            for (int i = 0; i < lit.Length; i++)
                            {
                                uint v = part.Colors[i];
                                uint r = (uint)Math.Min(255, (int)((v >> 16) & 0xff) + dr);
                                uint g = (uint)Math.Min(255, (int)((v >> 8) & 0xff) + dg);
                                uint bl = (uint)Math.Min(255, (int)(v & 0xff) + db);
                                lit[i] = (v & 0xff000000u) | (r << 16) | (g << 8) | bl;
                            }
                            part.Colors = lit;
                        }
                    }
                    foreach (var m in part.Materials)
                        if (m != null) MaterialInfo(res, set, m, () => Ue2Materials.Resolve(set, m));
                    res.StaticMeshes.Add(part);
                }
            }
            // H3.3: terrain (TerrainInfo actors, e.g. the intro cliff of HP3_Adv1Express).
            lock (src.Sync)
            {
                foreach (var a in res.Map.Actors)
                {
                    // TerrainInfo is an Info (bHidden): terrain is drawn through the zone's terrain list, not as an actor.
                    if (a.Export.ClassName != "TerrainInfo") continue;
                    try
                    {
                        var tg = Ue2TerrainGeometry.Build(set, pkg, a.Export);
                        foreach (var l in tg.Layers) { var lm = l.Material; MaterialInfo(res, set, lm, () => Ue2Materials.Resolve(set, lm)); }
                        res.Problems.AddRange(tg.Problems);
                        res.Terrains.Add(tg);
                    }
                    catch (Exception ex) { res.Problems.Add($"terrain {a.Name}: {ex.Message}"); }
                }
            }
            if (res.Start == null)
                foreach (var p in res.ByRef.Values) if (p.Bool("bIsMainPlayer")) { res.Start = p; break; }
            return res;
        }

        static Ue2MaterialInfo MaterialInfo(Parsed res, PackageSet set, string path, Func<Ue2MaterialInfo> resolve)
        {
            if (path == null) return null;
            if (res.MaterialInfos.TryGetValue(path, out var info)) return info;
            try { info = resolve(); }
            catch (Exception ex) { res.Problems.Add($"material {path}: {ex.Message}"); info = null; }
            res.MaterialInfos[path] = info;
            return info;
        }

        /// <summary>StaticMesh.Materials (array of StaticMeshMaterial {Material, EnableCollision}) as material paths per section.</summary>
        static string[] StaticMeshMaterials(GameContentSource src, Package mp, ExportEntry me)
        {
            // UStaticMesh is native (no script declaration of Materials): the array is read raw — a compact count, then
            // per element the struct's tagged properties up to None (UE2 struct-in-array serialisation).
            var list = new List<string>();
            try
            {
                var props = ObjectReader.ReadObject(mp, me, out _);
                var t = props.Find("Materials");
                if (t != null)
                {
                    var r = props.ValueReader(t);
                    int n = r.Index();
                    for (int i = 0; i < n && r.Remaining > 0; i++)
                    {
                        var el = ObjectReader.ReadProperties(mp, r);
                        int m = el.GetObject("Material");
                        list.Add(m == 0 ? LevelBuilder.DefaultMeshTexture : LevelMap.RefPathOf(mp, m));
                    }
                }
            }
            catch (Exception) { /* no materials: drawn with the missing texture */ }
            return list.ToArray();
        }

        static Ue2Light? LightOf(Parsed res, int objRef)
        {
            if (!res.ByRef.TryGetValue(objRef, out var p)) return null;
            if (p.Byte("LightType") == 0) return null;
            res.Lights++;
            var l = new Ue2Light
            {
                Location = p.Location,
                LightType = p.Byte("LightType"),
                Effect = p.Byte("LightEffect"),
                // UE2: LightBrightness and LightRadius are floats (UE1: bytes).
                Brightness = (byte)Mathf.Clamp(p.Float("LightBrightness", 64f), 0f, 255f),
                Hue = p.Byte("LightHue"),
                Saturation = p.Byte("LightSaturation"),
                Cone = p.Byte("LightCone"),
                Radius = 25f * (p.Float("LightRadius", 64f) + 1f),
            };
            var rot = p.Rotation;
            double pitch = rot.Pitch * Math.PI / 32768.0, yaw = rot.Yaw * Math.PI / 32768.0;
            l.Direction = new Vec3((float)(Math.Cos(pitch) * Math.Cos(yaw)), (float)(Math.Cos(pitch) * Math.Sin(yaw)), (float)Math.Sin(pitch));
            Ue2Lighting.ColorOf(ref l);
            return l;
        }

        static (float R, float G, float B) AmbientOf(ActorProps zone)
        {
            if (zone == null) return (0f, 0f, 0f);
            LightTables.HSV(zone.Byte("AmbientHue"), zone.Byte("AmbientSaturation"), zone.Byte("AmbientBrightness"), out var r, out var g, out var b);
            return (r, g, b);
        }

        // ================================================================================================ BSP

        static void BuildBsp(LevelInstance level, Parsed parsed, Texture2D[] pages, Func<Ue2MaterialInfo, int, Texture2D, uint, Material> materialFor,
                             Ue2LevelResources res, LevelStats stats)
        {
            var m = parsed.Model;
            var nodesBySection = new List<int>[m.Sections.Length];
            for (int i = 0; i < m.Nodes.Length; i++)
            {
                var n = m.Nodes[i];
                if (n.iSection < 0 || n.iSection >= m.Sections.Length || n.NumVertices < 3) continue;
                (nodesBySection[n.iSection] ??= new List<int>()).Add(i);
            }
            for (int s = 0; s < m.Sections.Length; s++)
            {
                var sec = m.Sections[s];
                var nodes = nodesBySection[s];
                if (nodes == null) continue;
                if ((sec.PolyFlags & PF_Invisible) != 0) continue;
                // H3.4: PF_FakeBackdrop is a surface flag (FBspSurf.PolyFlags); a render section can mix sky surfaces with
                // ordinary ones (HP3_GroundsDADA: 14 sky surfs inside wall sections, drawn as brick before). The section's
                // nodes are split by their surface's backdrop flag; sky nodes draw the sky zone (UE1Backdrop).
                var skyNodes = new List<int>();
                // H3.7 T3 (owner feedback FB1119 T3 / H3.3 N2, "train windows show a noise texture"): PF_Invisible and
                // PF_Portal are surface flags too. The Express's 42 window zone portals (flags 0x4000109: Portal |
                // TwoSided | NotSolid | Invisible, textured FloorTrainCarpet1) sit in visible sections and were drawn
                // as a blue carpet over every window; the engine never draws them.
                nodes = nodes.FindAll(ni =>
                {
                    int si = m.Nodes[ni].iSurf;
                    return si < 0 || si >= m.Surfs.Length || (m.Surfs[si].PolyFlags & (PF_Invisible | PF_Portal)) == 0;
                });
                if (nodes.Count == 0) continue;
                nodes = nodes.FindAll(ni =>
                {
                    int si = m.Nodes[ni].iSurf;
                    bool sky = si >= 0 && si < m.Surfs.Length && (m.Surfs[si].PolyFlags & PF_FakeBackdrop) != 0;
                    if (sky && (sec.PolyFlags & PF_FakeBackdrop) == 0) skyNodes.Add(ni);
                    return !sky || (sec.PolyFlags & PF_FakeBackdrop) != 0;
                });
                if (skyNodes.Count > 0) BuildBspPart(level, m, sec, s, skyNodes, true, null, null, materialFor, res, stats);
                bool backdrop = (sec.PolyFlags & PF_FakeBackdrop) != 0;
                var mi = parsed.SectionMaterials[s];
                if (mi != null && mi.Blend == Ue2Blend.Invisible) continue;
                bool unlit = (sec.PolyFlags & PF_Unlit) != 0;
                var page = sec.iLightMapTexture >= 0 && sec.iLightMapTexture < pages.Length ? pages[sec.iLightMapTexture] : null;
                // H3.11: nodes facing into a fogged zone (FBspNode.iZone[1]) are drawn as their own batch with that zone's fog.
                var fogged = new Dictionary<ZoneFog, List<int>>();
                if (!backdrop)
                    nodes = nodes.FindAll(ni =>
                    {
                        var fz = FogOfZone(parsed, m.Nodes[ni].iZone1);
                        if (fz == null) return true;
                        if (!fogged.TryGetValue(fz, out var l)) fogged[fz] = l = new List<int>();
                        l.Add(ni);
                        return false;
                    });
                if (nodes.Count > 0) BuildBspPart(level, m, sec, s, nodes, backdrop, mi, unlit || page == null ? null : page, materialFor, res, stats, unlit);
                foreach (var kv in fogged)
                    BuildBspPart(level, m, sec, s, kv.Value, backdrop, mi, unlit || page == null ? null : page, materialFor, res, stats, unlit, kv.Key);
            }
        }

        /// <summary>One BSP draw batch: the polygons (fans) of <paramref name="nodes"/> of render section <paramref name="s"/>,
        /// as a sky backdrop (UE1Backdrop) or with the section's material and lightmap page.</summary>
        static void BuildBspPart(LevelInstance level, Model m, BspSection sec, int s, List<int> nodes, bool backdrop, Ue2MaterialInfo mi, Texture2D page,
                                 Func<Ue2MaterialInfo, int, Texture2D, uint, Material> materialFor, Ue2LevelResources res, LevelStats stats, bool unlit = false, ZoneFog fog = null)
        {
                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var uv2 = new List<Vector2>();
                var idx = new List<int>();
                foreach (int ni in nodes)
                {
                    var n = m.Nodes[ni];
                    if (n.iFirstVertex < 0 || n.iFirstVertex + n.NumVertices > sec.Vertices.Length) continue;
                    var surfN = n.iSurf >= 0 && n.iSurf < m.Surfs.Length ? m.Surfs[n.iSurf].Plane.Normal : new Vec3(0, 0, 1);
                    int b0 = verts.Count;
                    for (int k = 0; k < n.NumVertices; k++)
                    {
                        var v = sec.Vertices[n.iFirstVertex + k];
                        verts.Add(UnrealSpace.ToUnity(v.Position));
                        uvs.Add(new Vector2(v.U, v.V));
                        uv2.Add(new Vector2(v.U2, v.V2));
                    }
                    // Winding: the polygon's normal (Unreal space) against the surface plane's.
                    // Unity (left-handed, like Unreal; the axis map is a rotation) draws a triangle's front where
                    // Cross(b − a, c − a) points: keep fans whose orientation follows the surface normal.
                    // H3.9 T7 (owner feedback FB1119 T7 / H3.3 N8, "train geometry broken: missing ceilings and floors"):
                    // the orientation is the whole polygon's (Newell: Σ v_k × v_k+1), not the first three vertices'. BSP
                    // polygons carry T-junction points on their edges, so the first three are often collinear (cross 0 or
                    // noise): 15 of the Express's 75 corridor-roof polygons (CeilingTrainMetal1), 5 compartment ceilings,
                    // 4 floors and 56 of the 596 StoneDarkWall3 polygons got the wrong winding and were back-face culled.
                    // (Relative to the first vertex, for float precision far from the origin.)
                    var p0 = sec.Vertices[n.iFirstVertex].Position;
                    var nw = new Vec3(0, 0, 0);
                    for (int k = 1; k + 1 < n.NumVertices; k++)
                        nw = nw + Vec3.Cross(sec.Vertices[n.iFirstVertex + k].Position - p0, sec.Vertices[n.iFirstVertex + k + 1].Position - p0);
                    bool flip = Vec3.Dot(nw, surfN) < 0f;
                    for (int k = 2; k < n.NumVertices; k++)
                    {
                        if (flip) { idx.Add(b0); idx.Add(b0 + k); idx.Add(b0 + k - 1); }
                        else { idx.Add(b0); idx.Add(b0 + k - 1); idx.Add(b0 + k); }
                    }
                }
                if (idx.Count == 0) return;
                var mesh = new UnityEngine.Mesh { name = $"BSP section {s} (instance)", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetUVs(1, uv2);
                mesh.SetTriangles(idx, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                var go = new GameObject($"Section {s} {(backdrop ? "sky" : mi?.Texture ?? "?")}");
                go.transform.SetParent(level.BspRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                // PF_FakeBackdrop: the sky zone's picture at the surface's screen position (SkyZoneRig, UE1Backdrop shader).
                mr.sharedMaterial = backdrop ? MaterialLibrary.Get(null, sec.PolyFlags | PF_FakeBackdrop, SurfaceKind.Backdrop)
                                             : materialFor(mi, unlit || page == null ? 2 : 0, page, sec.PolyFlags & PF_TwoSided);
                if (!backdrop) ApplyFog(mr, fog);
                res.Owned.Add(mesh);
                res.Sections++;
                stats.BspTriangles += idx.Count / 3;
                stats.BspBatches++;
        }
        // ================================================================================================ terrain

        /// <summary>
        /// H3.3: UE2 terrain (Unreal.Formats Ue2TerrainGeometry): pass 0 = the first drawn layer, opaque, over every
        /// visible quad; each later layer alpha-blended over it on the same vertices (vertex alpha = the layer's alpha
        /// map at the vertex), in layer order. Light = the serialised TerrainInfo.VertexColors (UTerrainSector::StaticLight
        /// output) × 2 as for static meshes. **Not the original (approximation):** one pass per layer, no decorations.
        /// </summary>
        static void BuildTerrains(LevelInstance level, Parsed parsed, Func<Ue2MaterialInfo, int, Texture2D, uint, Material> materialFor,
                                  GameContentSource src, Ue2LevelResources res)
        {
            foreach (var tg in parsed.Terrains)
            {
                var go = new GameObject("Terrain " + tg.Name);
                // H3.11: the terrain's zone (at the middle of its vertices, 32 UU up) for distance fog.
                ZoneFog tfog = null;
                if (tg.Positions.Length > 0)
                {
                    double sx = 0, sy = 0, sz = 0;
                    foreach (var tp in tg.Positions) { sx += tp.X; sy += tp.Y; sz += tp.Z; }
                    int tn = tg.Positions.Length;
                    var mid = new Vec3((float)(sx / tn), (float)(sy / tn), (float)(sz / tn) + 32f);
                    tfog = FogOfZone(parsed, MeshLighting.PointRegion(parsed.Model, mid).Item2);
                }
                go.transform.SetParent(level.BspRoot, false);
                var pos = new Vector3[tg.Positions.Length];
                for (int i = 0; i < pos.Length; i++) pos[i] = UnrealSpace.ToUnity(tg.Positions[i]);
                for (int li = 0; li < tg.Layers.Count; li++)
                {
                    var l = tg.Layers[li];
                    bool first = li == 0;
                    var tris = first ? tg.BaseTriangles : l.Triangles;
                    if (tris.Length == 0) continue;
                    var mesh = new UnityEngine.Mesh { name = $"{tg.Name} layer {l.Index} (instance)", indexFormat = IndexFormat.UInt32 };
                    mesh.vertices = pos;
                    var uv = new Vector2[pos.Length];
                    var col = new Color32[pos.Length];
                    for (int i = 0; i < pos.Length; i++)
                    {
                        uv[i] = new Vector2(l.U[i], l.V[i]);
                        uint v = tg.Colors[i];
                        // TerrainInfo.VertexColors: FColor bytes B, G, R, A.
                        col[i] = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, first ? (byte)255 : l.VertexAlpha[i]);
                    }
                    mesh.uv = uv;
                    mesh.colors32 = col;
                    mesh.SetTriangles(tris, 0, true);
                    mesh.RecalculateNormals();
                    res.Owned.Add(mesh);
                    parsed.MaterialInfos.TryGetValue(l.Material ?? "", out var mi);
                    Material mat;
                    if (first) mat = materialFor(mi, 1, null, 0);
                    else
                    {
                        mat = new Material(Shader) { name = $"{tg.Name} layer {l.Index} {mi?.Texture}" };
                        TextureAsset tex = null;
                        if (mi?.Texture != null)
                        {
                            try { tex = src.Textures.Get(mi.Texture, null); }
                            catch (Exception ex) { parsed.Problems.Add($"terrain texture {mi.Texture}: {ex.Message}"); }
                        }
                        mat.SetTexture("_MainTex", tex != null ? tex.Texture : src.Textures.Missing);
                        mat.SetFloat("_LightMode", 1);
                        mat.SetFloat("_LightScale", 2f);
                        mat.SetFloat("_VertexAlpha", 1f);
                        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                        mat.SetFloat("_ZWrite", 0);
                        mat.SetFloat("_AlphaClip", 0);
                        mat.SetFloat("_Cull", (float)CullMode.Back);
                        mat.renderQueue = (int)RenderQueue.Geometry + 10 + li;
                        mat.SetOverrideTag("RenderType", "Transparent");
                        mat.SetShaderPassEnabled("DepthOnly", false);
                        res.Owned.Add(mat);
                    }
                    var lgo = new GameObject($"Layer {l.Index} {mi?.Texture}");
                    lgo.transform.SetParent(go.transform, false);
                    lgo.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = lgo.AddComponent<MeshRenderer>();
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.sharedMaterial = mat;
                    ApplyFog(mr, tfog);
                }
                res.Terrains++;
            }
        }

        // ================================================================================================ static meshes

        sealed class SmBase
        {
            public Vector3[] Positions;
            public Vector2[] Uv;
            public int[][] SectionIndices;
        }

        static void BuildStaticMeshes(LevelInstance level, Parsed parsed, Func<Ue2MaterialInfo, int, Texture2D, uint, Material> materialFor,
                                      Ue2LevelResources res, LevelStats stats)
        {
            var bases = new Dictionary<string, SmBase>(StringComparer.OrdinalIgnoreCase);
            var shared = new Dictionary<string, UnityEngine.Mesh>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in parsed.StaticMeshes)
            {
                if (!bases.TryGetValue(part.MeshKey, out var b)) bases[part.MeshKey] = b = BaseOf(part.Mesh);
                if (b == null) continue;
                UnityEngine.Mesh mesh;
                if (part.Colors != null)
                {
                    mesh = MeshOf(part.MeshKey + " " + part.Actor.Name + " (instance)", b, part.Colors);
                    res.Owned.Add(mesh);
                }
                else if (!shared.TryGetValue(part.MeshKey, out mesh))
                {
                    mesh = MeshOf(part.MeshKey + " (instance)", b, null);
                    shared[part.MeshKey] = mesh;
                    res.Owned.Add(mesh);
                    res.StaticMeshes++;
                }
                var materials = new Material[b.SectionIndices.Length];
                for (int i = 0; i < materials.Length; i++)
                {
                    string mp = i < part.Materials.Length ? part.Materials[i] : null;
                    parsed.MaterialInfos.TryGetValue(mp ?? "", out var mi);
                    materials[i] = materialFor(mi, part.Colors != null ? 1 : 2, null, 0);
                }
                var p = part.Props;
                var go = new GameObject(part.Actor.Name);
                go.transform.SetParent(level.ActorRoot, false);
                go.transform.localPosition = UnrealSpace.ToUnity(p.Location);
                go.transform.localRotation = UnrealSpace.ToUnity(p.Rotation);
                var view = go.AddComponent<ActorView>();
                view.ActorName = part.Actor.Name;
                view.ClassName = part.Actor.ClassName;
                view.DrawType = DT_StaticMesh;
                view.Props = p;
                view.LevelIndex = part.Actor.LevelIndex;
                level.Actors.Add(view);
                var scale3 = p.Has("DrawScale3D") ? p.Vector("DrawScale3D") : new Vec3(1, 1, 1);
                float ds = p.DrawScale;
                var sgo = new GameObject("Mesh");
                sgo.transform.SetParent(go.transform, false);
                sgo.transform.localScale = new Vector3(scale3.Y, scale3.Z, scale3.X) * (ds * UnrealSpace.UnitScale);
                var pre = p.Vector("PrePivot");
                sgo.transform.localPosition = Vector3.zero;
                var mgo = sgo;
                if (pre.X != 0 || pre.Y != 0 || pre.Z != 0)
                {
                    mgo = new GameObject("PrePivot");
                    mgo.transform.SetParent(sgo.transform, false);
                    mgo.transform.localPosition = -new Vector3(pre.Y, pre.Z, pre.X);
                }
                mgo.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = mgo.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.sharedMaterials = materials;
                ApplyFog(mr, FogOfZone(parsed, part.Zone));
                res.StaticMeshActors++;
                stats.MeshActors++;
            }
            res.StaticMeshes += bases.Count;
        }

        /// <summary>Positions (Unreal → Unity axes, unscaled), UV set 0 and per-section triangle lists with checked winding.</summary>
        static SmBase BaseOf(StaticMesh sm)
        {
            if (sm.Positions == null || sm.Positions.Length == 0 || sm.Indices == null) return null;
            var b = new SmBase { Positions = new Vector3[sm.Positions.Length], Uv = new Vector2[sm.Positions.Length] };
            for (int i = 0; i < b.Positions.Length; i++) b.Positions[i] = new Vector3(sm.Positions[i].Y, sm.Positions[i].Z, sm.Positions[i].X);
            if (sm.UVs != null && sm.UVs.Length > 0)
            {
                var uv = sm.UVs[0];
                for (int i = 0; i < b.Uv.Length && 2 * i + 1 < uv.Length; i++) b.Uv[i] = new Vector2(uv[2 * i], uv[2 * i + 1]);
            }
            // Winding: compare the triangles' normals with the stored vertex normals (majority).
            int agree = 0, disagree = 0;
            for (int t = 0; t + 2 < sm.Indices.Length && t < 3 * 256; t += 3)
            {
                int a = sm.Indices[t], c1 = sm.Indices[t + 1], c2 = sm.Indices[t + 2];
                if (a >= sm.Positions.Length || c1 >= sm.Positions.Length || c2 >= sm.Positions.Length) continue;
                var n = Vec3.Cross(sm.Positions[c1] - sm.Positions[a], sm.Positions[c2] - sm.Positions[a]);
                float d = Vec3.Dot(n, sm.Normals[a]);
                if (d > 0) agree++; else if (d < 0) disagree++;
            }
            // Unreal and Unity are both left-handed and the axis map (Y,Z,X) is a rotation: Unity's front face is where
            // Cross(b − a, c − a) points, so triangles whose cross product opposes the stored normals are reversed.
            bool reverse = disagree > agree;
            b.SectionIndices = new int[sm.Sections.Length][];
            for (int s = 0; s < sm.Sections.Length; s++)
            {
                var sec = sm.Sections[s];
                var list = new List<int>(sec.NumTriangles * 3);
                for (int t = 0; t < sec.NumTriangles; t++)
                {
                    int o = sec.FirstIndex + t * 3;
                    if (o + 2 >= sm.Indices.Length) break;
                    int a = sm.Indices[o], c1 = sm.Indices[o + 1], c2 = sm.Indices[o + 2];
                    if (a >= b.Positions.Length || c1 >= b.Positions.Length || c2 >= b.Positions.Length) continue;
                    if (reverse) { list.Add(a); list.Add(c2); list.Add(c1); }
                    else { list.Add(a); list.Add(c1); list.Add(c2); }
                }
                b.SectionIndices[s] = list.ToArray();
            }
            return b;
        }

        static UnityEngine.Mesh MeshOf(string name, SmBase b, uint[] colors)
        {
            var mesh = new UnityEngine.Mesh { name = name, indexFormat = b.Positions.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = b.Positions;
            mesh.uv = b.Uv;
            if (colors != null)
            {
                var c = new Color32[colors.Length];
                // StaticMeshInstance colours: disk bytes B, G, R, A (docs/analysis/HP3.md §3).
                for (int i = 0; i < c.Length; i++)
                {
                    uint v = colors[i];
                    c[i] = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
                }
                mesh.colors32 = c;
            }
            else
            {
                var c = new Color32[b.Positions.Length];
                for (int i = 0; i < c.Length; i++) c[i] = new Color32(128, 128, 128, 255);
                mesh.colors32 = c;
            }
            mesh.subMeshCount = b.SectionIndices.Length;
            for (int s = 0; s < b.SectionIndices.Length; s++) mesh.SetTriangles(b.SectionIndices[s], s, false);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
