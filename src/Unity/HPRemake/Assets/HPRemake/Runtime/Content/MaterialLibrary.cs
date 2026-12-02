using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using PF = Unreal.Formats.Levels.PolyFlags;

namespace HPRemake.Content
{
    /// <summary>What a material is drawn as.</summary>
    public enum SurfaceKind { Bsp, Mesh, Sprite, Backdrop, Gizmo }

    /// <summary>
    /// Builds and caches materials for UE1 draw modes (shaders in Assets/HPRemake/Shaders). PolyFlags → device state
    /// per D3DDrv.dll!0x92c0 UD3DRenderDevice::SetBlending (see UE1Surface.shader header).
    /// </summary>
    public static class MaterialLibrary
    {
        static Shader _surface, _sprite, _backdrop;
        static readonly Dictionary<string, Material> _cache = new Dictionary<string, Material>();

        /// <summary>PolyFlags bits that change how a surface is drawn (others are lighting/collision only).</summary>
        public const uint RenderFlags = PF.Invisible | PF.Masked | PF.Translucent | PF.Modulated | PF.FakeBackdrop |
                                        PF.TwoSided | PF.AutoUPan | PF.AutoVPan | PF.NoSmooth | PF.SmallWavy | PF.Unlit | 0x10000000u;

        public static Shader SurfaceShader => _surface != null ? _surface : (_surface = LoadShader("HPRemake/UE1Surface"));
        public static Shader SpriteShader => _sprite != null ? _sprite : (_sprite = LoadShader("HPRemake/UE1Sprite"));
        public static Shader BackdropShader => _backdrop != null ? _backdrop : (_backdrop = LoadShader("HPRemake/UE1Backdrop"));
        static Shader _mirror;
        /// <summary>PF_Mirrored overlay (MirrorRig, HP2).</summary>
        public static Shader MirrorShader => _mirror != null ? _mirror : (_mirror = LoadShader("HPRemake/UE1Mirror"));

        static Shader LoadShader(string name)
        {
            // The shaders live in a Resources folder so player builds include them (and all multi_compile variants).
            var s = Shader.Find(name) ?? Resources.Load<Shader>(name.Replace("HPRemake/", "HPRemake/"));
            if (s == null) throw new InvalidOperationException($"shader {name} not found");
            return s;
        }

        /// <summary>
        /// Factor that makes PF_Modulated (2·src·dst in the original's gamma-space frame buffer) come out the same in a
        /// linear-space frame buffer: (2 s d)^2.2 = 2^2.2 S D = 2 · (2^1.2 S) · D, so the shader scales its output by
        /// 2^1.2. Assumes a 2.2 power curve (sRGB is close but not identical — **uncertain** by a few percent).
        /// Additive PF_Translucent (src + dst·(1−src)) cannot be matched exactly in linear space and is left as is.
        /// </summary>
        public static float ModulateScale => QualitySettings.activeColorSpace == ColorSpace.Linear ? 2.2974f : 1f;

        /// <summary>Material for a texture drawn with PolyFlags (BSP surface, mesh material or sprite).</summary>
        /// <param name="panSpeed">Zone TexUPanSpeed/TexVPanSpeed (BSP only; used when PF_AutoUPan/AutoVPan is set).</param>
        /// <param name="mover">
        /// Mover brushes: drawn with a small depth offset behind coplanar level geometry. **Not the original:** where a
        /// mover face lies in a BSP face (the Lev3_Lumos gargoyle alcoves), the two z-fight; in UE1 both are lightmapped and
        /// look the same, here the mover has per-vertex mesh lighting that does not follow script lights (TriggerLight), so
        /// the fight showed as orange/blue pixel noise once a gargoyle lit its torch. The BSP face (lightmap) wins the tie.
        /// </param>
        /// <param name="sourceTag">
        /// The game whose content the texture comes from when it is not HP1 (null for HP1). Texture paths repeat across the
        /// games ("Skins.skharryTex0" is HP1's HarryPotter.u and HP2's HPModels.u texture): one process can hold both (the
        /// HP2-models option draws HP2 meshes in HP1 levels), and the cache must not hand one game's texture to the other.
        /// </param>
        public static Material Get(TextureAsset tex, uint polyFlags, SurfaceKind kind, Vector2 panSpeed = default, bool mover = false, string sourceTag = null)
        {
            uint flags = polyFlags & RenderFlags;
            // PerPolygon (software renderer): a masked texture is drawn masked whatever the polygon says
            // (PolyFlags | Texture->PolyFlags, the usual UE1 merge — **uncertain** for SoftDrv, chosen so that
            // index 0 never shows as its palette colour, e.g. the magenta key of the Quidditch banners).
            if (Masking == MaskingRule.PerPolygon && tex != null && tex.MaskedUpload && (flags & PF.Translucent) == 0) flags |= PF.Masked;
            string texKey = tex != null ? tex.Key : "<none>";
            string key = $"{kind}|{texKey}|{flags:X}|{panSpeed.x:0.###},{panSpeed.y:0.###}" + (mover ? "|mover" : "") + (sourceTag != null ? "|" + sourceTag : "");
            if (_cache.TryGetValue(key, out var m) && m != null) return m;

            if (kind == SurfaceKind.Backdrop)
            {
                m = new Material(BackdropShader) { name = key };
                m.SetTexture("_MainTex", tex != null ? tex.Texture : null);
                m.SetFloat("_Cull", (float)((flags & PF.TwoSided) != 0 ? CullMode.Off : CullMode.Back));
                _cache[key] = m;
                return m;
            }

            m = new Material(kind == SurfaceKind.Sprite || kind == SurfaceKind.Gizmo ? SpriteShader : SurfaceShader) { name = key };
            m.SetTexture("_MainTex", tex != null ? tex.Texture : null);
            ApplyDeviceState(m, flags, kind);
            if (mover && m.HasProperty("_DepthOffsetUnits")) { m.SetFloat("_DepthOffsetFactor", 1f); m.SetFloat("_DepthOffsetUnits", 2f); }

            if (kind == SurfaceKind.Bsp && tex != null)
            {
                float us = 1f / Mathf.Max(1f, tex.Data.Width * (tex.Data.DrawScale > 0 ? tex.Data.DrawScale : 1f));
                float vs = 1f / Mathf.Max(1f, tex.Data.Height * (tex.Data.DrawScale > 0 ? tex.Data.DrawScale : 1f));
                // 8960/256 = 35 texels per second per unit of pan speed (Render.dll!0x251b0, see UE1Surface.shader).
                float pu = (flags & PF.AutoUPan) != 0 ? panSpeed.x * 35f * us : 0f;
                float pv = (flags & PF.AutoVPan) != 0 ? panSpeed.y * 35f * vs : 0f;
                m.SetVector("_Pan", new Vector4(pu, pv, (flags & PF.SmallWavy) != 0 ? 1 : 0, 0));
                m.SetVector("_TexelToUV", new Vector4(us, vs, 0, 0));
            }
            _cache[key] = m;
            return m;
        }

        /// <summary>PolyFlags → blend/depth/cull/alpha-test (D3DDrv.dll!0x92c0).</summary>
        public static void ApplyDeviceState(Material m, uint flags, SurfaceKind kind)
        {
            bool translucent = (flags & PF.Translucent) != 0;
            bool modulated = (flags & PF.Modulated) != 0 && !translucent;
            bool highlighted = (flags & 0x10000000u) != 0;
            bool invisible = (flags & PF.Invisible) != 0;
            // "if (flags & 4) flags &= ~2": masking is dropped for translucent polys.
            bool masked = (flags & PF.Masked) != 0 && !translucent;
            BlendMode src = BlendMode.One, dst = BlendMode.Zero;
            if (invisible) { src = BlendMode.Zero; dst = BlendMode.One; }
            else if (highlighted) { src = translucent ? BlendMode.SrcAlpha : BlendMode.One; dst = BlendMode.OneMinusSrcAlpha; }
            else if (translucent) { src = BlendMode.One; dst = BlendMode.OneMinusSrcColor; }
            else if (modulated) { src = BlendMode.DstColor; dst = BlendMode.SrcColor; }
            bool zwrite = !(translucent || modulated || highlighted);
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
            m.SetFloat("_ZWrite", zwrite ? 1 : 0);
            m.SetFloat("_AlphaClip", masked ? 1 : 0);
            // D3D ALPHAREF for masked polys: not recovered from D3DDrv (render-state arguments lost in the decompile);
            // 0.5 is **uncertain** (texels are 0 or 255 before filtering, so only filtered edges depend on it).
            m.SetFloat("_Cutoff", 0.5f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)((flags & PF.TwoSided) != 0 || kind == SurfaceKind.Sprite ? CullMode.Off : CullMode.Back));
            if (m.HasProperty("_NoSmooth")) m.SetFloat("_NoSmooth", (flags & PF.NoSmooth) != 0 ? 1 : 0);
            // FB1119 L71: a modulated BSP/mover surface keeps its lightmap. DrawComplexSurface (D3DDrv.dll!0x3ac0, HP1 and
            // HP2) draws the texture with the surface's blending and then the lightmap with SetBlending(0x40) whatever
            // that blending was, so the frame behind a modulated surface is multiplied by 2·texture and by the lightmap:
            // HP2's Lumos walls (Modulated|NotSolid|HighShadowDetail, dark lightmaps) hide what is behind them until
            // Lumos (a dynamic light on the lightmap) lights them. Surfaces without a lightmap (vertex alpha 0) and
            // modulated meshes/sprites stay unlit as before.
            if (m.HasProperty("_Unlit")) m.SetFloat("_Unlit", (flags & PF.Unlit) != 0 || (modulated && kind != SurfaceKind.Bsp) || kind == SurfaceKind.Gizmo ? 1 : 0);
            m.SetFloat("_OutputScale", modulated ? ModulateScale : 1f);
            m.renderQueue = zwrite ? (masked ? (int)RenderQueue.AlphaTest : (int)RenderQueue.Geometry) : (int)RenderQueue.Transparent;
            m.SetOverrideTag("RenderType", zwrite ? (masked ? "TransparentCutout" : "Opaque") : "Transparent");
            m.SetShaderPassEnabled("ShadowCaster", zwrite && !invisible);
            m.SetShaderPassEnabled("DepthOnly", zwrite);
        }

        /// <summary>Which device's index-0 masking rule is reproduced (see <see cref="MaskingRule"/>).</summary>
        public static MaskingRule Masking = MaskingRule.PerPolygon; // owner's default 2026-11-07 (M1.md §5 item 0)

        /// <summary>
        /// The upload variant of a texture for a draw with <paramref name="drawFlags"/>: null = the texture's own
        /// bMasked (D3D rule, texture not on a masked BSP surface), true = masked.
        /// </summary>
        public static bool? UploadMasked(uint drawFlags, bool onMaskedBspSurface)
        {
            // Both rules OR the texture's own PolyFlags (bMasked, plus PF_Masked of BSP surfaces using it, which
            // URender::Precache Render.dll!0x1d6f0 ORs into the texture). PerPolygon adds the drawn polygon's flag.
            if (Masking == MaskingRule.PerPolygon && (drawFlags & PF.Masked) != 0 && (drawFlags & PF.Translucent) == 0) return true;
            return onMaskedBspSurface ? true : (bool?)null;
        }

        public static int Count => _cache.Count;

        public static void Clear()
        {
            foreach (var m in _cache.Values) UnityObjects.Destroy(m);
            _cache.Clear();
        }
    }
}
