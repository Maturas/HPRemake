using System.Collections.Generic;
using Psx.Formats;
using Psx.Formats.Disc;
using Psx.Formats.Strat;
using Psx.Formats.Wad;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Psx
{
    public enum PsxRenderMode { Faithful, Modern }

    /// <summary>
    /// P1.0: one PS1 level (HP1/HP2 PS1 WAD read from the owner's disc image) as a Unity mesh with both render modes
    /// (docs/milestones/P1.0.md §4). Vertex streams: COLOR = Gouraud (128 = 1.0), UV0 = raw texel u,v, UV1 = tpage x/y and
    /// CLUT x/y in VRAM words, UV2 = depth mode, abr, textured, UV3 = atlas UV (modern path).
    /// The faithful material samples the real VRAM (R16 texture) and does the CLUT lookup in the shader.
    /// </summary>
    public sealed class PsxLevel
    {
        /// <summary>Placeholder scale: world units to metres (the real unit is still open, P1.0 §3).</summary>
        public const float Scale = 1f / 1000f;

        public GameObject Root;
        public Mesh Mesh;
        public Texture2D Vram, Atlas;
        public Material Faithful, Modern;
        public Xspd Level;
        public WadFile Wad;
        MeshRenderer _renderer;

        public static PsxLevel Load(string discBin, string wadName)
        {
            using (var disc = new PsxDisc(discBin))
            {
                var dat = new PotterArchive(disc);
                return Build(new WadFile(wadName, dat.Read(wadName)));
            }
        }

        public static PsxLevel Build(WadFile wad)
        {
            var lv = new PsxLevel { Wad = wad, Level = wad.Level };
            var tex = wad.Textures;
            var pm = PsxMesh.BuildWorld(wad.Level, tex);
            var atlas = new TextureAtlas(tex);

            // VRAM: 1024x512 16-bit words uploaded as-is; the shader reads it with Load(x, y) (memory row y = VRAM row y)
            lv.Vram = new Texture2D(1024, 512, TextureFormat.R16, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = wad.Name + " VRAM" };
            var raw = new byte[1024 * 512 * 2];
            System.Buffer.BlockCopy(tex.Vram, 0, raw, 0, raw.Length);
            lv.Vram.LoadRawTextureData(raw);
            lv.Vram.Apply(false, true);

            lv.Atlas = new Texture2D(atlas.Width, atlas.Height, TextureFormat.RGBA32, true, true) { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, name = wad.Name + " atlas" };
            var flipped = new byte[atlas.Rgba.Length];
            int row = atlas.Width * 4;
            for (int y = 0; y < atlas.Height; y++) System.Buffer.BlockCopy(atlas.Rgba, y * row, flipped, (atlas.Height - 1 - y) * row, row);
            lv.Atlas.SetPixelData(flipped, 0);   // mip 0; Apply generates the chain
            lv.Atlas.Apply(true, true);

            int n = pm.Positions.Count;
            var pos = new Vector3[n];
            var col = new Color32[n];
            var uv0 = new Vector2[n];
            var uv1 = new Vector4[n];
            var uv2 = new Vector4[n];
            var uv3 = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var p = pm.Positions[i];
                pos[i] = ToUnity(p.x, p.y, p.z);
                var c = pm.Colours[i];
                col[i] = new Color32(c.r, c.g, c.b, 255);
                var t = pm.TexelUv[i];
                uv0[i] = new Vector2(t.u, t.v);
                int ti = pm.Texture[i];
                if (ti >= 0)
                {
                    var r = tex.Records[ti];
                    uv1[i] = new Vector4(r.TpageX, r.TpageY, r.ClutX, r.ClutY);
                    uv2[i] = new Vector4(r.DepthMode, r.Abr, 1, 0);
                    var (au, av) = atlas.Uv(r, ti, t.u, t.v);
                    uv3[i] = new Vector2(au, 1f - av);
                }
            }
            var mesh = new Mesh { name = wad.Name + " world", indexFormat = IndexFormat.UInt32 };
            mesh.vertices = pos;
            mesh.colors32 = col;
            mesh.SetUVs(0, uv0); mesh.SetUVs(1, uv1); mesh.SetUVs(2, uv2); mesh.SetUVs(3, uv3);
            mesh.SetIndices(pm.Indices.ToArray(), MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            lv.Mesh = mesh;

            lv.Faithful = new Material(Shader.Find("HPRemake/PsxFaithful")) { name = "PSX faithful" };
            lv.Faithful.SetTexture("_Vram", lv.Vram);
            lv.Modern = new Material(Shader.Find("HPRemake/PsxModern")) { name = "PSX modern" };
            lv.Modern.SetTexture("_MainTex", lv.Atlas);
            lv.Modern.SetTexture("_Vram", lv.Vram);

            lv.Root = new GameObject(wad.Name + " (" + wad.Textures.Name + ")");
            lv.Root.AddComponent<MeshFilter>().sharedMesh = mesh;
            lv._renderer = lv.Root.AddComponent<MeshRenderer>();
            lv._renderer.shadowCastingMode = ShadowCastingMode.Off;
            lv._renderer.receiveShadows = false;
            lv.SetMode(PsxRenderMode.Faithful);
            return lv;
        }

        /// <summary>
        /// PS1 world units -> Unity. World y points up in the level data (castle hub floors near y = 0, vaults above;
        /// rendering with y flipped shows arches upside down, P1.0 §3). P1.1: x is mirrored. The PS1 world is
        /// right-handed: the pad code (!0x131CC) turns "right" into heading = camera yaw - 0x400, and the movers add
        /// v*sin(yaw) to x and v*cos(yaw) to z (!0x3C1A4), so with the camera looking along +z, screen-right is world -x;
        /// Unity (left-handed) puts +x on the right, hence x -&gt; -x.
        /// </summary>
        public static Vector3 ToUnity(int x, int y, int z) => new Vector3(-x, y, z) * Scale;

        public void SetMode(PsxRenderMode m) => _renderer.sharedMaterial = m == PsxRenderMode.Faithful ? Faithful : Modern;

        /// <summary>Unity position of the first actor whose strat block names <paramref name="strat"/> (e.g. "HarryPotter"), or null.</summary>
        public Vector3? ActorPosition(string strat)
        {
            var x = Level;
            for (int i = 0; i < x.ActorCount; i++)
            {
                var a = x.Actor(i);
                int entry = a.EntryOffset + x.Offset;
                foreach (var (p, words) in x.Strats)
                    if (p <= entry && entry < p + words * 4 && StratDisassembler.BlockStrings(x.D, p, words).Contains(strat))
                        return ToUnity(a.X, a.Y, a.Z);
            }
            return null;
        }
    }

    /// <summary>
    /// Faithful-mode camera helper: renders into a low internal-resolution target (default 512x240, P1.0 §4; the real
    /// display mode is still to be confirmed) and sets the snapping resolution the shader uses. Upscale is nearest-neighbour.
    /// </summary>
    public static class PsxCamera
    {
        public static RenderTexture LowResTarget(int w = 512, int h = 240)
        {
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { filterMode = FilterMode.Point, name = "PSX internal" };
            rt.Create();
            Shader.SetGlobalVector("_PsxRes", new Vector4(w, h, 0, 0));
            return rt;
        }
    }
}
