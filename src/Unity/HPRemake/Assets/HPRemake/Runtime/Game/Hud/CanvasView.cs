using System;
using System.Collections.Generic;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Game
{
    /// <summary><see cref="ICanvasContent"/> over the game's content: bitmap UFonts and texture sizes/flags (main thread).</summary>
    public sealed class CanvasContent : ICanvasContent
    {
        readonly GameContentSource _src;
        readonly Dictionary<string, CanvasFont> _fonts = new Dictionary<string, CanvasFont>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, (int u, int v, bool masked)> _tex = new Dictionary<string, (int, int, bool)>(StringComparer.OrdinalIgnoreCase);

        public CanvasContent(GameContentSource src) { _src = src; }

        public CanvasFont Font(string path)
        {
            if (string.IsNullOrEmpty(path) || _src == null) return null;
            if (_fonts.TryGetValue(path, out var f)) return f;
            FontAsset fa = null;
            try { fa = _src.Fonts.Get(path); }
            catch (Exception ex) { Debug.LogWarning($"[Canvas] font {path}: {ex.Message}"); }
            if (fa != null && fa.Font.IsBitmap)
            {
                f = new CanvasFont { Path = path, CharactersPerPage = fa.Font.CharactersPerPage, Pages = new CanvasFont.Page[fa.Font.Pages.Count] };
                for (int p = 0; p < fa.Font.Pages.Count; p++)
                {
                    var src = fa.Font.Pages[p];
                    var page = new CanvasFont.Page { Texture = fa.PageTextures[p]?.Data?.Key, Chars = new CanvasFont.Glyph[src.Characters.Length] };
                    for (int c = 0; c < src.Characters.Length; c++)
                        page.Chars[c] = new CanvasFont.Glyph { StartU = src.Characters[c].StartU, StartV = src.Characters[c].StartV, USize = src.Characters[c].USize, VSize = src.Characters[c].VSize };
                    f.Pages[p] = page;
                }
            }
            else if (fa != null) f = new CanvasFont { Path = path, RenderNative = true };
            _fonts[path] = f;
            return f;
        }

        public bool TextureInfo(string path, out int uSize, out int vSize, out bool masked)
        {
            uSize = vSize = 0; masked = false;
            if (string.IsNullOrEmpty(path) || _src == null) return false;
            if (!_tex.TryGetValue(path, out var t))
            {
                DecodedTexture d = null;
                try { d = _src.Textures.DecodeAsync(path).Result; }
                catch (Exception ex) { Debug.LogWarning($"[Canvas] texture {path}: {ex.InnerException?.Message ?? ex.Message}"); }
                t = d != null ? (d.Width, d.Height, d.Masked || (d.PolyFlags & 2) != 0) : (0, 0, false);
                _tex[path] = t;
            }
            uSize = t.u; vSize = t.v; masked = t.masked;
            return t.u > 0;
        }
    }

    /// <summary>
    /// Draws a <see cref="CanvasFrame"/> (one player's HUD from the UE1 canvas port) inside a UI Toolkit element laid
    /// over that player's viewport: canvas pixels scale uniformly to the element height (SizeY), so the 640×480-style
    /// layout of the original keeps its proportions; the canvas width is SizeY × the view's aspect (right-anchored items
    /// stay at the right edge because the script places them from Canvas.SizeX).
    /// Draw modes: PF_Masked → the masked texture upload (palette index 0 transparent) with alpha blending; normal →
    /// opaque upload; PF_NoSmooth → point sampling. **Approximation**: PF_Translucent / PF_Modulated (not used by the
    /// HP1 HUD or subtitles) are drawn alpha-blended at 50 % (UI Toolkit has no additive or multiplicative blend).
    /// </summary>
    public sealed class CanvasView : VisualElement
    {
        public CanvasFrame Frame;
        public GameContentSource Content;
        /// <summary>Textures that are not in the game's packages (the book's save thumbnails, "bmp:…"), checked first.</summary>
        public Func<string, Texture2D> ExtraTexture;
        /// <summary>Items drawn in the last repaint (tests).</summary>
        public int LastDrawn { get; private set; }

        public CanvasView()
        {
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = 0; style.top = 0; style.right = 0; style.bottom = 0;
            style.overflow = Overflow.Hidden;
            generateVisualContent += Generate;
        }

        public void Refresh() => MarkDirtyRepaint();

        static readonly Dictionary<string, Texture2D> _translucent = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// PF_Translucent (UE1: src + dst·(1 − src)) through alpha blending (src'·a + dst·(1 − a)): an upload with
        /// a = max(R, G, B) and colour = src/a gives src + dst·(1 − max(src)) — exact for grey texels, close otherwise.
        /// </summary>
        Texture2D TranslucentVariant(string path)
        {
            if (_translucent.TryGetValue(path, out var t) && t != null) return t;
            TextureAsset a;
            try { a = Content.Textures.Get(path, false); }
            catch (Exception) { return null; }
            var d = a?.Data;
            if (d?.MipsRgba == null || d.MipsRgba.Length == 0) return null;
            var src = d.MipsRgba[0];
            var px = new byte[src.Length];
            for (int i = 0; i + 3 < src.Length; i += 4)
            {
                int r = src[i], g = src[i + 1], b = src[i + 2];
                int m = Math.Max(r, Math.Max(g, b));
                if (m == 0) continue;
                px[i] = (byte)(r * 255 / m); px[i + 1] = (byte)(g * 255 / m); px[i + 2] = (byte)(b * 255 / m); px[i + 3] = (byte)m;
            }
            // Filtering as the D3D device (UE1Surface notes: POINT only for PF_NoSmooth, else LINEAR). Owner feedback L45
            // (render4): the HP2 health bar's translucent black back (HP2HealthBlack, Style 3) was point-sampled and showed
            // as a pixelated frame at the corners once scaled up.
            bool noSmooth = (d.PolyFlags & CanvasRecorder.PF_NoSmooth) != 0;
            t = new Texture2D(d.Width, d.Height, TextureFormat.RGBA32, false) { name = path + " (translucent)", filterMode = noSmooth ? FilterMode.Point : FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.SetPixelData(px, 0);
            t.Apply(false, true);
            _translucent[path] = t;
            return t;
        }

        Texture2D TextureFor(string path, uint flags)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (ExtraTexture != null) { var x = ExtraTexture(path); if (x != null) return x; }
            if (Content == null) return null;
            if ((flags & CanvasRecorder.PF_Translucent) != 0) { var tr = TranslucentVariant(path); if (tr != null) return tr; }
            TextureAsset a;
            try { a = Content.Textures.Get(path, (flags & CanvasRecorder.PF_Masked) != 0 ? true : (bool?)false); }
            catch (Exception) { return null; }
            if (a?.Texture == null) return null;
            if ((flags & CanvasRecorder.PF_NoSmooth) != 0 && a.Texture.filterMode != FilterMode.Point) a.Texture.filterMode = FilterMode.Point;
            return a.Texture;
        }

        void Generate(MeshGenerationContext mgc)
        {
            LastDrawn = 0;
            var f = Frame;
            if (f == null || f.SizeY <= 0 || f.Items.Count == 0) return;
            var r = contentRect;
            // Fit (a co-op view showing player 1's HUD may have another aspect): uniform scale, centred.
            float s = Mathf.Min(r.height / f.SizeY, f.SizeX > 0 ? r.width / f.SizeX : float.MaxValue);
            float ox = (r.width - f.SizeX * s) * 0.5f, oy = (r.height - f.SizeY * s) * 0.5f;
            foreach (var it in f.Items)
            {
                var tex = TextureFor(it.Texture, it.PolyFlags);
                if (tex == null) continue;
                var md = mgc.Allocate(4, 6, tex);
                float x0 = ox + it.X * s, y0 = oy + it.Y * s, x1 = ox + (it.X + it.W) * s, y1 = oy + (it.Y + it.H) * s;
                float iw = 1f / tex.width, ih = 1f / tex.height;
                // Texture rows are stored top row first (TextureFactory: row 0 = V 0 = Unity v 0), so texel V maps to
                // v = V / height and the top edge of the quad (UI y0) samples V.
                float u0 = it.U * iw, u1 = (it.U + it.UL) * iw;
                float v0 = it.V * ih, v1 = (it.V + it.VL) * ih;
                var reg = md.uvRegion;
                Vector2 Uv(float u, float v) => new Vector2(reg.x + u * reg.width, reg.y + v * reg.height);
                // Translucent: the variant texture carries the blend; modulated stays a 50 % approximation (unused by HP1's HUD).
                float a = (it.PolyFlags & CanvasRecorder.PF_Modulated) != 0 ? 0.5f : 1f;
                var tint = new Color32(it.R, it.G, it.B, (byte)(a * 255));
                md.SetAllVertices(new[]
                {
                    new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint, uv = Uv(u0, v0) },
                    new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = tint, uv = Uv(u1, v0) },
                    new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint, uv = Uv(u1, v1) },
                    new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = tint, uv = Uv(u0, v1) },
                });
                md.SetAllIndices(new ushort[] { 0, 1, 2, 2, 3, 0 });
                LastDrawn++;
            }
        }
    }
}
