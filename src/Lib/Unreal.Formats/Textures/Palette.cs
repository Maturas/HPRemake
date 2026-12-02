using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>
    /// UPalette: tagged properties (none in HP1), then TArray&lt;FColor&gt; Colors.
    /// // Engine.dll!0x123850 UPalette::Serialize → Engine.dll!0x126520 (TArray&lt;FColor&gt; serialiser:
    /// compact count, then per colour four single bytes at +0,+1,+2,+3 of the FColor).
    /// UE1 FColor memory order is R,G,B,A (work/hp1/src/Core/Object.uc "struct Color { byte R, G, B, A; }"),
    /// so the file bytes are R,G,B,A. Confirmed on bytes: HP1 palettes decode to the correct colours
    /// (HarryPotter.u Skins.skdracoTex0, MenuArt Logo1, docs/analysis/HP1.md §3 / assets_summary.txt) and
    /// UE2 HP3 palettes are R,G,B,A as well (tools/hp3/textures.py read_palette).
    /// </summary>
    public sealed class Palette
    {
        public Package Package { get; }
        public ExportEntry Export { get; }
        public string Name => Export?.Name;
        public string Path => Export?.Path;

        /// <summary>Colour count (256 for every HP1 palette).</summary>
        public int Count { get; }

        /// <summary>Colours as R,G,B,A bytes, 4 * <see cref="Count"/> long. Alpha as stored (see <see cref="Read"/>).</summary>
        public byte[] Rgba { get; }

        public Palette(Package package, ExportEntry export, byte[] rgba)
        {
            Package = package;
            Export = export;
            Rgba = rgba ?? throw new ArgumentNullException(nameof(rgba));
            Count = rgba.Length / 4;
        }

        public static Palette Read(Package pkg, ExportEntry e)
        {
            if (pkg == null) throw new ArgumentNullException(nameof(pkg));
            if (e == null) throw new ArgumentNullException(nameof(e));
            ObjectReader.ReadObject(pkg, e, out var r);
            int n = r.Index();
            if (n < 0 || n > 65536) throw new UFormatException($"{pkg.Name}.{e.Path}: bad palette size {n}");
            byte[] rgba = r.Bytes(n * 4);
            // Engine.dll!0x123850 UPalette::Serialize: if (Ar.Ver() < 66) every Colors[i].A = 0xFF.
            if (pkg.Version < 66)
                for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 0xFF;
            return new Palette(pkg, e, rgba);
        }

        /// <summary>256-entry R,G,B,A table (missing entries 0,0,0,0) for direct indexing by P8 pixels.</summary>
        public byte[] ToTable256()
        {
            var t = new byte[256 * 4];
            Buffer.BlockCopy(Rgba, 0, t, 0, Math.Min(Rgba.Length, t.Length));
            return t;
        }
    }
}
