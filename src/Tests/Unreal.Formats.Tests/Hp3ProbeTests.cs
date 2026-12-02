using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Meshes;
using Unreal.Formats.Textures;
using Xunit.Abstractions;
namespace Unreal.Formats.Tests;
public class Hp3ProbeTests
{
    readonly ITestOutputHelper _o;
    public Hp3ProbeTests(ITestOutputHelper o) { _o = o; }

    string Tex(GameData game, string path)
    {
        if (path == null) return "-";
        if (!game.Packages.Resolve(path, null, out var p, out var e)) return "unresolved";
        try { var t = Texture.Read(p, e); return $"{t.Format} {t.USize}x{t.VSize} mips{t.Mips.Count} masked{t.Masked} alpha{t.AlphaTexture} comp{t.HasComp}:{t.CompFormat}"; } catch (Exception ex) { return "err " + ex.Message; }
    }

    [SkippableFact]
    public void ProbeLevelMaterials()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var set = game.Packages;
        var pkg = set.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        var map = LevelMap.Load(pkg);
        var seen = new SortedDictionary<string, string>();
        void Add(string path, Func<Ue2MaterialInfo> f, string where)
        {
            if (path == null || seen.ContainsKey(path)) return;
            var mi = f();
            seen[path] = $"{where} {mi?.Texture} {mi?.Blend} {(mi?.TwoSided == true ? "2s" : "")} [{mi?.Chain}] {Tex(game, mi?.Texture)}";
        }
        foreach (var s in map.MainModel.Sections)
            if (s.Material != 0) { int r = s.Material; Add(LevelMap.RefPathOf(pkg, r), () => Ue2Materials.Resolve(set, pkg, r), "bsp"); }
        foreach (var a in map.Actors)
        {
            if (a.Properties == null) continue;
            int mref = a.Properties.GetObject("StaticMesh");
            if (mref == 0 || !set.Resolve(pkg, mref, out var mp, out var me) || me.ClassName != "StaticMesh") continue;
            var props = ObjectReader.ReadObject(mp, me, out _);
            var t = props.Find("Materials");
            if (t == null) continue;
            var rr = props.ValueReader(t);
            int n = rr.Index();
            for (int i = 0; i < n && rr.Remaining > 0; i++)
            {
                var el = ObjectReader.ReadProperties(mp, rr);
                int m = el.GetObject("Material");
                if (m == 0) continue;
                var path = LevelMap.RefPathOf(mp, m);
                Add(path, () => Ue2Materials.Resolve(set, path), "sm:" + me.Name);
            }
        }
        foreach (var kv in seen) _o.WriteLine($"MAT {kv.Key} => {kv.Value}");
    }

    [SkippableFact]
    public void Probe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var tp in Environment.GetEnvironmentVariable("PROBE_TEX")?.Split(",") ?? new[] { "HPCharTextures.PrincipalCharactersv2.HP3Hermione_HairA", "HPCharTextures.PrincipalCharactersv2.HP3Ron_HairA", "HPCharTextures.PrincipalCharactersv2.HP3Harry_hairA", "HPCharTextures.PrincipalCharactersv2.HP3Hermione_Cloak", "HP3_HogwartsExpress.Construction.HogExpressCarWindow1_SM", "HP3_HogwartsExpress.Walls.HogExpressGlass", "HP3_Skybox.HogwartsExpress.IntroSunset512FR", "HP3_Adv1Express.SkyBox.IntroSunsetUp4" })
        {
            Assert.True(game.Packages.Resolve(tp, null, out var tpk, out var te));
            var t = Texture.Read(tpk, te);
            var mm = t.Mips[0];
            var rgba = TextureDecoder.Decode(t.Format, mm.Source, mm.DataOffset, mm.DataLength, mm.USize, mm.VSize, t.LoadPalette(game.Packages)?.Rgba);
            PngWriter.WriteRgba(Path.Combine(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.GetTempPath(), te.Name + ".png"), mm.USize, mm.VSize, rgba);
            long a0 = 0; for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] < 128) a0++;
            _o.WriteLine($"{tp}: {t.Format} alpha<128 {a0 * 100 / (rgba.Length / 4)}%");
        }
        var pkg = game.Packages.Get("HPCharacters_32");
        foreach (var n in new[] { "harry", "Ron", "Hermione", "Lupin" })
        {
            var m = Ue2SkeletalMeshReader.Read(pkg, pkg.FindExport(n, "SkeletalMesh"));
            for (int i = 0; i < m.Textures.Length; i++)
            {
                var mi = Ue2Materials.Resolve(game.Packages, m.Textures[i]);
                _o.WriteLine($"{n}[{i}] {mi} [{mi?.Chain}] tex {Tex(game, mi?.Texture)}");
            }
            for (int k = 0; k < m.Materials.Length; k++)
            {
                int faces = 0; float y = 0, minY = 1e9f, maxY = -1e9f, z = 0;
                foreach (var f in m.Faces) if (f.MaterialIndex == k)
                    {
                        faces++;
                        var pt = m.Points[m.Wedges[f.W0].VertexIndex];
                        y += pt.Y; z += pt.Z; minY = Math.Min(minY, pt.Y); maxY = Math.Max(maxY, pt.Y);
                    }
                _o.WriteLine($"   {n} mat {k} tex {m.Materials[k].TextureIndex} flags {m.Materials[k].PolyFlags:x} faces {faces} meanY {(faces > 0 ? y / faces : 0):0} Y {minY:0}..{maxY:0} meanZ {(faces > 0 ? z / faces : 0):0}");
            }
        }
    }

    /// <summary>H3.3 probe: TerrainInfo actors of a map — tags, native data, layer textures.</summary>
    [SkippableFact]
    public void ProbeTerrain()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        foreach (var e in pkg.Exports)
        {
            if (e.ClassName != "TerrainInfo") continue;
            var t = TerrainInfoData.Read(pkg, e);
            _o.WriteLine($"{e.Name}: sectors {t.Sectors.Length} {t.SectorsX}x{t.SectorsY} verts {t.Vertices.Length} hm {t.HeightmapX}x{t.HeightmapY} normals {t.FaceNormals.Length} colors {t.VertexColors.Length} left {t.Leftover}");
            var g = Ue2TerrainGeometry.Build(game.Packages, pkg, e);
            _o.WriteLine($"  geometry: base tris {g.BaseTriangles.Length / 3} layers {g.Layers.Count} deco-paint skipped {g.SkippedDecoPaintLayers} problems {string.Join("; ", g.Problems)} color0 {g.Colors[0]:X8} color mid {g.Colors[g.Colors.Length / 2]:X8}");
            foreach (var l in g.Layers)
            {
                int i0 = g.HX * 10 + 10;
                _o.WriteLine($"  layer {l.Index} {l.Material} tris {l.Triangles.Length / 3} uv0 ({l.U[i0]:0.000},{l.V[i0]:0.000}) dX ({l.U[i0 + 1] - l.U[i0]:0.000},{l.V[i0 + 1] - l.V[i0]:0.000}) dY ({l.U[i0 + g.HX] - l.U[i0]:0.000},{l.V[i0 + g.HX] - l.V[i0]:0.000}) alpha min {l.VertexAlpha.Min()} max {l.VertexAlpha.Max()} avg {l.VertexAlpha.Average(b => (double)b):0}");
            }
            _o.WriteLine($"  ToWorld {string.Join(",", t.ToWorld)}");
            _o.WriteLine($"  ToHeightmap {string.Join(",", t.ToHeightmap)}");
            _o.WriteLine($"  v0 {t.Vertices[0].X},{t.Vertices[0].Y},{t.Vertices[0].Z} v1 {t.Vertices[1].X},{t.Vertices[1].Y},{t.Vertices[1].Z} vlast {t.Vertices[^1].X},{t.Vertices[^1].Y},{t.Vertices[^1].Z}");
            foreach (var tag in t.Properties.Tags)
            {
                string v = tag.Type switch
                {
                    PropertyType.Object => LevelMap.RefPathOf(pkg, t.Properties.ValueReader(tag).Index()),
                    PropertyType.Float => t.Properties.ValueReader(tag).F32().ToString(),
                    PropertyType.Int => t.Properties.ValueReader(tag).I32().ToString(),
                    PropertyType.Byte => t.Properties.ValueReader(tag).U8().ToString(),
                    PropertyType.Bool => tag.BoolValue.ToString(),
                    _ => ""
                };
                _o.WriteLine($"  {tag} {v}");
                if (tag.Type == PropertyType.Struct && tag.StructName == "TerrainLayer")
                {
                    var el = ObjectReader.ReadProperties(pkg, t.Properties.ValueReader(tag));
                    foreach (var lt in el.Tags)
                    {
                        string lv = lt.Type switch
                        {
                            PropertyType.Object => LevelMap.RefPathOf(pkg, el.ValueReader(lt).Index()),
                            PropertyType.Float => el.ValueReader(lt).F32().ToString(),
                            PropertyType.Int => el.ValueReader(lt).I32().ToString(),
                            PropertyType.Byte => el.ValueReader(lt).U8().ToString(),
                            PropertyType.Bool => lt.BoolValue.ToString(),
                            _ => ""
                        };
                        if (lt.Type == PropertyType.Object) lv += " " + Tex(game, lv);
                        _o.WriteLine($"     {lt} {lv}");
                    }
                }
                else if (tag.Type == PropertyType.Object) _o.WriteLine($"     {Tex(game, v)}");
            }
        }
    }

    /// <summary>H3.3 part 6: the HUD's fonts and textures (HGame ink fonts, HP3_Menu.A_HUD) — UE2 UFont layout check.</summary>
    [SkippableFact]
    public void ProbeHudAssets()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in new[] { "HGame.HPBigInkFont", "HGame.HPMedInkFont", "kwGame.HugeInkFont" })
        {
            if (!game.Packages.Resolve(path, null, out var p, out var e)) { _o.WriteLine($"{path}: unresolved"); continue; }
            _o.WriteLine($"{path}: pkg v{p.Version}/{p.Licensee} class {e.ClassName} size {e.SerialSize}");
            var props = ObjectReader.ReadObject(p, e, out var r);
            _o.WriteLine($"  remaining {r.Remaining}");
            var bytes = new List<string>();
            for (int i = 0; i < 96 && r.Remaining > 0; i++) bytes.Add(r.U8().ToString("x2"));
            _o.WriteLine("  " + string.Join(" ", bytes));
            try { _o.WriteLine("  read: " + Font.Read(p, e)); } catch (Exception ex) { _o.WriteLine("  read error: " + ex.Message); }
        }
        foreach (var t in new[] { "HP3_Menu.A_HUD.A_Beans_HUD", "HP3_Menu.A_HUD.A_Health_HP", "HP3_Menu.A_HUD.A_Health_HeroEmpty", "HP3_Menu.A_HUD.A_Health_MBOM", "HP3_Menu.A_HUD.A_Health_BossEmpty", "HP3_Menu.A_HUD.A_Health_1Glow" })
            _o.WriteLine($"{t}: {Tex(game, t)}");
    }
    [SkippableFact]
    public void ProbeEmitters()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_OBJ") ?? "HGame.AloFlyEmitter.SpriteEmitter11").Split(','))
        {
            Assert.True(game.Packages.Resolve(path, null, out var p, out var e), path);
            var props = ObjectReader.ReadObject(p, e, out _);
            _o.WriteLine($"== {path} ({e.ClassName})");
            foreach (var tg in props.Tags)
            {
                string v = tg.Type switch
                {
                    PropertyType.Int => props.GetInt(tg.Name, 0, tg.ArrayIndex).ToString(),
                    PropertyType.Float => props.GetFloat(tg.Name, 0, tg.ArrayIndex).ToString("0.###"),
                    PropertyType.Bool => tg.BoolValue.ToString(),
                    PropertyType.Byte => props.GetByte(tg.Name, 0, tg.ArrayIndex).ToString(),
                    PropertyType.Name => props.GetName(tg.Name, null, tg.ArrayIndex),
                    PropertyType.Object => LevelMap.RefPathOf(p, props.GetObject(tg.Name, tg.ArrayIndex)),
                    _ => BitConverter.ToString(props.GetRaw(tg.Name, tg.ArrayIndex) ?? Array.Empty<byte>()),
                };
                _o.WriteLine($"  {tg} = {v}");
            }
        }
    }

    [SkippableFact]
    public void ProbeEmitterClasses()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var reg = Unreal.Formats.Script.ClassRegistry.Load(game);
        foreach (var c in (Environment.GetEnvironmentVariable("PROBE_CLS") ?? "AloFlyEmitter,WandEmitter,HitComboEmitter,SpellHitWallEmitter,SpellFlyEmitter,RictusempraFlyEmitter").Split(','))
            foreach (var d in Unreal.Formats.Particles.Ue2EmitterReader.ForClass(reg, c))
                _o.WriteLine($"{c}: {d} size {d.StartSizeRange.X.Min}..{d.StartSizeRange.X.Max} vel {d.StartVelocityRange.X.Min}..{d.StartVelocityRange.X.Max} colors {d.ColorScale.Count} sizes {d.SizeScale.Count} useSize {d.UseSizeScale} fadeOut {d.FadeOut}@{d.FadeOutStartTime} coord {d.CoordinateSystem}");
    }

    [SkippableFact]
    public void ProbeSky()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_GroundsDADA");
        var map = LevelMap.Load(pkg);
        var m = map.MainModel;
        var bySect = new Dictionary<string, int>();
        foreach (var s in m.Sections)
        {
            string mat = s.Material != 0 ? LevelMap.RefPathOf(pkg, s.Material) : "-";
            string k = $"flags {s.PolyFlags:X8} {(((s.PolyFlags & 0x80) != 0) ? "BACKDROP " : "")}{mat}";
            bySect[k] = bySect.TryGetValue(k, out var n) ? n + 1 : 1;
        }
        foreach (var kv in bySect.Take(80)) _o.WriteLine($"SECT {kv.Key} x{kv.Value}");
        foreach (var s in m.Sections) { string mat = s.Material != 0 ? LevelMap.RefPathOf(pkg, s.Material) : "-"; if (!mat.Contains("Sky")) continue; float x0=1e9f,y0=1e9f,z0=1e9f,x1=-1e9f,y1=-1e9f,z1=-1e9f; foreach (var v in s.Vertices) { x0=Math.Min(x0,v.Position.X); y0=Math.Min(y0,v.Position.Y); z0=Math.Min(z0,v.Position.Z); x1=Math.Max(x1,v.Position.X); y1=Math.Max(y1,v.Position.Y); z1=Math.Max(z1,v.Position.Z);} _o.WriteLine($"SKYSECT {mat} flags {s.PolyFlags:X} box ({x0:0},{y0:0},{z0:0})..({x1:0},{y1:0},{z1:0}) verts {s.Vertices.Length}"); }
        var surfFlags = new Dictionary<string, int>(); foreach (var n in m.Nodes) { if (n.iSection < 0 || n.iSection >= m.Sections.Length || n.iSurf < 0) continue; var sec = m.Sections[n.iSection]; string mat = sec.Material != 0 ? LevelMap.RefPathOf(pkg, sec.Material) : "-"; if (!mat.Contains("Sky")) continue; string k = $"{mat} surf {m.Surfs[n.iSurf].PolyFlags:X8}"; surfFlags[k] = surfFlags.TryGetValue(k, out var c) ? c + 1 : 1; } foreach (var kv in surfFlags) _o.WriteLine($"SKYSURF {kv.Key} x{kv.Value}");
        _o.WriteLine($"sections {m.Sections.Length}, zones {m.Zones.Length}, surfs {m.Surfs.Length}, backdrop surfs {m.Surfs.Count(s => (s.PolyFlags & 0x80) != 0)}");
        foreach (var a in map.Actors)
        {
            if (a.Properties == null) continue;
            string cls = a.Export.ClassName;
            if (cls.Contains("Sky") || cls.Contains("Zone"))
            {
                a.Properties.TryGetVector("Location", out var x, out var y, out var z);
                int sz = a.Properties.GetObject("SkyZone");
                _o.WriteLine($"ZONE {a.Name} {cls} at ({x:0},{y:0},{z:0}) hi {a.Properties.GetBool("bHighDetail")} skyzone {(sz != 0 ? LevelMap.RefPathOf(pkg, sz) : "-")} fog {a.Properties.GetBool("bDistanceFog")}");
            }
        }
        // H3.5: every actor near the SkyZoneInfo (or PROBE_TAG's actors) with its simple properties.
        var sky = map.Actors.FirstOrDefault(a => a.Properties != null && a.Export.ClassName == "SkyZoneInfo");
        float sx = 0, sy = 0, sz0 = 0;
        sky?.Properties.TryGetVector("Location", out sx, out sy, out sz0);
        string probeTag = Environment.GetEnvironmentVariable("PROBE_TAG");
        if (probeTag != null)
        {
            var tagged = map.Actors.FirstOrDefault(a => a.Properties != null && (a.Properties.GetName("Tag") ?? "").StartsWith(probeTag, StringComparison.OrdinalIgnoreCase));
            if (tagged == null) { _o.WriteLine("no actor tagged " + probeTag); return; }
            tagged.Properties.TryGetVector("Location", out sx, out sy, out sz0);
        }
        foreach (var a in map.Actors)
        {
            if (a.Properties == null || !a.Properties.TryGetVector("Location", out var x, out var y, out var z)) continue;
            float rad = float.TryParse(Environment.GetEnvironmentVariable("PROBE_R"), out var pr) ? pr : 1200f;
            var names = Environment.GetEnvironmentVariable("PROBE_NAMES");
            if (names != null) { if (Array.IndexOf(names.Split(","), a.Name) < 0) continue; }
            else if (Math.Abs(x - sx) > rad || Math.Abs(y - sy) > rad || Math.Abs(z - sz0) > rad) continue;
            var sb = new System.Text.StringBuilder();
            foreach (var t in a.Properties.Tags)
            {
                string v = t.Type switch
                {
                    PropertyType.Bool => t.BoolValue.ToString(),
                    PropertyType.Byte => a.Properties.GetByte(t.Name, 0, t.ArrayIndex).ToString(),
                    PropertyType.Int => a.Properties.GetInt(t.Name, 0, t.ArrayIndex).ToString(),
                    PropertyType.Float => a.Properties.GetFloat(t.Name, 0, t.ArrayIndex).ToString("0.###"),
                    PropertyType.Object => a.Properties.GetObject(t.Name, t.ArrayIndex) is int o && o != 0 ? LevelMap.RefPathOf(pkg, o) : "None",
                    PropertyType.Name => a.Properties.GetName(t.Name, null, t.ArrayIndex),
                    _ => t.StructName ?? t.Type.ToString(),
                };
                sb.Append($" {t.Name}{(t.ArrayIndex > 0 ? $"[{t.ArrayIndex}]" : "")}={v}");
            }
            _o.WriteLine($"NEAR {a.Name} {a.Export.ClassName} ({x:0},{y:0},{z:0}):{sb}");
            int ir = a.Properties.GetObject("StaticMeshInstance");
            if (ir > 0)
            {
                var inst = StaticMeshInstance.Read(pkg, pkg.Export(ir));
                var cs = inst.Colors;
                if (cs.Length > 0)
                    _o.WriteLine($"  INST colors {cs.Length} first {cs[0]:X8} min-b {cs.Min(c => c & 0xff)} max-b {cs.Max(c => c & 0xff)} max-r {cs.Max(c => (c >> 16) & 0xff)}");
            }
        }
    }

    [SkippableFact]
    public void ProbeWand()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HPCharacters");
        var e = pkg.FindExport("HarrysWand", "SkeletalMesh");
        _o.WriteLine($"wand export {e}");
        var m = Ue2SkeletalMeshReader.Read(pkg, e);
        _o.WriteLine($"wand bones {string.Join(",", m.RefSkeleton.Select(b => b.Name))} points {m.Points.Length} scale {m.Scale.X},{m.Scale.Y},{m.Scale.Z} tex {m.Textures.Length}");
        float minx = float.MaxValue, maxx = float.MinValue; foreach (var p in m.Points) { minx = Math.Min(minx, p.X); maxx = Math.Max(maxx, p.X); }
        _o.WriteLine($"wand x range {minx}..{maxx}");
        var h = Ue2SkeletalMeshReader.Read(game.Packages.Get("HPCharacters_32"), game.Packages.Get("HPCharacters_32").FindExport("harry", "SkeletalMesh"));
        _o.WriteLine($"harry bones {string.Join(",", h.RefSkeleton.Select(b => b.Name))}");
        // H3.5: root bone of the reference pose and of the default animation's Idle (Lupin drawn too high).
        foreach (var path in new[] { "HPCharacters_32.harry", "HPCharacters_32.Lupin", "HPCharacters_32.GenMale" })
        {
            var parts = path.Split('.');
            var gp = game.Packages.Get(parts[0]);
            var gm = Ue2SkeletalMeshReader.Read(gp, gp.FindExport(parts[1], "SkeletalMesh"));
            var anim = MeshAssets.FindAnimation(game.Packages, gp, gm, out _, out string apath);
            var rb = gm.RefSkeleton[0];
            string idle = "-";
            if (anim != null)
            {
                for (int i = 0; i < anim.AnimSeqs.Count && i < anim.Moves.Length; i++)
                {
                    if (!string.Equals(anim.AnimSeqs[i].Name, "Idle", StringComparison.OrdinalIgnoreCase)) continue;
                    var tr = anim.Moves[i].AnimTracks.Length > 0 ? anim.Moves[i].AnimTracks[0] : null;
                    if (tr != null && tr.KeyPos.Length > 0) idle = $"{tr.KeyPos[0].X:0.0},{tr.KeyPos[0].Y:0.0},{tr.KeyPos[0].Z:0.0}";
                }
                _o.WriteLine($"{path}: anim {apath} refbones0 {(anim.RefBones.Length > 0 ? anim.RefBones[0].Name : "-")} seqs {anim.AnimSeqs.Count}");
            }
            _o.WriteLine($"{path}: root {rb.Name} pos {rb.Position.X:0.0},{rb.Position.Y:0.0},{rb.Position.Z:0.0} idle root key0 {idle} bone1 {gm.RefSkeleton[1].Name} {gm.RefSkeleton[1].Position.X:0.0},{gm.RefSkeleton[1].Position.Y:0.0},{gm.RefSkeleton[1].Position.Z:0.0}");
        }
        // H3.5: the generic students' body and hair meshes (HGame.HPGenericStudent.default.BodyMeshArray / *HairMeshArray).
        foreach (var path in new[] { "HPCharacters_32.harry", "HPCharacters_32.Lupin", "HPCharacters_32.Ron", "HPCharacters_32.GenMale","HPCharacters_32.GenFemale", "HPCharacters_32.GenMalePrefect", "HPCharacters_32.GenFemPrefect", "HPCharacters.GenMaleHair01", "HPCharacters.GenFemHair02" })
        {
            var parts = path.Split('.');
            var gp = game.Packages.Get(parts[0]);
            var ge = gp.FindExport(parts[1], "SkeletalMesh");
            if (ge == null) { _o.WriteLine($"{path}: not found"); continue; }
            var gm = Ue2SkeletalMeshReader.Read(gp, ge);
            _o.WriteLine($"{path}: bones {gm.RefSkeleton.Length} [{string.Join(",", gm.RefSkeleton.Take(4).Select(b => b.Name))}] textures {gm.Textures.Length} [{string.Join(", ", gm.Textures)}] materials [{string.Join(",", gm.Materials.Select(x => x.TextureIndex))}] points {gm.Points.Length} origin {gm.Origin.X},{gm.Origin.Y},{gm.Origin.Z} scale {gm.Scale.X},{gm.Scale.Y},{gm.Scale.Z} rot {gm.RotOrigin.Pitch},{gm.RotOrigin.Yaw},{gm.RotOrigin.Roll} box {gm.BoundingBox.Min.X:0.0},{gm.BoundingBox.Min.Y:0.0},{gm.BoundingBox.Min.Z:0.0}..{gm.BoundingBox.Max.X:0.0},{gm.BoundingBox.Max.Y:0.0},{gm.BoundingBox.Max.Z:0.0} zrange {gm.Points.Min(q => q.Z)}..{gm.Points.Max(q => q.Z)} xrange {gm.Points.Min(q => q.X)}..{gm.Points.Max(q => q.X)}");
        }
    }
    [SkippableFact]
    public void ProbeSkinnedRange()
    {
        // hp3polish T24: the skinned vertex ranges of PROBE_SKEL's sequence PROBE_SEQ at its end, per bone (mesh space).
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var path = Environment.GetEnvironmentVariable("PROBE_SKEL") ?? "HProps.CratesFalling";
        var parts = path.Split('.');
        var gp = game.Packages.Get(parts[0]);
        var ge = gp.FindExport(parts[1], "SkeletalMesh");
        var mm = Ue2SkeletalMeshReader.Read(gp, ge, out _);
        var an = Ue2MeshAnimationReader.Read(gp, gp.FindExport(parts[1], "MeshAnimation"));
        var ev = new PoseEvaluator(mm, an);
        _o.WriteLine($"origin {mm.Origin.X},{mm.Origin.Y},{mm.Origin.Z} rot {mm.RotOrigin.Pitch},{mm.RotOrigin.Yaw},{mm.RotOrigin.Roll} scale {mm.Scale.X},{mm.Scale.Y},{mm.Scale.Z}");
        foreach (var seqName in new[] { (string)null, Environment.GetEnvironmentVariable("PROBE_SEQ") ?? "Tumble" })
        {
            BoneTransform[] local;
            if (seqName == null) local = SkeletalPose.BindLocal(mm);
            else
            {
                int si = an.AnimSeqs.FindIndex(s => string.Equals(s.Name, seqName, StringComparison.OrdinalIgnoreCase));
                if (si < 0) { _o.WriteLine(seqName + " missing"); continue; }
                float tt = an.Moves[si].TrackTime * float.Parse(Environment.GetEnvironmentVariable("PROBE_T") ?? "0.999", System.Globalization.CultureInfo.InvariantCulture); _o.WriteLine($"track time {an.Moves[si].TrackTime} keys {an.Moves[si].AnimTracks[0].KeyQuat.Length} rate {an.AnimSeqs[si].Rate} frames {an.AnimSeqs[si].NumFrames}");
                local = Enumerable.Range(0, mm.RefSkeleton.Length).Select(b => ev.SampleBoneLocal(si, b, tt)).ToArray();
            }
            if (seqName != null) { int si2 = an.AnimSeqs.FindIndex(s => string.Equals(s.Name, seqName, StringComparison.OrdinalIgnoreCase)); var mv = an.Moves[si2]; for (int b = 0; b < mv.AnimTracks.Length; b++) { var tr = mv.AnimTracks[b]; _o.WriteLine($"   track {b}: quat keys {tr.KeyQuat.Length} pos keys {tr.KeyPos.Length} times {tr.KeyTime.Length} [{string.Join(",", tr.KeyTime.Take(3))} .. {string.Join(",", tr.KeyTime.Skip(Math.Max(0, tr.KeyTime.Length - 2)))}] first pos {(tr.KeyPos.Length > 0 ? tr.KeyPos[0].ToString() : "-")} last pos {(tr.KeyPos.Length > 0 ? tr.KeyPos[^1].ToString() : "-")} last q {(tr.KeyQuat.Length > 0 ? tr.KeyQuat[^1].ToString() : "-")}"); } }
            var glob = SkeletalPose.ToGlobal(mm, local);
            var pts = SkeletalPose.Skin(mm, glob);
            _o.WriteLine($"{seqName ?? "bind"}: x {pts.Min(p => p.X):0}..{pts.Max(p => p.X):0} y {pts.Min(p => p.Y):0}..{pts.Max(p => p.Y):0} z {pts.Min(p => p.Z):0}..{pts.Max(p => p.Z):0}");
            foreach (var grp in Enumerable.Range(0, pts.Length).GroupBy(i => { var inf = mm.InfluencesPerPoint()[i]; return inf == null || inf.Count == 0 ? -1 : inf.OrderByDescending(f => f.Weight).First().Bone; })) _o.WriteLine($"   centroid bone {grp.Key}: {grp.Average(i => pts[i].X):0.0},{grp.Average(i => pts[i].Y):0.0},{grp.Average(i => pts[i].Z):0.0} n {grp.Count()}");
            for (int b = 0; b < glob.Length; b++) _o.WriteLine($"   bone {mm.RefSkeleton[b].Name} at {glob[b].Translation.X:0},{glob[b].Translation.Y:0},{glob[b].Translation.Z:0}");
        }
    }

    [SkippableFact]
    public void ProbeSkelMeshes()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_SKEL") ?? "HProps.gargoyle").Split(','))
        {
            var parts = path.Split('.');
            var gp = game.Packages.Get(parts[0]);
            var ge = gp.FindExport(parts[1], "SkeletalMesh");
            if (ge == null) { _o.WriteLine($"{path}: not found"); continue; }
            var gm = Ue2SkeletalMeshReader.Read(gp, ge);
            _o.WriteLine($"{path}: bones {gm.RefSkeleton.Length} [{string.Join(",", gm.RefSkeleton.Take(3).Select(b => b.Name + " q" + b.Orientation))}] origin {gm.Origin.X},{gm.Origin.Y},{gm.Origin.Z} scale {gm.Scale.X},{gm.Scale.Y},{gm.Scale.Z} rot {gm.RotOrigin.Pitch},{gm.RotOrigin.Yaw},{gm.RotOrigin.Roll} xrange {gm.Points.Min(q => q.X)}..{gm.Points.Max(q => q.X)} yrange {gm.Points.Min(q => q.Y)}..{gm.Points.Max(q => q.Y)} zrange {gm.Points.Min(q => q.Z)}..{gm.Points.Max(q => q.Z)}");
            var m2 = Ue2SkeletalMeshReader.Read(gp, ge, out _);
            float conjAll = SkeletalPose.BindPoseError(m2);
            var rq = m2.RefSkeleton[0].Orientation; m2.RefSkeleton[0].Orientation = rq.Conjugate;
            _o.WriteLine($"   bind error conj-all {conjAll:0.000}, root unconjugated {SkeletalPose.BindPoseError(m2):0.000}");
            var ae = gp.FindExport(parts[1], "MeshAnimation");
            if (ae == null) continue;
            var an = Ue2MeshAnimationReader.Read(gp, ae);
            var mm = Ue2SkeletalMeshReader.Read(gp, ge, out _);
            var ev = new PoseEvaluator(mm, an);
            _o.WriteLine($"   ref bones: {string.Join(" | ", mm.RefSkeleton.Select(b => $"{b.Name} p{b.ParentIndex} q{b.Orientation} pos {b.Position.X:0.0},{b.Position.Y:0.0},{b.Position.Z:0.0}"))}");
            _o.WriteLine($"   anim bones: {string.Join(" | ", an.RefBones.Select(b => $"{b.Name} p{b.ParentIndex}"))}");
            foreach (var sq in an.AnimSeqs.Take(6))
            {
                int si = an.AnimSeqs.IndexOf(sq);
                var t = an.Moves[si].AnimTracks.Length > 0 ? an.Moves[si].AnimTracks[0] : null;
                var bl = ev.SampleBoneLocal(si, 0, 0f);
                var fw = bl.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(1, 0, 0));
                _o.WriteLine($"   seq {sq.Name}: root key0 {(t != null && t.KeyQuat.Length > 0 ? t.KeyQuat[0].ToString() : "-")} anim refbone0 {an.RefBones[0].Name}; evaluated root +X -> {fw.X:0.00},{fw.Y:0.00},{fw.Z:0.00}");
            }
            var bind = SkeletalPose.FromStored(mm.RefSkeleton[0].Orientation, mm.RefSkeleton[0].Position).Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(1, 0, 0));
            _o.WriteLine($"   bind root +X -> {bind.X:0.00},{bind.Y:0.00},{bind.Z:0.00}");
        }
    }
    [SkippableFact]
    public void ProbeRootRules()
    {
        // hp3crates T24: bind and animated poses of UE2 meshes with a rotated rest root under two root rules:
        // T18 (bind conj(R), keys conj(R)conj(R)k) and STORED (root real = the stored quaternion, bind and keys).
        // World z = −raw Y under RotOrigin (0, −16384, 16384).
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_SKEL") ?? "HProps.gargoyle,HProps.CratesFalling,HPCharacters.Buckbeak,HPCharacters.Spider,HPCharacters.BlackDog").Split(','))
        {
            var parts = path.Split('.');
            var gp = game.Packages.Get(parts[0]);
            var ge = gp.FindExport(parts[1], "SkeletalMesh");
            if (ge == null) { _o.WriteLine(path + " missing"); continue; }
            var mm = Ue2SkeletalMeshReader.Read(gp, ge, out _);
            var ae = gp.FindExport(parts[1], "MeshAnimation");
            var an = ae != null ? Ue2MeshAnimationReader.Read(gp, ae) : null;
            var ev = an != null ? new PoseEvaluator(mm, an) : null;
            var R = mm.RefSkeleton[0].Orientation;
            _o.WriteLine($"{path}: root stored {R} rot {mm.RotOrigin} bones {mm.RefSkeleton.Length}");
            void Show(string label, BoneTransform[] local)
            {
                var g = SkeletalPose.ToGlobal(mm, local);
                var pts = SkeletalPose.Skin(mm, g);
                int top = Enumerable.Range(0, g.Length).OrderBy(b => g[b].Translation.Y).First();
                int bot = Enumerable.Range(0, g.Length).OrderBy(b => g[b].Translation.Y).Last();
                var fw = g[0].Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0, 0, 1));
                _o.WriteLine($"   {label}: up(-rawY) {-pts.Max(p => p.Y):0}..{-pts.Min(p => p.Y):0} fwd(rawZ) {pts.Min(p => p.Z):0}..{pts.Max(p => p.Z):0} side(rawX) {pts.Min(p => p.X):0}..{pts.Max(p => p.X):0}; top bone {mm.RefSkeleton[top].Name}, bottom bone {mm.RefSkeleton[bot].Name}; root rawZ→ {fw.X:0.00},{fw.Y:0.00},{fw.Z:0.00}");
            }
            var bind = SkeletalPose.BindLocal(mm);
            Show("bind T18 (conj-all)", bind);
            var bx = (BoneTransform[])bind.Clone(); bx[0] = new BoneTransform(R, bx[0].Translation);
            Show("bind STORED root", bx);
            if (ev == null) continue;
            foreach (var sq in an.AnimSeqs.Take(3))
            {
                int si = an.AnimSeqs.IndexOf(sq);
                var l = ev.SampleLocal(si, 0f);
                Show($"{sq.Name}@0 T18", l);
                SkeletalPose.SampleTrack(an.Moves[si].AnimTracks[ev.AnimBoneOfMeshBone[0]], an.Moves[si].TrackTime, 0f, out var k, out _);
                var l2 = (BoneTransform[])l.Clone(); l2[0] = new BoneTransform(k, l2[0].Translation);
                Show($"{sq.Name}@0 STORED", l2);
            }
        }
    }

    [SkippableFact]
    public void ProbeRootRuleHeights()
    {
        // hp3crates T24: per sequence, the lowest / highest skinned vertex (along the mesh's up axis) over the sequence,
        // under the UE2 root rule (root stored = real, bind and keys) and the replaced T18 rule (bind conj(R), keys
        // conj(R)conj(R)k). A rule that is wrong for a rotated rest root drives grounded parts through the floor.
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_SKEL") ?? "HProps.CratesFalling,HProps.GoldTrunk,HProps.gargoyle,HPCharacters.Buckbeak,HPCharacters.Spider,HPCharacters.BlackDog").Split(','))
        {
            var parts = path.Split('.');
            var gp = game.Packages.Get(parts[0]);
            var ge = gp.FindExport(parts[1], "SkeletalMesh");
            var ae = gp.FindExport(parts[1], "MeshAnimation");
            if (ge == null || ae == null) { _o.WriteLine(path + " missing"); continue; }
            var mm = Ue2SkeletalMeshReader.Read(gp, ge, out _);
            var an = Ue2MeshAnimationReader.Read(gp, ae);
            var ev = new PoseEvaluator(mm, an);
            var R = mm.RefSkeleton[0].Orientation;
            var up = mm.RotOrigin.Roll == 16384 && mm.RotOrigin.Yaw == -16384 ? new Unreal.Formats.Meshes.Vec3(0, -1, 0) : new Unreal.Formats.Meshes.Vec3(0, 0, 1);
            float H(Unreal.Formats.Meshes.Vec3 v) => v.X * up.X + v.Y * up.Y + v.Z * up.Z;
            var bindNew = SkeletalPose.BindGlobal(mm);
            (float lo, float hi) Range(BoneTransform[] g, BoneTransform[] bind)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                var acc = new Unreal.Formats.Meshes.Vec3[mm.Points.Length];
                for (int b = 0; b < mm.BoneWeightIdx.Length; b++)
                    for (int k = mm.BoneWeightIdx[b].WeightIndex; k < mm.BoneWeightIdx[b].WeightIndex + mm.BoneWeightIdx[b].Number; k++)
                    {
                        var inf = mm.BoneWeights[k];
                        var pt = mm.Points[inf.PointIndex];
                        var l = bind[b].Rotation.Conjugate.Rotate(pt - bind[b].Translation);
                        acc[inf.PointIndex] += g[b].TransformPoint(l) * (inf.BoneWeight / 65535f);
                    }
                foreach (var v in acc) { lo = Math.Min(lo, H(v)); hi = Math.Max(hi, H(v)); }
                return (lo, hi);
            }
            // T18 rule: the root rotation replaced (about the root's position) in every global transform
            BoneTransform[] Old(BoneTransform[] gNew, Quat rootNew, Quat rootOld)
            {
                var d = rootOld * rootNew.Conjugate;
                var o = gNew[0].Translation;
                return gNew.Select(t => new BoneTransform(d * t.Rotation, o + d.Rotate(t.Translation - o))).ToArray();
            }
            var bindOld = Old(bindNew, R, R.Conjugate);
            var b0 = Range(bindNew, bindNew);
            _o.WriteLine($"{path}: rest root {R}, bind height {b0.lo:0}..{b0.hi:0}");
            foreach (var sq in an.AnimSeqs.Take(10))
            {
                int si = an.AnimSeqs.IndexOf(sq);
                float nlo = float.MaxValue, nhi = float.MinValue, olo = float.MaxValue, ohi = float.MinValue;
                for (int f = 0; f <= 16; f++)
                {
                    float t = an.Moves[si].TrackTime * f / 16f * 0.995f;
                    var loc = ev.SampleLocal(si, t);
                    var g = SkeletalPose.ToGlobal(mm, loc);
                    var rn = Range(g, bindNew);
                    var go = Old(g, loc[0].Rotation, R.Conjugate * R.Conjugate * loc[0].Rotation);
                    var ro = Range(go, bindOld);
                    nlo = Math.Min(nlo, rn.lo); nhi = Math.Max(nhi, rn.hi); olo = Math.Min(olo, ro.lo); ohi = Math.Max(ohi, ro.hi);
                }
                _o.WriteLine($"   {sq.Name,-16} UE2 rule {nlo,6:0}..{nhi,5:0}   T18 rule {olo,6:0}..{ohi,5:0}");
            }
        }
    }
}
