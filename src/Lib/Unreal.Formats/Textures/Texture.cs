using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>
    /// UTexture (and its Fire.dll subclasses) as stored in a package:
    /// UObject header + tagged properties, then native data
    ///   TArray&lt;FMipmap&gt; Mips;  if (bHasComp) TArray&lt;FMipmap&gt; CompMips;  [FireTexture: TArray&lt;FSpark&gt; Sparks]
    /// // Engine.dll!0x1217f0 UTexture::Serialize: mip serialiser Engine.dll!0x121a20 called once, and again when
    ///    the flag byte at +0x84 has bit 0x20 (bHasComp) set. No palette in the native part (Palette is a tagged property).
    /// // Fire.dll!0x85f0 UFireTexture::Serialize: UTexture::Serialize then TArray&lt;FSpark&gt; (Fire.dll!0xa8c0).
    /// Wet/Ice/Wave textures have no native data beyond the mips (docs/analysis/HP1.md §3, assets_summary.txt:
    /// every HP1 texture export parses to its last byte).
    /// </summary>
    public sealed class Texture
    {
        static readonly HashSet<string> TextureClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Texture", "FireTexture", "WetTexture", "IceTexture", "WaveTexture", "WaterTexture", "FractalTexture",
            "FluidTexture", "ScriptedTexture", "Cubemap", "ShadowBitmapMaterial",
            // H3.7 T4: UE2 UMovieTexture (HP3: the newspaper photo, a Bink movie drawn by the presentation).
            "MovieTexture",
        };

        /// <summary>True for Texture and the known texture subclasses (HP1 uses Texture + Fire/Wet/Ice/WaveTexture).</summary>
        public static bool IsTextureClass(string className) => className != null && TextureClasses.Contains(className);

        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public string Name => Export.Name;
        /// <summary>Dotted path inside the package, e.g. "Skins.BedDudleyTex0".</summary>
        public string Path => Export.Path;
        public string ClassName => Export.ClassName;
        public PropertyList Properties { get; private set; }

        public TextureFormat Format { get; private set; }
        public int USize { get; private set; }
        public int VSize { get; private set; }
        public byte UBits { get; private set; }
        public byte VBits { get; private set; }
        /// <summary>Palette object reference in <see cref="Package"/> (0 = none); may be an import (other package).</summary>
        public int PaletteRef { get; private set; }
        public string PalettePath => PaletteRef == 0 ? null : Package.ObjectPath(PaletteRef);
        /// <summary>bMasked: palette index 0 is transparent.</summary>
        public bool Masked { get; private set; }
        /// <summary>UE2 bAlphaTexture: P8 uses the palette alpha. Never set in HP1.</summary>
        public bool AlphaTexture { get; private set; }
        public bool HasComp { get; private set; }
        public TextureFormat CompFormat { get; private set; }
        public bool Parametric { get; private set; }
        public bool Realtime { get; private set; }

        public List<Mipmap> Mips { get; private set; }
        /// <summary>KnowWonder/Epic compressed copy (HP1: 30 textures, DXT1). Empty when !bHasComp.</summary>
        public List<Mipmap> CompMips { get; private set; }

        /// <summary>Fire.dll parameters for procedural classes; null for plain textures.</summary>
        public ProceduralTexture Procedural { get; private set; }

        /// <summary>Bytes left unparsed at the end of the export (0 for every HP1 texture).</summary>
        public int NativeTail { get; private set; }

        /// <summary>No stored pixels: mip 0 missing or empty (procedurals, generated at runtime).</summary>
        public bool HasPixels => Mips.Count > 0 && !Mips[0].IsEmpty;

        public static Texture Read(Package pkg, ExportEntry e)
        {
            if (pkg == null) throw new ArgumentNullException(nameof(pkg));
            if (e == null) throw new ArgumentNullException(nameof(e));
            var props = ObjectReader.ReadObject(pkg, e, out var r);
            var t = new Texture
            {
                Package = pkg,
                Export = e,
                Properties = props,
                // "Format" tag absent in all HP1 textures → default 0 (TEXF_P8), docs/analysis/HP1.md §3.
                Format = (TextureFormat)props.GetByte("Format"),
                USize = props.GetInt("USize"),
                VSize = props.GetInt("VSize"),
                UBits = props.GetByte("UBits"),
                VBits = props.GetByte("VBits"),
                PaletteRef = props.GetObject("Palette"),
                Masked = props.GetBool("bMasked"),
                AlphaTexture = props.GetBool("bAlphaTexture"),
                HasComp = props.GetBool("bHasComp"),
                CompFormat = (TextureFormat)props.GetByte("CompFormat"),
                Parametric = props.GetBool("bParametric"),
                Realtime = props.GetBool("bRealtime"),
            };
            t.Mips = Mipmap.ReadArray(pkg, r);
            t.CompMips = t.HasComp ? Mipmap.ReadArray(pkg, r) : new List<Mipmap>();

            var kind = ProceduralTexture.KindOf(e.ClassName);
            if (kind != ProceduralKind.None)
            {
                t.Procedural = ProceduralTexture.Build(pkg, kind, props);
                if (kind == ProceduralKind.Fire && !r.AtEnd)
                {
                    // Fire.dll!0x85f0 → Fire.dll!0xa8c0: compact count + 8 single bytes per FSpark
                    // (FireEng.utx JWFire2 @7206, assets_summary.txt).
                    int n = r.Index();
                    if (n < 0 || n > 65536) throw new UFormatException($"{pkg.Name}.{e.Path}: bad spark count {n}");
                    byte[] raw = r.Bytes(n * 8);
                    var sparks = new FireSpark[n];
                    for (int i = 0; i < n; i++) sparks[i] = new FireSpark(raw, i * 8);
                    t.Procedural.Sparks = sparks;
                }
                else if (kind == ProceduralKind.Fire)
                    t.Procedural.Sparks = Array.Empty<FireSpark>();
            }
            t.NativeTail = r.Remaining;
            if (t.Mips.Count > 0)
            {
                // Properties may be absent on odd exports; the mip header is authoritative for mip 0.
                if (t.USize == 0) t.USize = t.Mips[0].USize;
                if (t.VSize == 0) t.VSize = t.Mips[0].VSize;
            }
            return t;
        }

        /// <summary>Resolves and reads the palette (same or other package, via <see cref="PackageSet.Resolve(Package,int,out Package,out ExportEntry)"/>). Null when unresolved.</summary>
        public Palette LoadPalette(PackageSet packages) => LoadPalette(packages, out _);

        public Palette LoadPalette(PackageSet packages, out Package palettePackage)
        {
            palettePackage = null;
            if (PaletteRef == 0) return null;
            if (PaletteRef > 0)
            {
                palettePackage = Package;
                return Palette.Read(Package, Package.Exports[PaletteRef - 1]);
            }
            if (packages == null || !packages.Resolve(Package, PaletteRef, out var pp, out var pe)) return null;
            palettePackage = pp;
            return Palette.Read(pp, pe);
        }

        /// <summary>RGBA32 of a base mip. P8 needs <paramref name="palette"/>; bMasked/bAlphaTexture applied.</summary>
        public byte[] DecodeRgba(Palette palette, int mip = 0)
        {
            var m = Mips[mip];
            if (m.IsEmpty) throw new UFormatException($"{Package.Name}.{Path}: mip {mip} has no pixels (procedural)");
            if (Format == TextureFormat.P8 && m.DataLength != m.USize * m.VSize)
                throw new UFormatException($"{Package.Name}.{Path}: P8 size mismatch {m.DataLength} != {m.USize}x{m.VSize}");
            return TextureDecoder.Decode(Format, m.Source, m.DataOffset, m.DataLength, m.USize, m.VSize,
                palette?.Rgba, Masked, AlphaTexture);
        }

        /// <summary>RGBA32 of a CompMips level (format <see cref="CompFormat"/>, HP1: DXT1).</summary>
        public byte[] DecodeCompRgba(int mip = 0)
        {
            var m = CompMips[mip];
            return TextureDecoder.Decode(CompFormat, m.Source, m.DataOffset, m.DataLength, m.USize, m.VSize);
        }

        /// <summary>The raw palette indices of a P8 mip (for palette effects / indexed output).</summary>
        public byte[] GetIndices(int mip = 0)
        {
            if (Format != TextureFormat.P8) throw new InvalidOperationException($"{Path} is {Format}, not P8");
            return Mips[mip].GetData();
        }

        public override string ToString() => $"{ClassName} {Package?.Name}.{Path} {Format} {USize}x{VSize} mips={Mips?.Count}";
    }
}
