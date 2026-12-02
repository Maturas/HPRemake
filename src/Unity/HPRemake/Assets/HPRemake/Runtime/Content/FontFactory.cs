using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using UnityEngine;
using UFont = Unreal.Formats.Textures.Font;

namespace HPRemake.Content
{
    /// <summary>A UFont with its page textures.</summary>
    public sealed class FontAsset
    {
        public string Key;
        public UFont Font;
        public DecodedTexture[] Pages;
        public TextureAsset[] PageTextures;
        public string Description => Font.IsTrueType ? $"TrueType '{Font.TrueTypeName}' height {Font.TrueTypeHeight} (drawn by the system at runtime)"
                                                     : $"{Font.Pages.Count} page(s) × {Font.CharactersPerPage} glyphs";
    }

    /// <summary>
    /// UFont → glyph pages (+ a CPU text renderer for the browser preview). Glyph lookup c → Pages[c / CharactersPerPage]
    /// .Characters[c % CharactersPerPage] (Engine.dll!0x942f0 UFont::Serialize layout, Textures/Font.cs).
    /// </summary>
    public sealed class FontFactory
    {
        readonly GameContentSource _src;
        readonly Dictionary<string, FontAsset> _fonts = new Dictionary<string, FontAsset>(StringComparer.OrdinalIgnoreCase);

        internal FontFactory(GameContentSource src) { _src = src; }

        public FontAsset Get(AssetEntry entry)
        {
            if (_fonts.TryGetValue(entry.Key, out var f)) return f;
            var (pkg, e) = _src.Open(entry);
            f = Load(pkg, e, entry.Key);
            _fonts[entry.Key] = f;
            return f;
        }

        public FontAsset Get(string fullPath)
        {
            if (_fonts.TryGetValue(fullPath, out var f)) return f;
            if (!_src.TryResolve(fullPath, "Font", out var pkg, out var e)) return null;
            f = Load(pkg, e, fullPath);
            _fonts[fullPath] = f;
            return f;
        }

        FontAsset Load(Package pkg, ExportEntry e, string key)
        {
            var font = UFont.Read(pkg, e);
            var a = new FontAsset { Key = key, Font = font, Pages = new DecodedTexture[font.Pages.Count], PageTextures = new TextureAsset[font.Pages.Count] };
            for (int i = 0; i < font.Pages.Count; i++)
            {
                int r = font.Pages[i].TextureRef;
                if (r == 0 || !_src.TryResolve(pkg, r, out var tp, out var te)) continue;
                string path = tp.Name + "." + te.Path;
                a.PageTextures[i] = _src.Textures.Get(path);
                a.Pages[i] = a.PageTextures[i]?.Data;
            }
            return a;
        }

        /// <summary>
        /// Renders a line of text with the font's glyphs into a new Texture2D (rows top to bottom like every texture
        /// here). Glyph rows past the page are clamped (HPBase MedInkFont data quirk, Textures/Font.cs; uncertain whether
        /// the game wrapped instead).
        /// </summary>
        public static Texture2D RenderText(FontAsset f, string text)
        {
            if (f == null || f.Font.IsTrueType || string.IsNullOrEmpty(text)) return null;
            int w = 0, h = 1;
            foreach (char c in text)
                if (f.Font.TryGetGlyph(c, out _, out var g)) { w += Math.Max(0, g.USize); h = Math.Max(h, g.VSize); }
            if (w == 0) return null;
            var px = new byte[w * h * 4];
            int x0 = 0;
            foreach (char c in text)
            {
                if (!f.Font.TryGetGlyph(c, out int page, out var g) || g.USize <= 0) continue;
                var d = page < f.Pages.Length ? f.Pages[page] : null;
                if (d != null)
                    for (int y = 0; y < g.VSize; y++)
                        for (int x = 0; x < g.USize; x++)
                        {
                            int sx = Mathf.Clamp(g.StartU + x, 0, d.Width - 1), sy = Mathf.Clamp(g.StartV + y, 0, d.Height - 1);
                            int s = (sy * d.Width + sx) * 4, o = (y * w + x0 + x) * 4;
                            Buffer.BlockCopy(d.MipsRgba[0], s, px, o, 4);
                        }
                x0 += g.USize;
            }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, name = f.Key + " sample" };
            t.SetPixelData(px, 0);
            t.Apply(false, true);
            return t;
        }

        public void Clear() => _fonts.Clear();
    }
}
