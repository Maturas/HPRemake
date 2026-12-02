using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unreal.Formats.Core;
using UTexture = Unreal.Formats.Textures.Texture;
using UTextureFormat = Unreal.Formats.Textures.TextureFormat;
using Palette = Unreal.Formats.Textures.Palette;
using ProceduralTexture = Unreal.Formats.Textures.ProceduralTexture;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Texture filtering setting (M1.md §5 Q2, accepted by the owner 2026-11-07).
    /// Original: bilinear + mipmaps with nearest-mip selection — HP1\System\Default.ini [D3DDrv.D3DRenderDevice]
    /// UseMipmapping=True, UseTrilinear=False; D3DDrv.dll!0x92c0 UD3DRenderDevice::SetBlending sets MAG/MINFILTER to
    /// LINEAR (2) unless the poly has PF_NoSmooth (then POINT, 1) — done per surface in the shader (_NoSmooth).
    /// </summary>
    public enum TextureFiltering
    {
        Original,
        /// <summary>Not the original: nearest-texel sampling everywhere (modern option, "crisp pixels").</summary>
        Point,
        /// <summary>Not the original: trilinear + 16x anisotropic (modern option).</summary>
        Anisotropic,
    }

    /// <summary>
    /// When palette index 0 of a P8 texture becomes transparent (RGBA 0). Owner decision 2026-11-07
    /// (docs/milestones/M1.md §5 item 0): default <see cref="PerPolygon"/> (see-through, the software renderer's look);
    /// the D3D-on-Windows-11 behaviour stays available as the labelled switch <see cref="D3D"/>.
    /// </summary>
    public enum MaskingRule
    {
        /// <summary>
        /// HP1 D3DDrv: the palette is converted when the texture is first uploaded, with that call's PolyFlags
        /// (D3DDrv.dll!0x9fa7 calls the converter with SetTexture's PolyFlags argument; converters 0x2490/0x27f0:
        /// "if (flags &amp; PF_Masked) Palette[0] = 0"), and the texture cache is keyed by CacheID only
        /// (UD3DRenderDevice::SetTexture 0x9a70; CacheID = Index&lt;&lt;32 | LOD+0xE0, UTexture::Lock Engine.dll!0x120ed0).
        /// The first upload is URender::Precache (Render.dll!0x1d6f0) at level start, which ORs PF_Masked|PF_NoSmooth of
        /// every BSP surface into its texture's PolyFlags and precaches every texture with its own PolyFlags. So index 0
        /// is transparent iff the texture is bMasked or a masked BSP surface uses it; mesh materials and actor styles
        /// never mask (the alpha test then passes everything). Matches the D3D captures: Harry's glasses band and the
        /// Hog Front TreeSprite01/BushSprite01 cards are opaque (work/ref/hp1/shots/Lev_Tut1_start_d3d.png,
        /// unity_hogfront_f02400.png).
        /// Not the default: judged an artefact of the old D3D7 driver on modern systems, not the 2001 look (owner's
        /// call 2026-11-07); kept as a switch.
        /// </summary>
        D3D,
        /// <summary>
        /// HP1 SoftDrv (Default.ini GameRenderDevice=SoftDrv.SoftwareRenderDevice): masking per drawn polygon (PF_Masked of
        /// the surface / mesh material / STY_Masked). Matches work/ref/hp1/shots/Lev_Tut1_start_soft.png (see-through
        /// glasses frames, eyes visible). Default (owner's decision 2026-11-07).
        /// </summary>
        PerPolygon,
    }

    /// <summary>Engine-free decode result of one texture (built on a worker thread).</summary>
    public sealed class DecodedTexture
    {
        public string Key;
        public string ClassName;
        public int Width, Height;
        public UTextureFormat Format;
        /// <summary>RGBA32 per stored mip, rows top to bottom (row 0 = V 0), index 0 NOT masked (alpha 255).</summary>
        public byte[][] MipsRgba;
        /// <summary>P8: palette indices of every stored mip (to build the masked variant at upload).</summary>
        public byte[][] MipsIndices;
        public int[] MipWidths, MipHeights;
        /// <summary>P8: palette indices of mip 0 and the palette (R,G,B,A as stored) — kept for palette effects.</summary>
        public byte[] Indices;
        public byte[] PaletteRgba;
        public string PalettePath;
        /// <summary>The texture's own bMasked (UTexture PolyFlags PF_Masked).</summary>
        public bool Masked;
        /// <summary>The texture's surface bools as PF_* bits (Texture.uc order, Levels/PolyFlags.cs).</summary>
        public uint PolyFlags;
        public float DrawScale = 1f;
        public ProceduralTexture Procedural;
        /// <summary>Procedural texture: its own size (USize/VSize) and the Wet/Ice source and Ice glass indices
        /// (P8, mip 0) with the source's palette — the inputs of ProceduralEngine.Create.</summary>
        public int ProcWidth, ProcHeight, ProcSourceW, ProcSourceH, ProcGlassW, ProcGlassH;
        public byte[] ProcSource, ProcSourcePalette, ProcGlass;
        /// <summary>Source texture key of a Wet/Ice/Wave texture (used for the static placeholder).</summary>
        public string SourceTexture;
        /// <summary>H3.7 T4: a MovieTexture's Bink movie (the install's Movies folder + MovieFilename), null otherwise.</summary>
        public string MovieFile;
        /// <summary>Why the pixels are not the original (procedural placeholder), or null.</summary>
        public string Note;
        public bool HasComp;
        public int CompMips;
        public int ByteSize => MipsRgba == null ? 0 : SumBytes();
        int SumBytes() { int n = 0; foreach (var m in MipsRgba) n += m.Length; return n; }
    }

    /// <summary>A texture uploaded to Unity plus its decoded data.</summary>
    public sealed class TextureAsset
    {
        public DecodedTexture Data;
        public Texture2D Texture;
        /// <summary>This upload has palette index 0 as RGBA 0 (see <see cref="MaskingRule"/>).</summary>
        public bool MaskedUpload;
        /// <summary>Cache key of this upload (decode key + variant).</summary>
        public string Key => MaskedUpload ? Data.Key + "#masked" : Data.Key;
        Texture2D _indexTex, _paletteTex;

        /// <summary>R8 texture of the palette indices (mip 0, point-sampled), for palette effects; null for non-P8.</summary>
        public Texture2D IndexTexture
        {
            get
            {
                if (_indexTex == null && Data.Indices != null)
                {
                    _indexTex = new Texture2D(Data.Width, Data.Height, UnityEngine.TextureFormat.R8, false, true)
                        { name = Data.Key + " (indices)", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
                    _indexTex.SetPixelData(Data.Indices, 0);
                    _indexTex.Apply(false, true);
                }
                return _indexTex;
            }
        }

        /// <summary>256×1 palette strip (sRGB).</summary>
        public Texture2D PaletteTexture
        {
            get
            {
                if (_paletteTex == null && Data.PaletteRgba != null)
                {
                    var t = new byte[256 * 4];
                    Buffer.BlockCopy(Data.PaletteRgba, 0, t, 0, Math.Min(t.Length, Data.PaletteRgba.Length));
                    for (int i = 3; i < t.Length; i += 4) t[i] = 255;
                    _paletteTex = new Texture2D(256, 1, UnityEngine.TextureFormat.RGBA32, false, false)
                        { name = Data.Key + " (palette)", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                    _paletteTex.SetPixelData(t, 0);
                    _paletteTex.Apply(false, true);
                }
                return _paletteTex;
            }
        }

        internal void Destroy()
        {
            UnityObjects.Destroy(Texture);
            UnityObjects.Destroy(_indexTex);
            UnityObjects.Destroy(_paletteTex);
        }
    }

    /// <summary>
    /// UTexture → Texture2D. Decoding (palette lookup of every stored mip) runs on worker threads; upload happens on
    /// the main thread in <see cref="Get"/>. Cache key: "Package.Group.Name" (+ file for shadowed packages).
    /// </summary>
    public sealed class TextureFactory
    {
        readonly GameContentSource _src;
        readonly ConcurrentDictionary<string, Lazy<Task<DecodedTexture>>> _decoded = new ConcurrentDictionary<string, Lazy<Task<DecodedTexture>>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, TextureAsset> _uploaded = new Dictionary<string, TextureAsset>(StringComparer.OrdinalIgnoreCase);
        TextureFiltering _filtering = TextureFiltering.Original;
        Texture2D _missing;

        internal TextureFactory(GameContentSource src) { _src = src; }

        public int UploadedCount => _uploaded.Count;

        public TextureFiltering Filtering
        {
            get => _filtering;
            set
            {
                _filtering = value;
                foreach (var a in _uploaded.Values) ApplyFiltering(a.Texture);
            }
        }

        /// <summary>Magenta/black checker for unresolved textures (never the original's look; flags missing data).</summary>
        public Texture2D Missing
        {
            get
            {
                if (_missing == null)
                {
                    _missing = new Texture2D(8, 8, UnityEngine.TextureFormat.RGBA32, false) { name = "HPRemake.Missing", filterMode = FilterMode.Point };
                    var px = new Color32[64];
                    for (int i = 0; i < 64; i++) px[i] = ((i / 8 + i % 8) & 1) == 0 ? new Color32(255, 0, 255, 255) : new Color32(0, 0, 0, 255);
                    _missing.SetPixels32(px);
                    _missing.Apply();
                }
                return _missing;
            }
        }

        /// <summary>Starts (or joins) the decode of a texture by full path "Package.Group.Name".</summary>
        public Task<DecodedTexture> DecodeAsync(string fullPath) =>
            _decoded.GetOrAdd(fullPath, p => new Lazy<Task<DecodedTexture>>(() => Task.Run(() => DecodeByPath(p)))).Value;

        public Task<DecodedTexture> DecodeAsync(AssetEntry entry) =>
            _decoded.GetOrAdd(entry.Key, k => new Lazy<Task<DecodedTexture>>(() => Task.Run(() =>
            {
                var (pkg, e) = _src.Open(entry);
                return Decode(pkg, e, entry.Key);
            }))).Value;

        /// <summary>
        /// Main thread: decoded + uploaded texture, or null when the path does not resolve. <paramref name="masked"/>:
        /// null = the texture's own bMasked; true/false = this upload variant (palette index 0 → RGBA 0 or not).
        /// </summary>
        public TextureAsset Get(string fullPath, bool? masked = null)
        {
            if (string.IsNullOrEmpty(fullPath)) return null;
            DecodedTexture d;
            try { d = DecodeAsync(fullPath).Result; }
            catch (AggregateException ex) { throw ex.InnerException ?? ex; }
            if (d == null) return null;
            return Variant(d, masked ?? d.Masked);
        }

        public TextureAsset Get(AssetEntry entry, bool? masked = null)
        {
            DecodedTexture d;
            try { d = DecodeAsync(entry).Result; }
            catch (AggregateException ex) { throw ex.InnerException ?? ex; }
            return Variant(d, masked ?? d.Masked);
        }

        TextureAsset Variant(DecodedTexture d, bool masked)
        {
            // Only P8 data has an index 0: stored P8 mips, or a procedural texture (its engine writes P8 indices through
            // the palette, ProceduralTextures). FB1126 T30: the masked procedurals were uploaded unmasked, so HP3's
            // bMasked spell signs HGame.SpellFX.RictusWet1 / CarpeRetractumWet1 (palette entry 0 = pure red, Alohomora's
            // is black) drew red squares under the additive spell-gesture sparkles.
            if (d.MipsIndices == null && d.Procedural == null) masked = false;
            string key = masked ? d.Key + "#masked" : d.Key;
            if (_uploaded.TryGetValue(key, out var a)) return a;
            a = Upload(d, masked);
            _uploaded[key] = a;
            return a;
        }

        DecodedTexture DecodeByPath(string fullPath)
        {
            if (_src.TryResolve(fullPath, null, out var pkg, out var e) && UTexture.IsTextureClass(e.ClassName))
            {
                try { return Decode(pkg, e, fullPath); }
                catch (Exception) when (TryByClass(fullPath, e, out var d2)) { return d2; }
            }
            return TryByClass(fullPath, null, out var d) ? d : null;
        }

        static readonly string[] TextureClasses = { "Texture", "FireTexture", "WetTexture", "WaveTexture", "IceTexture", "MovieTexture" };

        /// <summary>
        /// A path shared by several exports: a procedural texture and its palette usually have the same name
        /// (HP_FX `General.Furnace` = a Palette and a FireTexture; the class-less look-up found the Palette): resolve by each
        /// texture class and take the first that decodes. Before this Lev5_Final's wall fires drew the missing-texture checker.
        /// </summary>
        bool TryByClass(string fullPath, ExportEntry skip, out DecodedTexture d)
        {
            d = null;
            foreach (var cls in TextureClasses)
            {
                if (!_src.TryResolve(fullPath, cls, out var pkg, out var e) || e == skip) continue;
                try { d = Decode(pkg, e, fullPath); return true; }
                catch (Exception) { }
            }
            return false;
        }

        /// <summary>Engine-free decode of a texture export (thread-safe).</summary>
        public DecodedTexture Decode(Package pkg, ExportEntry e, string key)
        {
            var t = UTexture.Read(pkg, e);
            var d = new DecodedTexture
            {
                Key = key, ClassName = e.ClassName, Width = Math.Max(1, t.USize), Height = Math.Max(1, t.VSize),
                Format = t.Format, Masked = t.Masked, Procedural = t.Procedural, HasComp = t.HasComp, CompMips = t.CompMips.Count,
                DrawScale = t.Properties.GetFloat("DrawScale", 1f),
            };
            d.PolyFlags = SurfaceFlags(t.Properties);
            // H3.7 T4 (HP3): UMovieTexture plays MovieFilename from the install's Movies folder (own Bink video decoder).
            if (string.Equals(e.ClassName, "MovieTexture", StringComparison.OrdinalIgnoreCase))
            {
                string mf = t.Properties.GetString("MovieFilename");
                var root = _src.Game?.Root;
                if (!string.IsNullOrEmpty(mf) && root != null)
                {
                    string dir = PackageSet.FindDirIgnoreCase(root, "Movies");
                    string f = dir != null ? System.IO.Path.Combine(dir, mf) : null;
                    if (f != null && System.IO.File.Exists(f)) d.MovieFile = f;
                }
            }
            // Procedural textures animate at their own size; some (HP_FX General.Furnace) also store a mip (an editor
            // placeholder pattern), which takes the P8 branch below.
            d.ProcWidth = d.Width;
            d.ProcHeight = d.Height;
            Palette pal = null;
            if (t.PaletteRef != 0)
            {
                if (t.PaletteRef > 0) pal = Palette.Read(pkg, pkg.Exports[t.PaletteRef - 1]);
                else if (_src.TryResolve(pkg, t.PaletteRef, out var pp, out var pe)) pal = Palette.Read(pp, pe);
                d.PalettePath = t.PalettePath;
            }
            d.PaletteRgba = pal?.Rgba;

            if (t.HasPixels && t.Format == UTextureFormat.P8 && pal != null)
            {
                var table = BuildPaletteTable(pal.Rgba, false);
                var mips = new List<byte[]>();
                var idx = new List<byte[]>();
                var ws = new List<int>();
                var hs = new List<int>();
                foreach (var m in t.Mips)
                {
                    if (m.IsEmpty || m.DataLength != m.USize * m.VSize) break;
                    mips.Add(LookUp(m.Source, m.DataOffset, m.USize * m.VSize, table));
                    idx.Add(m.GetData());
                    ws.Add(m.USize);
                    hs.Add(m.VSize);
                }
                d.MipsRgba = mips.ToArray();
                d.MipsIndices = idx.ToArray();
                d.MipWidths = ws.ToArray();
                d.MipHeights = hs.ToArray();
                d.Indices = idx[0];
                d.Width = ws[0];
                d.Height = hs[0];
            }
            else if (t.HasPixels)
            {
                // Non-P8 base mips (none in HP1; UE2 data) — library decoder.
                var mips = new List<byte[]>();
                var ws = new List<int>();
                var hs = new List<int>();
                for (int i = 0; i < t.Mips.Count; i++)
                {
                    if (t.Mips[i].IsEmpty) break;
                    mips.Add(t.DecodeRgba(pal, i));
                    ws.Add(t.Mips[i].USize);
                    hs.Add(t.Mips[i].VSize);
                }
                d.MipsRgba = mips.ToArray();
                d.MipWidths = ws.ToArray();
                d.MipHeights = hs.ToArray();
            }
            else
            {
                // Procedural (Fire.dll) textures store no pixels; the engine generates them every frame.
                // Not the original: the Fire.dll simulation is not ported yet (later milestone); a static placeholder
                // is shown — the source texture of Wet/Ice/Wave textures, else the palette as a ramp.
                // Since M4.5 the uploads animate (ProceduralTextures: the Fire.dll port in Content/Procedural); the
                // placeholder below stays only for kinds the port does not animate.
                d.Note = "procedural texture: static placeholder (Fire.dll simulation not ported)";
                byte[] rgba = null;
                int w = d.Width, h = d.Height;
                d.ProcWidth = w;
                d.ProcHeight = h;
                if (t.Procedural != null && t.Procedural.GlassTextureRef != 0 && _src.TryResolve(pkg, t.Procedural.GlassTextureRef, out var gp, out var ge)
                    && UTexture.IsTextureClass(ge.ClassName) && ge != e)
                {
                    var gt = UTexture.Read(gp, ge);
                    if (gt.HasPixels && gt.Format == UTextureFormat.P8)
                    {
                        d.ProcGlass = gt.Mips[0].GetData();
                        d.ProcGlassW = gt.Mips[0].USize;
                        d.ProcGlassH = gt.Mips[0].VSize;
                    }
                }
                string src = t.Procedural?.SourceTexturePath;
                if (src != null && t.Procedural.SourceTextureRef != 0 && _src.TryResolve(pkg, t.Procedural.SourceTextureRef, out var sp, out var se)
                    && UTexture.IsTextureClass(se.ClassName) && se != e)
                {
                    var st = UTexture.Read(sp, se);
                    if (st.HasPixels && st.Format == UTextureFormat.P8)
                    {
                        Palette spal = null;
                        if (st.PaletteRef > 0) spal = Palette.Read(sp, sp.Exports[st.PaletteRef - 1]);
                        else if (st.PaletteRef < 0 && _src.TryResolve(sp, st.PaletteRef, out var spp, out var spe)) spal = Palette.Read(spp, spe);
                        if (spal != null)
                        {
                            var m = st.Mips[0];
                            d.ProcSource = m.GetData();
                            d.ProcSourceW = m.USize;
                            d.ProcSourceH = m.VSize;
                            d.ProcSourcePalette = spal.Rgba;
                            rgba = LookUp(m.Source, m.DataOffset, m.USize * m.VSize, BuildPaletteTable((pal ?? spal).Rgba, false));
                            w = m.USize;
                            h = m.VSize;
                            d.SourceTexture = sp.Name + "." + se.Path;
                        }
                    }
                }
                if (rgba == null)
                {
                    rgba = new byte[w * h * 4];
                    var table = pal != null ? BuildPaletteTable(pal.Rgba, false) : null;
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int o = (y * w + x) * 4;
                            int idx = (int)((float)(h - 1 - y) / Math.Max(1, h - 1) * 255);
                            if (table != null) { rgba[o] = table[idx * 4]; rgba[o + 1] = table[idx * 4 + 1]; rgba[o + 2] = table[idx * 4 + 2]; }
                            else rgba[o] = rgba[o + 1] = rgba[o + 2] = (byte)idx;
                            rgba[o + 3] = 255;
                        }
                }
                d.Width = w;
                d.Height = h;
                d.MipsRgba = new[] { rgba };
                d.MipWidths = new[] { w };
                d.MipHeights = new[] { h };
            }
            return d;
        }

        /// <summary>
        /// 256-entry RGBA lookup from a stored palette. Alpha is forced to 255 (HP1 palette alpha is editor data,
        /// docs/analysis/HP1.md §3). Masked: entry 0 = 0 in all four channels, as the D3D device's palette converters do
        /// (D3DDrv.dll!0x2490 / 0x27f0 "if (flags &amp; 2) Palette[0] = 0"); when that applies is <see cref="MaskingRule"/>.
        /// </summary>
        public static byte[] BuildPaletteTable(byte[] paletteRgba, bool masked)
        {
            var t = new byte[256 * 4];
            Buffer.BlockCopy(paletteRgba, 0, t, 0, Math.Min(paletteRgba.Length, t.Length));
            for (int i = 3; i < t.Length; i += 4) t[i] = 255;
            if (masked) { t[0] = 0; t[1] = 0; t[2] = 0; t[3] = 0; }
            return t;
        }

        static byte[] LookUp(byte[] src, int offset, int count, byte[] table)
        {
            var dst = new byte[count * 4];
            for (int i = 0, o = 0; i < count; i++, o += 4)
            {
                int p = src[offset + i] << 2;
                dst[o] = table[p];
                dst[o + 1] = table[p + 1];
                dst[o + 2] = table[p + 2];
                dst[o + 3] = table[p + 3];
            }
            return dst;
        }

        // Engine Texture.uc declares the surface bools in PolyFlags bit order (Levels/PolyFlags.cs).
        static readonly string[] FlagBools =
        {
            "bInvisible", "bMasked", "bTransparent", "bNotSolid", "bEnvironment", "bSemisolid", "bModulate",
            "bFakeBackdrop", "bTwoSided", "bAutoUPan", "bAutoVPan", "bNoSmooth", "bBigWavy", "bSmallWavy",
            "bWaterWavy", "bLowShadowDetail", "bNoMerge", "bCloudWavy", "bDirtyShadows", "bHighLedge",
            "bSpecialLit", "bGouraud", "bUnlit", "bHighShadowDetail",
        };

        static uint SurfaceFlags(PropertyList p)
        {
            uint f = 0;
            for (int i = 0; i < FlagBools.Length; i++)
                if (p.GetBool(FlagBools[i])) f |= 1u << i;
            return f;
        }

        TextureAsset Upload(DecodedTexture d, bool masked)
        {
            if (d.MovieFile != null)
            {
                var movie = MovieTextures.TryCreate(d);
                if (movie != null)
                {
                    ApplyFiltering(movie);
                    return new TextureAsset { Data = d, Texture = movie, MaskedUpload = masked };
                }
            }
            if (d.Procedural != null)
            {
                var anim = ProceduralTextures.TryCreate(d, masked);
                if (anim != null)
                {
                    ApplyFiltering(anim);
                    return new TextureAsset { Data = d, Texture = anim, MaskedUpload = masked };
                }
            }
            int mips = d.MipsRgba.Length;
            // A partial chain is fine for Unity as long as each level halves the previous one.
            bool chainOk = true;
            for (int i = 1; i < mips; i++)
                if (d.MipWidths[i] != Math.Max(1, d.MipWidths[i - 1] / 2) || d.MipHeights[i] != Math.Max(1, d.MipHeights[i - 1] / 2)) { chainOk = false; mips = i; break; }
            var tex = new Texture2D(d.MipWidths[0], d.MipHeights[0], UnityEngine.TextureFormat.RGBA32, mips, false)
            {
                name = d.Key,
                wrapMode = TextureWrapMode.Repeat,
            };
            for (int i = 0; i < mips; i++)
            {
                var px = d.MipsRgba[i];
                if (masked)
                {
                    px = (byte[])px.Clone();
                    var ix = d.MipsIndices[i];
                    for (int k = 0; k < ix.Length; k++)
                        if (ix[k] == 0) { int o = k << 2; px[o] = px[o + 1] = px[o + 2] = px[o + 3] = 0; }
                }
                tex.SetPixelData(px, i);
            }
            tex.Apply(false, true);
            ApplyFiltering(tex);
            if (!chainOk) Debug.LogWarning($"[Content] {d.Key}: stored mips do not halve; using {mips}");
            if (masked) tex.name += " (masked)";
            return new TextureAsset { Data = d, Texture = tex, MaskedUpload = masked };
        }

        void ApplyFiltering(Texture2D t)
        {
            if (t == null) return;
            switch (_filtering)
            {
                case TextureFiltering.Original: t.filterMode = FilterMode.Bilinear; t.anisoLevel = 0; break;
                case TextureFiltering.Point: t.filterMode = FilterMode.Point; t.anisoLevel = 0; break;
                case TextureFiltering.Anisotropic: t.filterMode = FilterMode.Trilinear; t.anisoLevel = 16; break;
            }
        }

        /// <summary>Frees uploads (and optionally the decoded data).</summary>
        public void Clear(bool keepDecoded = false)
        {
            foreach (var a in _uploaded.Values) a?.Destroy();
            _uploaded.Clear();
            if (!keepDecoded) _decoded.Clear();
        }
    }
}
