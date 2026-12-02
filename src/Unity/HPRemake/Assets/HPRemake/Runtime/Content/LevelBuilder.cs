using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Unreal.Formats.Content;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using PF = Unreal.Formats.Levels.PolyFlags;

namespace HPRemake.Content
{
    public sealed class LevelBuildOptions
    {
        /// <summary>Build editor-style icons for hidden actors (lights, markers, triggers); toggled by LevelInstance.GizmosVisible.</summary>
        public bool Gizmos = true;
        public bool GizmosVisible = false;
        /// <summary>Start each mesh actor's AnimSequence (looping).</summary>
        public bool Animate = true;
    }

    /// <summary>
    /// Assembles a map: BSP batched per zone × material, movers at their start key, mesh/sprite actors from typed
    /// class defaults + placed properties, light/marker gizmos and the sky-zone link (M1.md §2).
    /// Parsing and decoding run on worker threads; the Unity objects are created on the calling (main) thread.
    /// </summary>
    public static class LevelBuilder
    {
        // EDrawType / ERenderStyle values (Engine Actor.uc).
        const byte DT_None = 0, DT_Sprite = 1, DT_Mesh = 2, DT_Brush = 3, DT_VerticalSprite = 5, DT_SpriteAnimOnce = 7, DT_Particles = 8;
        const byte STY_Masked = 2, STY_Translucent = 3, STY_Modulated = 4;

        public static LevelInstance Build(GameContentSource src, string mapName, LevelBuildOptions opt = null)
        {
            opt ??= new LevelBuildOptions();
            var total = Stopwatch.StartNew();
            var stats = new LevelStats { Map = mapName };

            // ---- 1. parse the map, the BSP polygons and the actors' typed properties (worker thread) ----------------
            var sw = Stopwatch.StartNew();
            var parsed = Task.Run(() => Parse(src, mapName)).Result;
            stats.ParseMs = sw.Elapsed.TotalMilliseconds;

            // ---- 2. decode every texture and mesh the level needs, in parallel -----------------------------------
            sw.Restart();
            var texPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in parsed.Polygons) if (p.Texture != null && p.Texture.Found) texPaths.Add(p.Texture.Path);
            foreach (var m in parsed.Movers) foreach (var p in m.Model.Polygons) if (p.Texture != null && p.Texture.Found) texPaths.Add(p.Texture.Path);
            var meshPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in parsed.Actors)
            {
                if (a.DrawType == DT_Mesh && a.Mesh != null) meshPaths.Add(a.Mesh);
                foreach (var s in a.SkinPaths()) texPaths.Add(s);
                if (a.Texture != null) texPaths.Add(a.Texture);
            }
            var meshTasks = meshPaths.Select(p => src.Meshes.DecodeAsync(p)).ToArray();
            var texTasks = texPaths.Select(p => src.Textures.DecodeAsync(p)).ToList();
            try { Task.WaitAll(meshTasks); } catch (AggregateException) { /* reported per mesh below */ }
            foreach (var t in meshTasks)
                if (t.Status == TaskStatus.RanToCompletion && t.Result != null)
                    foreach (var tp in t.Result.Lod.Textures)
                        if (tp != null && texPaths.Add(tp)) texTasks.Add(src.Textures.DecodeAsync(tp));
            try { Task.WaitAll(texTasks.ToArray()); } catch (AggregateException) { /* reported per texture below */ }
            stats.DecodeMs = sw.Elapsed.TotalMilliseconds;

            // ---- 3. Unity objects ------------------------------------------------------------------------------
            sw.Restart();
            var root = new GameObject("Level " + mapName);
            var level = root.AddComponent<LevelInstance>();
            level.MapName = mapName;
            level.Map = parsed.Map;
            level.Model = parsed.Model;
            level.Source = src;
            level.Stats = stats;
            level.ZoneActors = parsed.ZoneActors;
            level.BspRoot = new GameObject("BSP").transform;
            level.BspRoot.SetParent(root.transform, false);
            level.ActorRoot = new GameObject("Actors").transform;
            level.ActorRoot.SetParent(root.transform, false);
            level.GizmoRoot = new GameObject("Gizmos").transform;
            level.GizmoRoot.SetParent(root.transform, false);

            BuildBsp(src, level, parsed, stats);
            BuildMirrors(src, level, parsed);
            BuildActors(src, level, parsed, opt, stats);
            level.GizmosVisible = opt.GizmosVisible;

            // Bounds of the BSP (level extent) for overview cameras.
            var pb = parsed.Model.PointBounds();
            var b = new Bounds(UnrealSpace.ToUnity(pb.Min), Vector3.zero);
            b.Encapsulate(UnrealSpace.ToUnity(pb.Max));
            level.Bounds = b;

            stats.BuildMs = sw.Elapsed.TotalMilliseconds;
            stats.LoadMs = total.Elapsed.TotalMilliseconds;
            stats.Textures = src.Textures.UploadedCount;
            stats.Meshes = src.Meshes.UploadedCount;
            stats.Materials = MaterialLibrary.Count;
            stats.ManagedBytes = GC.GetTotalMemory(false);
            stats.NativeBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            foreach (var pr in parsed.Problems) stats.Problems.Add(pr);
            stats.Errors = stats.Problems.Count;
            return level;
        }

        // ================================================================================================
        // Parsing (worker thread)

        sealed class ParsedActor
        {
            public PlacedActor Actor;
            public ActorProps Props;
            public int Slots = 1;
            public byte DrawType;
            public bool Hidden;
            public string Mesh, Texture;
            public string[] MultiSkins = new string[8];
            public string Skin;
            public IEnumerable<string> SkinPaths()
            {
                foreach (var s in MultiSkins) if (s != null) yield return s;
                if (Skin != null) yield return Skin;
            }
        }

        sealed class ParsedMover
        {
            public ParsedActor Actor;
            public BrushModel.Result Model;
            public Vec3 Location;
            public Rotator Rotation;
        }

        sealed class Parsed
        {
            public LevelMap Map;
            public Model Model;
            public List<BspPolygon> Polygons;
            public List<ParsedActor> Actors = new List<ParsedActor>();
            public List<ParsedMover> Movers = new List<ParsedMover>();
            public ActorProps[] ZoneActors;
            /// <summary>Textures of BSP surfaces with PF_Masked (URender::Precache ORs them into the texture, MaskingRule.D3D).</summary>
            public HashSet<string> MaskedBspTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public int ActorSlots, DuplicateSlots;
            public List<string> Problems = new List<string>();
        }

        static Parsed Parse(GameContentSource src, string mapName)
        {
            var res = new Parsed();
            var pkg = src.GetPackage(mapName) ?? throw new UFormatException($"map {mapName} not found");
            var texInfo = new PackageTextureInfo(src.Game.Packages);
            lock (src.Sync)
            {
                res.Map = LevelMap.Load(pkg);
                res.Model = res.Map.MainModel;
                res.Polygons = BspGeometry.Build(res.Model, texInfo);
            }
            // URender::Precache (Render.dll!0x1d6f0) walks every surface of every UModel: Texture->PolyFlags |= Surf.PolyFlags & 0x802.
            foreach (var surf in res.Model.Surfs)
                if ((surf.PolyFlags & PF.Masked) != 0 && surf.Texture != 0)
                    res.MaskedBspTextures.Add(LevelMap.RefPathOf(pkg, surf.Texture));

            // Slot counts (repeated ULevel.Actors entries, see ActorView.SlotCount).
            var slots = new Dictionary<int, int>();
            foreach (int r in res.Map.Level.ActorRefs)
                if (r > 0) { slots[r] = slots.TryGetValue(r, out int n) ? n + 1 : 1; res.ActorSlots++; }
            res.DuplicateSlots = res.Map.DuplicateActorSlots;

            var byRef = new Dictionary<int, ParsedActor>();
            src.WithClasses(reg =>
            {
                var defaultsCache = new Dictionary<ScriptClass, (ClassDefaults, Dictionary<string, EffectiveProperty>)>();
                foreach (var a in res.Map.Actors)
                {
                    var cls = reg.ClassOf(pkg, a.Export);
                    TypedProperties placed = null;
                    if (a.Properties != null) placed = reg.Decode(pkg, a.Properties, cls);
                    else res.Problems.Add($"{a.Name}: properties not readable ({a.Error})");
                    (ClassDefaults, Dictionary<string, EffectiveProperty>) defs = (null, null);
                    if (cls != null && !defaultsCache.TryGetValue(cls, out defs))
                    {
                        var d = reg.GetDefaults(cls);
                        defs = (d, ActorProps.IndexOf(d));
                        defaultsCache[cls] = defs;
                    }
                    if (placed != null)
                        foreach (var it in placed.Items)
                            if (it.Error != null) res.Problems.Add($"{a.Name}.{it.Key}: {it.Error}");
                    var props = new ActorProps(a, cls, placed, defs.Item1, defs.Item2);
                    var pa = new ParsedActor
                    {
                        Actor = a, Props = props, Slots = slots.TryGetValue(a.Export.Ref, out int sc) ? sc : 1,
                        DrawType = props.DrawType, Hidden = props.Hidden, Mesh = props.Object("Mesh"), Texture = props.Object("Texture"),
                        Skin = props.Object("Skin"),
                    };
                    for (int i = 0; i < 8; i++) pa.MultiSkins[i] = props.Object("MultiSkins", i);
                    res.Actors.Add(pa);
                    byRef[a.Export.Ref] = pa;
                }
                return 0;
            });

            // Zone actors: Model.Zones[i].ZoneActor; zone 0 / None → the LevelInfo (ULevel::GetZoneActor, Engine.dll!0x4ce40).
            res.ZoneActors = new ActorProps[Math.Max(1, res.Model.Zones.Length)];
            ActorProps levelInfo = res.Map.LevelInfo != null && byRef.TryGetValue(res.Map.LevelInfo.Export.Ref, out var li) ? li.Props : null;
            for (int z = 0; z < res.ZoneActors.Length; z++)
            {
                int zr = z < res.Model.Zones.Length ? res.Model.Zones[z].ZoneActor : 0;
                res.ZoneActors[z] = zr > 0 && byRef.TryGetValue(zr, out var za) ? za.Props : levelInfo;
            }

            // Movers (DT_Brush actors drawn by the engine) at their start key: Mover.BeginPlay (Engine Mover.uc) does
            // Move(BasePos + KeyPos[KeyNum] - Location) and SetRotation(BaseRot + KeyRot[KeyNum]).
            foreach (var pa in res.Actors)
            {
                if (pa.DrawType != DT_Brush || !pa.Props.IsA("Mover")) continue;
                BrushModel.Result model;
                try { lock (src.Sync) model = BrushModel.Build(res.Map, pa.Actor, texInfo); }
                catch (Exception ex) { res.Problems.Add($"{pa.Actor.Name}: brush {ex.Message}"); continue; }
                var p = pa.Props;
                int key = Math.Max(0, Math.Min(7, (int)p.Byte("KeyNum")));
                Vec3 loc = p.Location;
                Rotator rot = p.Rotation;
                if (p.Has("BasePos"))
                {
                    var bp = p.Vector("BasePos");
                    var kp = p.Vector("KeyPos", key);
                    loc = bp + kp;
                    var br = p.Rotator("BaseRot");
                    var kr = p.Rotator("KeyRot", key);
                    rot = new Rotator(br.Pitch + kr.Pitch, br.Yaw + kr.Yaw, br.Roll + kr.Roll);
                }
                res.Movers.Add(new ParsedMover { Actor = pa, Model = model, Location = loc, Rotation = rot });
            }
            return res;
        }

        // ================================================================================================
        // BSP

        static void BuildBsp(GameContentSource src, LevelInstance level, Parsed parsed, LevelStats stats)
        {
            stats.BspPolygons = parsed.Polygons.Count;
            stats.Zones = parsed.Model.Zones.Length;
            foreach (var zoneGroup in parsed.Polygons.GroupBy(p => (int)p.FrontZone).OrderBy(g => g.Key))
            {
                int zone = zoneGroup.Key;
                var za = zone < parsed.ZoneActors.Length ? parsed.ZoneActors[zone] : null;
                // ZoneInfo.TexUPanSpeed/TexVPanSpeed (Engine ZoneInfo.uc defaults 1.0) read by Render.dll!0x251b0 at +0x2e0/+0x2e4.
                var pan = new Vector2(za?.Float("TexUPanSpeed", 1f) ?? 1f, za?.Float("TexVPanSpeed", 1f) ?? 1f);
                var batch = new BspBatch { Zone = zone };
                var verts = new List<Vector3>();
                var norms = new List<Vector3>();
                var uvs = new List<Vector2>();
                var subs = new List<List<int>>();
                var mats = new List<Material>();
                var texs = new List<string>();
                var flagsList = new List<uint>();
                foreach (var g in zoneGroup.GroupBy(p => ((p.Texture != null && p.Texture.Found) ? p.Texture.Path : "") + "|" + (p.PolyFlags & MaterialLibrary.RenderFlags).ToString("X")))
                {
                    var first = g.First();
                    uint flags = first.PolyFlags;
                    TextureAsset tex = null;
                    if (first.Texture != null && first.Texture.Found)
                    {
                        try { tex = src.Textures.Get(first.Texture.Path, MaterialLibrary.UploadMasked(flags, parsed.MaskedBspTextures.Contains(first.Texture.Path))); }
                        catch (Exception ex) { stats.Problems.Add($"texture {first.Texture.Path}: {ex.Message}"); }
                    }
                    var kind = (flags & PF.FakeBackdrop) != 0 ? SurfaceKind.Backdrop : SurfaceKind.Bsp;
                    var mat = MaterialLibrary.Get(tex, flags, kind, pan);
                    if (tex == null) mat.SetTexture("_MainTex", src.Textures.Missing);
                    var idx = new List<int>();
                    var polys = new List<BspPolygon>();
                    foreach (var p in g)
                    {
                        int b0 = verts.Count;
                        var n = UnrealSpace.DirToUnity(p.Normal).normalized;
                        for (int k = 0; k < p.Vertices.Length; k++)
                        {
                            verts.Add(UnrealSpace.ToUnity(p.Vertices[k]));
                            norms.Add(n);
                            uvs.Add(new Vector2(p.UVs[k].X, p.UVs[k].Y));
                        }
                        // Fan (V0, V[k-1], V[k]): the FPoly::CalcNormal sense (Engine.dll!0x961f0) = front face.
                        for (int k = 2; k < p.Vertices.Length; k++) { idx.Add(b0); idx.Add(b0 + k - 1); idx.Add(b0 + k); }
                        polys.Add(p);
                        stats.BspTriangles += p.Vertices.Length - 2;
                    }
                    subs.Add(idx);
                    mats.Add(mat);
                    texs.Add(tex?.Data.Key);
                    flagsList.Add(flags);
                    batch.Polygons.Add(polys);
                }
                var mesh = new UnityEngine.Mesh { name = $"{level.MapName} zone {zone}", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetNormals(norms);
                mesh.SetUVs(0, uvs);
                mesh.SetUVs(1, new List<Vector2>(new Vector2[verts.Count]));
                // Vertex colour alpha selects the faithful lighting path (UE1Surface.shader); 0 = none until
                // FaithfulLighting writes lightmap UVs.
                mesh.SetColors(new Color32[verts.Count]);
                mesh.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);
                mesh.RecalculateBounds();
                mesh.UploadMeshData(false);
                string zname = za != null ? za.Name : "none";
                var go = new GameObject($"Zone {zone} ({zname})");
                go.transform.SetParent(level.BspRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = mats.ToArray();
                mr.shadowCastingMode = ShadowCastingMode.TwoSided;
                batch.Renderer = mr;
                batch.Mesh = mesh;
                batch.BaseMaterials = mats.ToArray();
                batch.Textures = texs.ToArray();
                batch.Flags = flagsList.ToArray();
                level.Bsp.Add(batch);
                stats.BspBatches += subs.Count;
            }
        }

        /// <summary>
        /// PF_Mirrored BSP polygons (owner feedback L13: the mirror in Harry's room, PrivetDr): one overlay renderer per
        /// mirror plane, drawn with the UE1Mirror shader from <see cref="MirrorRig"/>'s reflection. HP2 only — **not the
        /// original for HP1**: HP1's maps flag some stone walls (Lev_Tut3, Lev3_PreDungeon/PreTroll) and the Erised
        /// mirror (translucent) as mirrors; whether HP1's renderer showed them was not checked, so HP1 is left as it was.
        /// </summary>
        static void BuildMirrors(GameContentSource src, LevelInstance level, Parsed parsed)
        {
            if (src.Game.Game != GameId.HP2) return;
            var polys = parsed.Polygons.Where(p => (p.PolyFlags & PF.Mirrored) != 0 && (p.PolyFlags & PF.Invisible) == 0 && p.Vertices.Length >= 3).ToList();
            if (polys.Count == 0) return;
            Material mat = null;
            // Group by plane (normal and distance rounded).
            foreach (var g in polys.GroupBy(p =>
            {
                var n = p.Normal;
                float d = n.X * p.Vertices[0].X + n.Y * p.Vertices[0].Y + n.Z * p.Vertices[0].Z;
                return $"{Math.Round(n.X, 2)},{Math.Round(n.Y, 2)},{Math.Round(n.Z, 2)},{Math.Round(d / 4f)}";
            }))
            {
                var verts = new List<Vector3>();
                var idx = new List<int>();
                foreach (var p in g)
                {
                    int b0 = verts.Count;
                    for (int k = 0; k < p.Vertices.Length; k++) verts.Add(UnrealSpace.ToUnity(p.Vertices[k]));
                    for (int k = 2; k < p.Vertices.Length; k++) { idx.Add(b0); idx.Add(b0 + k - 1); idx.Add(b0 + k); }
                }
                var mesh = new UnityEngine.Mesh { name = $"{level.MapName} mirror (instance)", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetTriangles(idx, 0);
                mesh.RecalculateBounds();
                var go = new GameObject("Mirror surface");
                go.transform.SetParent(level.BspRoot, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mat ??= new Material(MaterialLibrary.MirrorShader) { name = "HPRemake mirror" };
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                var first = g.First();
                level.Mirrors.Add(new MirrorSurface
                {
                    Normal = UnrealSpace.DirToUnity(first.Normal).normalized,
                    Point = UnrealSpace.ToUnity(first.Vertices[0]),
                    Renderer = mr,
                    Bounds = mr.bounds,
                });
            }
        }

        // ================================================================================================
        // Actors

        static void BuildActors(GameContentSource src, LevelInstance level, Parsed parsed, LevelBuildOptions opt, LevelStats stats)
        {
            stats.Actors = parsed.Actors.Count;
            stats.ActorSlots = parsed.ActorSlots;
            stats.DuplicateSlots = parsed.DuplicateSlots;
            var movers = parsed.Movers.ToDictionary(m => m.Actor);
            ParsedActor player = null, playerStart = null;
            var skyZones = new List<ParsedActor>();

            foreach (var pa in parsed.Actors)
            {
                var p = pa.Props;
                var go = new GameObject($"{pa.Actor.Name} ({pa.Actor.ClassName})");
                go.transform.SetParent(level.ActorRoot, false);
                var view = go.AddComponent<ActorView>();
                view.ActorName = pa.Actor.Name;
                view.ClassName = pa.Actor.ClassName;
                view.ClassChain = p.Class != null ? string.Join(" > ", p.Class.Chain().Select(c => c.Name)) : pa.Actor.ClassName;
                view.Hidden = pa.Hidden;
                view.DrawType = pa.DrawType;
                view.SlotCount = pa.Slots;
                view.LevelIndex = pa.Actor.LevelIndex;
                view.Props = p;
                level.Actors.Add(view);
                if (pa.Hidden) stats.HiddenActors++;

                var loc = p.Location;
                go.transform.localPosition = UnrealSpace.ToUnity(loc);
                go.transform.localRotation = UnrealSpace.ToUnity(p.Rotation);

                if (player == null && p.IsA("PlayerPawn")) player = pa;
                if (playerStart == null && p.IsA("PlayerStart")) playerStart = pa;
                if (p.IsA("SkyZoneInfo")) skyZones.Add(pa);

                try
                {
                    if (movers.TryGetValue(pa, out var mv) && !pa.Hidden) BuildMover(src, go, mv, parsed.MaskedBspTextures, stats);
                    else if (pa.DrawType == DT_Mesh && pa.Mesh != null && !pa.Hidden) BuildMeshActor(src, go, view, pa, opt, parsed.MaskedBspTextures, stats);
                    // Owner feedback L46 (render4: "a torch gizmo" by the Willow gargoyles): Engine.TriggerLight is bHidden=False,
                    // DT_Sprite, Texture S_Light, and the game shows no light icons — light actors' sprites are editor icons.
                    // **uncertain (labelled):** the render-side rule that skips them was not traced in Render.dll; they go to
                    // the gizmos instead.
                    else if ((pa.DrawType == DT_Sprite || pa.DrawType == DT_VerticalSprite || pa.DrawType == DT_SpriteAnimOnce) && pa.Texture != null && !pa.Hidden && !p.IsA("Light"))
                        BuildSprite(src, go, pa, SurfaceKind.Sprite, parsed.MaskedBspTextures, stats);
                    else if (pa.DrawType == DT_Particles && !pa.Hidden) view.Note = "particles (ParticleFX simulation not ported, M1 out of scope)";
                }
                catch (Exception ex)
                {
                    stats.Problems.Add($"{pa.Actor.Name} ({pa.Actor.ClassName}): {ex.Message}");
                    view.Note = "build error: " + ex.Message;
                }

                // Lights (any actor with LightType != LT_None, Engine Actor.uc).
                byte lt = p.Byte("LightType");
                if (lt != 0)
                {
                    level.Lights.Add(new LightInfo
                    {
                        Name = pa.Actor.Name, ExportRef = pa.Actor.Export.Ref, Location = loc, Rotation = p.Rotation, LightType = lt,
                        LightEffect = p.Byte("LightEffect"), Brightness = p.Byte("LightBrightness"), Hue = p.Byte("LightHue"),
                        Saturation = p.Byte("LightSaturation"), Radius = p.Byte("LightRadius"), Cone = p.Byte("LightCone"), View = view,
                    });
                    stats.Lights++;
                }

                // Editor-style gizmo for actors the game does not draw (hidden or DT_None with an icon texture).
                if (opt.Gizmos && (pa.Hidden || pa.DrawType == DT_None || pa.DrawType == DT_Particles || p.IsA("Light")) && pa.Texture != null && !movers.ContainsKey(pa))
                {
                    try
                    {
                        var g = new GameObject("gizmo " + pa.Actor.Name);
                        g.transform.SetParent(level.GizmoRoot, false);
                        g.transform.localPosition = go.transform.localPosition;
                        BuildSprite(src, g, pa, SurfaceKind.Gizmo, null, stats);
                        stats.Gizmos++;
                    }
                    catch (Exception ex) { stats.Problems.Add($"gizmo {pa.Actor.Name}: {ex.Message}"); }
                }
            }

            // Sky zone: ZoneInfo.LinkToSkybox (Engine ZoneInfo.uc) takes the last SkyZoneInfo in actor order, then the
            // last one whose bHighDetail equals Level.bHighDetailMode (assumed True: high-detail mode).
            ParsedActor sky = null;
            foreach (var s in skyZones) sky = s;
            foreach (var s in skyZones) if (s.Props.Bool("bHighDetail") == true) sky = s;
            if (sky != null)
            {
                level.SkyZone = level.Actors.First(v => v.Props == sky.Props);
                stats.SkyZone = sky.Actor.Name;
            }

            // Player start: the placed player pawn (HP1 places Harry in the map), else a PlayerStart.
            var start = player ?? playerStart;
            if (start != null)
            {
                float eye = start.Props.Float("BaseEyeHeight", 0f);
                var l = start.Props.Location;
                level.StartPosition = UnrealSpace.ToUnity(new Vec3(l.X, l.Y, l.Z + eye));
                var r = start.Props.Rotation;
                level.StartRotation = new Rotator(0, r.Yaw, 0);
                level.StartActor = start.Actor.Name;
            }
        }

        static void BuildMover(GameContentSource src, GameObject go, ParsedMover mv, HashSet<string> maskedBsp, LevelStats stats)
        {
            go.transform.localPosition = UnrealSpace.ToUnity(mv.Location);
            go.transform.localRotation = Quaternion.identity;
            var xf = mv.Model.Transform;
            // world = Location + PostScale ⊙ R(Rotation)·Local: PostScale on the parent, rotation on the child.
            go.transform.localScale = UnrealSpace.ScaleToUnity(xf.PostScale);
            var rotGo = new GameObject("Brush");
            rotGo.transform.SetParent(go.transform, false);
            rotGo.transform.localRotation = UnrealSpace.ToUnity(mv.Rotation);
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var vsurf = new List<int>();
            var vlm = new List<int>();
            var subs = new List<List<int>>();
            var mats = new List<Material>();
            foreach (var g in mv.Model.Polygons.GroupBy(p => ((p.Texture != null && p.Texture.Found) ? p.Texture.Path : "") + "|" + (p.PolyFlags & MaterialLibrary.RenderFlags).ToString("X")))
            {
                var first = g.First();
                TextureAsset tex = first.Texture != null && first.Texture.Found
                    ? src.Textures.Get(first.Texture.Path, MaterialLibrary.UploadMasked(first.PolyFlags, maskedBsp.Contains(first.Texture.Path))) : null;
                var mat = MaterialLibrary.Get(tex, first.PolyFlags, (first.PolyFlags & PF.FakeBackdrop) != 0 ? SurfaceKind.Backdrop : SurfaceKind.Bsp, mover: true);
                var idx = new List<int>();
                foreach (var p in g)
                {
                    int b0 = verts.Count;
                    var n = UnrealSpace.DirToUnity(p.Normal).normalized;
                    for (int k = 0; k < p.Vertices.Length; k++)
                    {
                        verts.Add(UnrealSpace.ToUnity(p.Vertices[k]));
                        norms.Add(n);
                        uvs.Add(new Vector2(p.UVs[k].X, p.UVs[k].Y));
                        vsurf.Add(p.Surf);
                        vlm.Add(p.LightMap);
                    }
                    for (int k = 2; k < p.Vertices.Length; k++) { idx.Add(b0); idx.Add(b0 + k - 1); idx.Add(b0 + k); }
                }
                subs.Add(idx);
                mats.Add(mat);
            }
            var mesh = new UnityEngine.Mesh { name = go.name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(new Color32[verts.Count]);
            mesh.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);
            mesh.RecalculateBounds();
            rotGo.AddComponent<MeshFilter>().sharedMesh = mesh;
            rotGo.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            // Owner feedback L52 (round 4 follow-up): the brush's stored per-surface lights for FaithfulLighting's mover rule.
            // FB1119 L63: also the brush's lightmaps per polygon (BrushModel.LightMapFacets), for brushes whose lightmaps do
            // not follow their surfaces (SurfLights null: the Grand Staircase's ElevatorMovers and 30 other movers).
            if (mv.Model.SurfLights != null || mv.Model.LightMapFacets != null)
            {
                var msl = rotGo.AddComponent<MoverSurfaceLights>();
                msl.Surfaces = mv.Model.SurfLights;
                msl.VertexSurf = vsurf.ToArray();
                msl.VertexLightMap = vlm.ToArray();
                msl.LightMapFacets = mv.Model.LightMapFacets;
                msl.Brush = mv.Model.Brush;
                msl.Transform = mv.Model.Transform;
                msl.ActorName = mv.Actor.Actor.Name;
            }
            stats.Movers++;
        }

        /// <summary>
        /// Texture of mesh texture slot <paramref name="slot"/> for an actor — UMesh::GetTexture(Count, Owner),
        /// Engine.dll!0x5bab0: MultiSkins[Count] (AActor+0x19c, AActor::GetSkin 0x786d0, Count &lt; 8) if set; else
        /// Mesh.Textures[Count] if Count != 0 and set; else the actor's Skin (+0x160) if set; else Mesh.Textures[Count].
        /// URender::DrawLodMesh (Render.dll!0x133e) fetches one texture per Mesh.Textures slot this way and each
        /// material then uses the slot named by its TextureIndex.
        /// </summary>
        public static string SlotTexture(string[] meshTextures, int slot, string[] multiSkins, string skin)
        {
            if (multiSkins != null && slot < 8 && multiSkins[slot] != null) return multiSkins[slot];
            string own = slot < meshTextures.Length ? meshTextures[slot] : null;
            if (slot != 0 && own != null) return own;
            if (skin != null) return skin;
            return own;
        }

        /// <summary>
        /// Actor style → poly flags OR'ed into every mesh material (URender::DrawLodMesh: material flags | the flags
        /// argument, Render.dll!0x133e). STY_Masked/Translucent/Modulated → PF_Masked/Translucent/Modulated and bUnlit →
        /// PF_Unlit (**uncertain**: the caller that builds the argument from Style/bUnlit was not traced).
        /// </summary>
        public static uint StyleFlags(byte style, bool unlit)
        {
            uint f = 0;
            if (style == STY_Masked) f |= PF.Masked;
            else if (style == STY_Translucent) f |= PF.Translucent;
            else if (style == STY_Modulated) f |= PF.Modulated;
            if (unlit) f |= PF.Unlit;
            return f;
        }

        static void BuildMeshActor(GameContentSource src, GameObject go, ActorView view, ParsedActor pa, LevelBuildOptions opt, HashSet<string> maskedBsp, LevelStats stats)
        {
            var asset = src.Meshes.Get(pa.Mesh);
            if (asset == null) { view.Note = "mesh not found: " + pa.Mesh; stats.Problems.Add($"{pa.Actor.Name}: mesh {pa.Mesh} not found"); return; }
            var p = pa.Props;
            // GetMeshCoords draws at Location + PrePivot (PrePivot in world axes).
            var pre = p.Vector("PrePivot");
            go.transform.localPosition += UnrealSpace.ToUnity(pre);
            // KW bAlignBottom drop of GetMeshCoords (HP.Sim Actor.MeshAlignOffsetZ, Engine.dll!0x11aba0): with bAlignBottom,
            // bCollideWorld, a physics and no CT_Shape the mesh bottom sits 2.5 uu below the collision cylinder. Actors
            // the simulation presents get it from the presenter; static ones are drawn from here only — owner feedback
            // L46 (render4): HP2's Willow gargoyles (hgame.gargoyle, bStatic, DrawScale 0.75) floated 30 uu above their
            // ledges without it.
            float drop = AlignBottomDrop(p, asset);
            if (drop != 0f) go.transform.localPosition += UnrealSpace.ToUnity(0f, 0f, drop);
            var materials = BuildMeshMaterials(src, asset, pa.MultiSkins, pa.Skin, StyleFlags(pa.Props.Style, p.Bool("bUnlit")), stats, maskedBsp);
            var anim = MeshFactory.Instantiate(asset, materials, go.transform, pa.Props.DrawScale);
            view.Animator = anim;
            // Default animation: the actor's AnimSequence (Engine Actor.uc). Not the original: the engine only animates
            // when script calls PlayAnim/LoopAnim (AnimRate 0 otherwise); the browser loops AnimSequence so meshes are
            // seen moving, and falls back to the reference pose when the mesh has no such sequence.
            string seq = p.GetName("AnimSequence");
            int si = asset.SequenceIndex(seq);
            if (si < 0)
            {
                // Not the original: AnimSequence names no sequence of this mesh (e.g. Pawn's default 'Fighter' on Harry),
                // so the engine's pose comes from script at runtime (M2). The browser shows an idle instead of the
                // reference (T) pose: the first of breath/breathe/idle/stand that exists. Otherwise the reference pose,
                // which is what the engine draws without a matching sequence (LampPost in the SoftDrv capture).
                foreach (var idle in IdleNames) if ((si = asset.SequenceIndex(idle)) >= 0) break;
                view.Note = $"AnimSequence '{seq}' not in the mesh; showing {(si >= 0 ? asset.Sequence(si).Name : "the reference pose")}";
            }
            anim.Sequence = si;
            anim.Time = 0;
            anim.Playing = opt.Animate && si >= 0;
            anim.Apply();
            stats.MeshActors++;
        }

        /// <summary>
        /// The bAlignBottom drop (Unreal Z) for a placed mesh actor: −(BoundingBox.Min.Z − Origin.Z)·Scale.Z·DrawScale −
        /// (CollisionHeight + 2.5) when bAlignBottom, bCollideWorld, Physics ≠ PHYS_None and CollideType ≠ CT_Shape (3);
        /// else 0 (same rule as HP.Sim Actor.MeshAlignOffsetZ).
        /// </summary>
        public static float AlignBottomDrop(ActorProps p, MeshAsset asset)
        {
            if (!p.Bool("bAlignBottom") || !p.Bool("bCollideWorld") || p.Byte("Physics") == 0 || p.Byte("CollideType") == 3) return 0f;
            var lod = asset?.Data?.Lod;
            if (lod == null || !lod.BoundingBox.IsValid) return 0f;
            float minZ = (lod.BoundingBox.Min.Z - lod.Origin.Z) * lod.Scale.Z * p.DrawScale;
            return -minZ - (p.Float("CollisionHeight") + 2.5f);
        }

        static readonly string[] IdleNames = { "breath", "breathe", "idle", "stand", "still" };

        /// <summary>Engine.DefaultTexture: what a mesh slot without any texture is drawn with.</summary>
        public const string DefaultMeshTexture = "Engine.DefaultTexture";

        /// <summary>Materials of a mesh instance, one per submesh, with the slot rule of <see cref="SlotTexture"/>.</summary>
        public static Material[] BuildMeshMaterials(GameContentSource src, MeshAsset asset, string[] multiSkins, string skin, uint styleFlags, LevelStats stats = null,
                                                    HashSet<string> maskedBsp = null)
        {
            var m = asset.Data.Lod;
            var mats = new Material[asset.SubmeshMaterial.Length];
            for (int s = 0; s < mats.Length; s++)
            {
                int mi = asset.SubmeshMaterial[s];
                var mm = mi < m.Materials.Length ? m.Materials[mi] : default;
                string path = SlotTexture(m.Textures, mm.TextureIndex, multiSkins, skin);
                uint slotFlags = mm.PolyFlags;
                // H3.5, HP3 (UE2): an actor Skins entry is a material (Shader, FinalBlend …), reduced like the mesh's own slots
                // (MeshFactory.ResolveUe2Materials: its bitmap and blend). USkeletalMeshInstance::GetMaterial takes
                // Owner.Skins[i] before the mesh's material i.
                if (src.Game.Game == GameId.HP3 && multiSkins != null && mm.TextureIndex >= 0 && mm.TextureIndex < 8 && multiSkins[mm.TextureIndex] != null)
                {
                    Ue2MaterialInfo info;
                    lock (src.Sync) info = Ue2Materials.Resolve(src.Game.Packages, path);
                    if (info != null) { path = info.Texture; slotFlags = MeshFactory.Ue2PolyFlags(info); }
                }
                // A slot with no texture, no MultiSkins and no Skin (Lev2_Inc_A's GreenhouseHPlant1Mesh slot 1) is drawn
                // with the engine's default texture (UMesh::GetTexture → GetDefaultTexture: Engine.DefaultTexture, a grey-green
                // pattern in HP1) — **uncertain** (stock UE1 behaviour, not traced in Render.dll); ours drew the checker.
                path ??= DefaultMeshTexture;
                TextureAsset tex = null;
                if (path != null)
                {
                    try { tex = src.Textures.Get(path, MaterialLibrary.UploadMasked(slotFlags | styleFlags, maskedBsp != null && maskedBsp.Contains(path))); }
                    catch (Exception ex) { stats?.Problems.Add($"texture {path}: {ex.Message}"); }
                }
                mats[s] = MaterialLibrary.Get(tex, slotFlags | styleFlags, SurfaceKind.Mesh,
                                              sourceTag: src.Game.Game == GameId.HP1 ? null : src.Game.Game.ToString());
                if (tex == null) mats[s].SetTexture("_MainTex", src.Textures.Missing);
            }
            return mats;
        }

        static readonly Dictionary<int, UnityEngine.Mesh> _quads = new Dictionary<int, UnityEngine.Mesh>();

        static UnityEngine.Mesh Quad()
        {
            if (_quads.TryGetValue(0, out var q) && q != null) return q;
            q = new UnityEngine.Mesh { name = "HPRemake sprite quad" };
            // Texture row 0 is V 0 (uploaded top row first), so the top of the sprite takes V 0.
            q.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            q.uv = new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) };
            q.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            q.bounds = new Bounds(Vector3.zero, Vector3.one * 2);
            _quads[0] = q;
            return q;
        }

        /// <summary>
        /// Sprite of Texture.USize × DrawScale by VSize × DrawScale world units (URender::DrawActorSprite; size rule
        /// **uncertain**, not traced in Render.dll yet), style blend as for meshes.
        /// </summary>
        /// <summary>
        /// A sprite for an actor the simulation spawned (M4.0: e.g. the spell lesson's HPBase.SpellBlackboard, a
        /// STY_Modulated sprite in front of the camera that darkens and tints the room), same rules as placed sprites.
        /// Returns the quad (child of <paramref name="parent"/>), null when the texture is missing.
        /// </summary>
        public static GameObject BuildSpawnedSprite(GameContentSource src, Transform parent, string texture, byte style, float drawScale)
        {
            if (src == null || string.IsNullOrEmpty(texture)) return null;
            uint flags = StyleFlags(style, true);
            var d = src.Textures.DecodeAsync(texture).Result;
            if (d != null) flags |= d.PolyFlags & (PF.Masked | PF.Translucent | PF.Modulated);
            var tex = src.Textures.Get(texture, MaterialLibrary.UploadMasked(flags, false));
            if (tex == null) return null;
            var q = new GameObject("Sprite");
            q.transform.SetParent(parent, false);
            q.transform.rotation = Quaternion.identity;
            float ds = drawScale > 0 ? drawScale : 1f;
            q.transform.localScale = new Vector3(tex.Data.Width * ds * UnrealSpace.UnitScale, tex.Data.Height * ds * UnrealSpace.UnitScale, 1);
            q.AddComponent<MeshFilter>().sharedMesh = Quad();
            var mr = q.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MaterialLibrary.Get(tex, flags, SurfaceKind.Sprite);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            return q;
        }

        static void BuildSprite(GameContentSource src, GameObject go, ParsedActor pa, SurfaceKind kind, HashSet<string> maskedBsp, LevelStats stats)
        {
            uint flags = kind == SurfaceKind.Gizmo ? PF.Masked : StyleFlags(pa.Props.Style, true);
            // Sprites draw with the texture's own PolyFlags OR'ed in (Render.dll thunk_FUN_10b15030:
            // flags = Texture->PolyFlags | flags — taken to be the sprite path, **uncertain**), so a bMasked sprite is cut out.
            if (kind == SurfaceKind.Sprite)
            {
                var d = src.Textures.DecodeAsync(pa.Texture).Result;
                if (d != null) flags |= d.PolyFlags & (PF.Masked | PF.Translucent | PF.Modulated);
            }
            // Editor icons are always cut out (they are not part of the game's look).
            var tex = src.Textures.Get(pa.Texture, kind == SurfaceKind.Gizmo ? true : MaterialLibrary.UploadMasked(flags, maskedBsp != null && maskedBsp.Contains(pa.Texture)));
            if (tex == null) return;
            var q = new GameObject(kind == SurfaceKind.Gizmo ? "Icon" : "Sprite");
            q.transform.SetParent(go.transform, false);
            q.transform.rotation = Quaternion.identity;
            float ds = kind == SurfaceKind.Gizmo ? 1f : pa.Props.DrawScale;
            q.transform.localScale = new Vector3(tex.Data.Width * ds * UnrealSpace.UnitScale, tex.Data.Height * ds * UnrealSpace.UnitScale, 1);
            q.AddComponent<MeshFilter>().sharedMesh = Quad();
            var mr = q.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MaterialLibrary.Get(tex, flags, kind);
            mr.shadowCastingMode = ShadowCastingMode.Off;
            if (kind == SurfaceKind.Sprite) stats.SpriteActors++;
        }
    }
}
