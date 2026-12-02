using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>FFontCharacter: glyph rectangle in its page texture (pixels).</summary>
    public struct FontCharacter
    {
        public int StartU, StartV, USize, VSize;

        public FontCharacter(int u, int v, int us, int vs) { StartU = u; StartV = v; USize = us; VSize = vs; }

        public bool IsEmpty => USize <= 0 || VSize <= 0;
        public override string ToString() => $"{StartU},{StartV} {USize}x{VSize}";
    }

    /// <summary>FFontPage: compact Texture reference + TArray&lt;FFontCharacter&gt;.</summary>
    public sealed class FontPage
    {
        /// <summary>Object reference of the page texture in the font's package (HP1: always a same-package export).</summary>
        public int TextureRef;
        public string TexturePath;
        public FontCharacter[] Characters;
    }

    /// <summary>
    /// UFont. Native layout (Engine.dll!0x942f0 UFont::Serialize, docs/analysis/HP1.md §3, tools/hp1/fonts.py):
    ///   TArray&lt;FFontPage&gt; Pages        FFontPage = compact UTexture ref + TArray&lt;INT StartU, StartV, USize, VSize&gt;
    ///   INT CharactersPerPage               asserted power of two (UnFont.cpp line 0x1c)
    ///   v&gt;=69: TMap&lt;WORD,WORD&gt; CharRemap (compact pair count + WORD key, WORD value) + INT bIsRemapped
    ///   if Pages.Num()==0 &amp;&amp; CharactersPerPage==0 (KnowWonder extension): FString FontName + INT Height
    ///     — a "TrueType by name" font drawn by the system at runtime (HP1: Batang / Tahoma / system).
    /// Glyph lookup: c → Pages[c / CharactersPerPage].Characters[c % CharactersPerPage].
    /// Data quirk: HPBase.u MedInkFont pages Texture17/19/21/23 are 256x16 but their glyphs span V=1..16, one row
    /// past the page; consumers should clamp (or wrap like the UE1 tiler's VMask — **uncertain** which the game did).
    /// </summary>
    public sealed class Font
    {
        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public string Name => Export.Name;
        public string Path => Export.Path;
        public PropertyList Properties { get; private set; }

        public List<FontPage> Pages { get; private set; }
        public int CharactersPerPage { get; private set; }
        /// <summary>CharRemap pairs (from → to); empty for every HP1 font. Absent before v69.</summary>
        public List<KeyValuePair<ushort, ushort>> CharRemap { get; private set; }
        public bool IsRemapped { get; private set; }

        /// <summary>KnowWonder TrueType-by-name font face (null for bitmap fonts).</summary>
        public string TrueTypeName { get; private set; }
        public int TrueTypeHeight { get; private set; }
        public bool IsTrueType => TrueTypeName != null;
        public bool IsBitmap => Pages.Count > 0;

        public int NativeTail { get; private set; }

        public static Font Read(Package pkg, ExportEntry e)
        {
            if (pkg == null) throw new ArgumentNullException(nameof(pkg));
            if (e == null) throw new ArgumentNullException(nameof(e));
            var props = ObjectReader.ReadObject(pkg, e, out var r);
            var f = new Font { Package = pkg, Export = e, Properties = props, Pages = new List<FontPage>() };
            if (pkg.Version >= 100) return ReadUe2(pkg, e, r, f);
            int np = r.Index();
            if (np < 0 || np > 4096) throw new UFormatException($"{pkg.Name}.{e.Path}: bad font page count {np}");
            for (int i = 0; i < np; i++)
            {
                var page = new FontPage { TextureRef = r.Index() };
                page.TexturePath = page.TextureRef == 0 ? null : pkg.ObjectPath(page.TextureRef);
                int nc = r.Index();
                if (nc < 0 || nc > 65536) throw new UFormatException($"{pkg.Name}.{e.Path}: bad glyph count {nc}");
                page.Characters = new FontCharacter[nc];
                for (int c = 0; c < nc; c++)
                    page.Characters[c] = new FontCharacter(r.I32(), r.I32(), r.I32(), r.I32());
                f.Pages.Add(page);
            }
            f.CharactersPerPage = r.I32();
            if ((f.CharactersPerPage & (f.CharactersPerPage - 1)) != 0)
                throw new UFormatException($"{pkg.Name}.{e.Path}: CharactersPerPage {f.CharactersPerPage} not a power of two");
            f.CharRemap = new List<KeyValuePair<ushort, ushort>>();
            // Engine.dll!0x942f0: "if (Ar.Ver() < 0x45) bIsRemapped = 0; else Ar << CharRemap << bIsRemapped".
            if (pkg.Version >= 69)
            {
                int n = r.Index();
                if (n < 0 || n > 65536) throw new UFormatException($"{pkg.Name}.{e.Path}: bad CharRemap count {n}");
                for (int i = 0; i < n; i++)
                {
                    ushort from = r.U16();
                    ushort to = r.U16();
                    f.CharRemap.Add(new KeyValuePair<ushort, ushort>(from, to));
                }
                f.IsRemapped = r.I32() != 0;
            }
            // Engine.dll!0x942f0 (KnowWonder build): "if (Pages.Num()==0 && CharactersPerPage==0) Ar << FontName << Height".
            // The HP1 engine reads it unconditionally under that condition (all 12 HP1 cases are v76);
            // the Remaining guard keeps stock-Epic empty fonts (no trailer) readable — **uncertain** for other builds.
            if (np == 0 && f.CharactersPerPage == 0 && !r.AtEnd)
            {
                f.TrueTypeName = r.FString();
                f.TrueTypeHeight = r.I32();
            }
            f.NativeTail = r.Remaining;
            return f;
        }

        /// <summary>
        /// UE2 UFont (HP3, package v129): TArray&lt;FFontCharacter&gt; Characters (INT StartU, StartV, USize, VSize, BYTE
        /// TextureIndex) + TArray&lt;UTexture*&gt; Textures, then INT Kerning, TMap&lt;WORD,WORD&gt; CharRemap and INT IsRemapped
        /// (read when present; checked on HGame.HPBigInkFont: 256 glyphs × 17 bytes, then the textures). Mapped onto the UE1
        /// model with one page per character (CharactersPerPage = 1), each page naming its glyph's texture, so every
        /// consumer of <see cref="Pages"/> works unchanged.
        /// </summary>
        static Font ReadUe2(Package pkg, ExportEntry e, UReader r, Font f)
        {
            int nc = r.Index();
            if (nc < 0 || nc > 65536) throw new UFormatException($"{pkg.Name}.{e.Path}: bad UE2 glyph count {nc}");
            var chars = new FontCharacter[nc];
            var texIndex = new byte[nc];
            for (int c = 0; c < nc; c++)
            {
                chars[c] = new FontCharacter(r.I32(), r.I32(), r.I32(), r.I32());
                texIndex[c] = r.U8();
            }
            int nt = r.Index();
            if (nt < 0 || nt > 4096) throw new UFormatException($"{pkg.Name}.{e.Path}: bad UE2 texture count {nt}");
            var texRefs = new int[nt];
            for (int t = 0; t < nt; t++) texRefs[t] = r.Index();
            for (int c = 0; c < nc; c++)
            {
                int tr = texIndex[c] < nt ? texRefs[texIndex[c]] : 0;
                f.Pages.Add(new FontPage { TextureRef = tr, TexturePath = tr == 0 ? null : pkg.ObjectPath(tr), Characters = new[] { chars[c] } });
            }
            f.CharactersPerPage = 1;
            f.CharRemap = new List<KeyValuePair<ushort, ushort>>();
            if (r.Remaining >= 4) r.I32(); // Kerning
            if (r.Remaining >= 1)
            {
                int n = r.Index();
                if (n >= 0 && n <= 65536 && r.Remaining >= n * 4)
                {
                    for (int i = 0; i < n; i++) { ushort from = r.U16(); ushort to = r.U16(); f.CharRemap.Add(new KeyValuePair<ushort, ushort>(from, to)); }
                    if (r.Remaining >= 4) f.IsRemapped = r.I32() != 0;
                }
            }
            f.NativeTail = r.Remaining;
            return f;
        }

        /// <summary>Glyph of a character code (after CharRemap when bIsRemapped), or false when the font has none.</summary>
        public bool TryGetGlyph(int c, out int pageIndex, out FontCharacter glyph)
        {
            pageIndex = -1;
            glyph = default;
            if (IsRemapped)
                foreach (var kv in CharRemap)
                    if (kv.Key == c) { c = kv.Value; break; }
            if (CharactersPerPage <= 0 || c < 0) return false;
            int p = c / CharactersPerPage, i = c % CharactersPerPage;
            if (p >= Pages.Count || i >= Pages[p].Characters.Length) return false;
            pageIndex = p;
            glyph = Pages[p].Characters[i];
            return true;
        }

        public override string ToString() =>
            IsTrueType ? $"Font {Path} TrueType '{TrueTypeName}' {TrueTypeHeight}" : $"Font {Path} {Pages.Count}x{CharactersPerPage}";
    }
}
