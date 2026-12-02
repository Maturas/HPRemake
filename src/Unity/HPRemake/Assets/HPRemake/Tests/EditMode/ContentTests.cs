using System.Linq;
using HPRemake.Content;
using NUnit.Framework;
using Unreal.Formats.Levels;
using UnityEngine;
using UTexture = Unreal.Formats.Textures.Texture;

namespace HPRemake.Tests
{
    /// <summary>
    /// Round trips through the factories and the level builder on the real HP1 data (skipped when HP1\ is absent),
    /// through the same code path the browser and the tour use.
    /// </summary>
    public sealed class ContentTests
    {
        static GameContentSource Src()
        {
            var s = GameContentSource.Shared;
            if (s == null) Assert.Ignore("HP1 data not present");
            return s;
        }

        [TearDown]
        public void Clear() => GameContentSource.Shared?.ClearUnityObjects();

        [Test]
        public void Texture_Round_Trip_Matches_The_Library_Decoder()
        {
            var src = Src();
            Assert.That(src.TryResolve("HarryPotter.Skins.skharryTex0", "Texture", out var pkg, out var e));
            var t = UTexture.Read(pkg, e);
            var lib = t.DecodeRgba(t.LoadPalette(src.Game.Packages));
            var a = src.Textures.Get("HarryPotter.Skins.skharryTex0");
            Assert.That(a.Texture.width, Is.EqualTo(256));
            Assert.That(a.Texture.height, Is.EqualTo(256));
            Assert.That(a.Texture.mipmapCount, Is.EqualTo(t.Mips.Count));
            Assert.That(a.Data.MipsRgba[0], Is.EqualTo(lib), "RGBA of mip 0 equals TextureDecoder (not masked)");
            Assert.That(a.Data.Indices.Length, Is.EqualTo(256 * 256));
        }

        [Test]
        public void Masked_Variant_Clears_Index_Zero()
        {
            var src = Src();
            // skharryTex2 (Harry's glasses): index 0 is the grey band (68,68,68), texture not bMasked.
            var plain = src.Textures.Get("HarryPotter.Skins.skharryTex2");
            var masked = src.Textures.Get("HarryPotter.Skins.skharryTex2", true);
            Assert.That(plain.MaskedUpload, Is.False);
            Assert.That(masked.MaskedUpload, Is.True);
            Assert.That(plain.Texture, Is.Not.SameAs(masked.Texture));
            Assert.That(plain.Data.Masked, Is.False, "texture bMasked");
            int i = System.Array.IndexOf(plain.Data.Indices, (byte)0);
            Assert.That(plain.Data.MipsRgba[0][i * 4 + 3], Is.EqualTo(255));
        }

        [Test]
        public void Sound_Round_Trip()
        {
            var src = Src();
            var entry = src.CatalogOf(AssetKind.Sound).First(e => e.Path.IndexOf("Harry", System.StringComparison.OrdinalIgnoreCase) >= 0);
            var a = src.Audio.Get(entry);
            Assert.That(a.Clip.samples, Is.EqualTo(a.Data.Pcm.Frames));
            Assert.That(a.Clip.channels, Is.EqualTo(a.Data.Pcm.Channels));
            Assert.That(a.Clip.frequency, Is.EqualTo(a.Data.Pcm.SampleRate));
            var data = new float[System.Math.Min(4096, a.Data.Pcm.Samples.Length)];
            a.Clip.GetData(data, 0);
            for (int i = 0; i < data.Length; i++) Assert.That(data[i], Is.EqualTo(a.Data.Pcm.Samples[i] / 32768f).Within(1e-4f));
        }

        [Test]
        public void Harry_Mesh_Round_Trip()
        {
            var src = Src();
            var a = src.Meshes.Get("HarryPotter.skharryMesh");
            Assert.That(a.Data.IsSkeletal);
            Assert.That(a.Mesh.vertexCount, Is.EqualTo(a.Data.Lod.Wedges.Length));
            Assert.That(a.Mesh.subMeshCount, Is.EqualTo(4), "one submesh per material (skharryTex0..3)");
            Assert.That(a.Mesh.bindposes.Length, Is.EqualTo(92));
            Assert.That(a.SequenceCount, Is.EqualTo(59));
            var counts = a.Mesh.GetBonesPerVertex();
            int max = 0;
            foreach (var c in counts) max = Mathf.Max(max, c);
            Assert.That(max, Is.GreaterThan(1));
            Assert.That(max, Is.LessThanOrEqualTo(9));

            // Bind pose: skinning the bind pose reproduces the stored points (M0 bind error ≤ 0.02 UU).
            var root = new GameObject("t");
            try
            {
                var anim = MeshFactory.Instantiate(a, new Material[a.Mesh.subMeshCount], root.transform, 1f);
                var baked = new UnityEngine.Mesh();
                anim.SkinnedRenderer.BakeMesh(baked, true);
                var v = baked.vertices;
                float worst = 0;
                for (int i = 0; i < v.Length; i++)
                    worst = Mathf.Max(worst, (v[i] - UnrealSpace.SkeletalRawToUnity(a.Data.Skeletal.Points[a.VertexPoint[i]])).magnitude);
                Assert.That(worst, Is.LessThan(0.05f), "UU");
                Object.DestroyImmediate(baked);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void Lev_Tut1_Builds_With_The_Expected_Counts()
        {
            var src = Src();
            var level = LevelBuilder.Build(src, "Lev_Tut1", new LevelBuildOptions { Animate = false });
            try
            {
                var s = level.Stats;
                Model model = level.Model;
                int expectPolys = BspGeometry.Build(model, new PackageTextureInfo(src.Game.Packages)).Count;
                Assert.That(s.BspPolygons, Is.EqualTo(expectPolys));
                Assert.That(s.BspPolygons, Is.EqualTo(7139));
                Assert.That(s.Actors, Is.EqualTo(level.Map.Actors.Count));
                Assert.That(s.Actors, Is.EqualTo(2011));
                Assert.That(s.DuplicateSlots, Is.EqualTo(0));
                Assert.That(s.Zones, Is.EqualTo(model.Zones.Length));
                Assert.That(s.Movers, Is.EqualTo(15));
                Assert.That(s.Problems, Is.Empty);
                // Every BSP polygon is in exactly one batch.
                Assert.That(level.Bsp.Sum(b => b.Polygons.Sum(l => l.Count)), Is.EqualTo(s.BspPolygons));
                var harry = level.Actors.Single(a => a.ActorName == "harry0");
                Assert.That(harry.Animator, Is.Not.Null);
                Assert.That(harry.Animator.Asset.Key, Is.EqualTo("HarryPotter.skharryMesh"));
                Assert.That(level.StartActor, Is.EqualTo("harry0"));
                Assert.That(level.SkyZone, Is.Null, "Lev_Tut1 is indoors");
            }
            finally { Object.DestroyImmediate(level.gameObject); }
        }

        [Test]
        public void Outdoor_Map_Links_Its_Sky_Zone()
        {
            var src = Src();
            var level = LevelBuilder.Build(src, "Lev2_Quid1", new LevelBuildOptions { Animate = false, Gizmos = false });
            try
            {
                Assert.That(level.SkyZone, Is.Not.Null);
                Assert.That(level.SkyZone.Props.IsA("SkyZoneInfo"));
                Assert.That(level.Bsp.Any(b => b.Flags.Any(f => (f & PolyFlags.FakeBackdrop) != 0)), "has backdrop surfaces");
            }
            finally { Object.DestroyImmediate(level.gameObject); }
        }

        [Test]
        public void Faithful_Lighting_Is_Default_And_Fills_Lightmap_UVs()
        {
            var src = Src();
            var level = LevelBuilder.Build(src, "Lev_Tut1", new LevelBuildOptions { Animate = false, Gizmos = false });
            try
            {
                var c = LightingController.Attach(level);
                Assert.That(c.Mode, Is.EqualTo(LightingMode.Faithful));
                var d = level.GetComponent<FaithfulLighting.Data>();
                Assert.That(d, Is.Not.Null);
                Assert.That(d.Page, Is.Not.Null);
                Assert.That(d.Page.width, Is.EqualTo(d.Lighting.PageSize));
                Assert.That(d.Page.isDataSRGB, Is.False, "atlas is linear data (2·L7)");
                int lit = 0, total = 0;
                foreach (var b in level.Bsp)
                {
                    var col = b.Mesh.colors32;
                    total += col.Length;
                    foreach (var x in col) if (x.a == 255) lit++;
                }
                Assert.That(lit, Is.GreaterThan(total / 2), "most BSP vertices carry a lightmap UV");
                var harry = level.Actors.Single(a => a.ActorName == "harry0");
                var smr = harry.Animator.SkinnedRenderer;
                Assert.That(smr.sharedMesh.colors.Length, Is.EqualTo(smr.sharedMesh.vertexCount));
                Assert.That(smr.sharedMesh.colors[0].a, Is.EqualTo(0.5f).Within(1e-3f), "UE1 mesh lighting in the vertex colour");
            }
            finally { Object.DestroyImmediate(level.gameObject); }
        }

        sealed class StubFaithful : ILightingMode
        {
            public bool Enabled;
            public LightingMode Mode => LightingMode.Faithful;
            public string Label => "stub";
            public bool IsAvailable(LevelInstance level) => true;
            public void Enable(LevelInstance level, LightingController c) => Enabled = true;
            public void Disable(LevelInstance level, LightingController c) => Enabled = false;
            public void Tick(LevelInstance level, float time) { }
        }

        [Test]
        public void Faithful_Lighting_Hook_Switches_Keyword_And_Mode()
        {
            var go = new GameObject("lvl");
            try
            {
                var level = go.AddComponent<LevelInstance>();
                var stub = new StubFaithful();
                LightingController.Register(stub);
                var c = LightingController.Attach(level, LightingMode.Faithful);
                Assert.That(stub.Enabled);
                Assert.That(Shader.IsKeywordEnabled("HP_LIGHTING_LIGHTMAP"));
                c.SetMode(LightingMode.Unlit);
                Assert.That(stub.Enabled, Is.False);
                Assert.That(Shader.IsKeywordEnabled("HP_LIGHTING_LIGHTMAP"), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(go);
                LightingController.Unregister(LightingMode.Faithful);
            }
        }
    }
}
