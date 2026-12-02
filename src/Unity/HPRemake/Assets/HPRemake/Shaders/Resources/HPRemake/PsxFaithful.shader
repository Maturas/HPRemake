// Faithful PS1 render mode (docs/milestones/P1.0.md §4, P1.1): vertex snapping to the internal pixel grid, affine
// (screen-space linear) texture coordinates, texels fetched from the real VRAM with the CLUT lookup (4/8/15-bit),
// colour 0x0000 transparent, Gouraud modulation texel * colour / 128, 15-bit output with the PS1 GPU's 4x4 ordered
// dither.
// P1.1: semi-transparency. A semi-transparent primitive (face flag 0x2000) blends only its texels with the STP bit
// (bit 15) set, with the texture page's abr equation (0: B/2 + F/2, 1: B + F, 2: B - F, 3: B + F/4); its other texels
// are opaque. _StpPass: 0 = every texel opaque (normal primitives), 1 = only non-STP texels (opaque part of a
// semi-transparent primitive), 2 = only STP texels (blended part; blend state from the material).
// Use the projected vertex depth for clipping and occlusion. PsxScene sorts primitive submission separately.
// Not the original: blending happens on the sRGB target in linear space, not on 15-bit framebuffer values.
Shader "HPRemake/PsxFaithful"
{
    Properties
    {
        _Vram ("VRAM (R16, 1024x512)", 2D) = "black" {}
        _StpPass ("STP pass", Float) = 0
        _BlendAlpha ("Blend alpha", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 0
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp ("Op", Float) = 0
        _ZWrite ("ZWrite", Float) = 1
        _Discard ("Draw nothing", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            Name "PsxFaithful"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite [_ZWrite]
            BlendOp [_BlendOp]
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            Texture2D<float> _Vram;
            float4 _PsxRes;   // internal resolution (global)
            CBUFFER_START(UnityPerMaterial)
                float _StpPass, _BlendAlpha, _SrcBlend, _DstBlend, _BlendOp, _ZWrite, _Discard;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 texel : TEXCOORD0;
                float4 page : TEXCOORD1;   // tpage x, y; clut x, y (VRAM words)
                float4 mode : TEXCOORD2;   // depth mode, abr, textured
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                noperspective float2 texel : TEXCOORD0;      // affine mapping
                noperspective float4 color : COLOR;          // Gouraud is screen-linear on the PS1 too
                nointerpolation float4 page : TEXCOORD1;
                nointerpolation float4 mode : TEXCOORD2;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float4 cs = TransformObjectToHClip(v.positionOS.xyz);
                float2 res = max(_PsxRes.xy, float2(1, 1));
                if (cs.w > 0)
                {
                    // GTE screen coordinates are integers: snap to the internal pixel grid
                    float2 ndc = cs.xy / cs.w;
                    ndc = round(ndc * res * 0.5) / (res * 0.5);
                    cs.xy = ndc * cs.w;
                }
                o.positionCS = cs;
                o.texel = v.texel;
                o.color = v.color;
                o.page = v.page;
                o.mode = v.mode;
                return o;
            }

            float3 ToLinear(float3 c) { return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4); }
            uint Word(int x, int y) { return (uint)round(_Vram.Load(int3(x & 1023, y & 511, 0)) * 65535.0); }

            static const float Dither[16] = { -4, 0, -3, 1,  2, -2, 3, -1,  -3, 1, -4, 0,  3, -1, 2, -2 };

            half4 Frag(Varyings i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                if (_Discard > 0.5) discard;
                if (i.mode.w > 0.5 && !IS_FRONT_VFACE(facing, true, false)) discard;
                float3 c255;
                float3 shade = i.color.rgb * 255.0 / 128.0;   // 128 = 1.0
                bool stp = true;                             // untextured semi-transparent primitives blend everywhere
                if (i.mode.z > 0.5)
                {
                    int u = (int)floor(i.texel.x) & 255, v = (int)floor(i.texel.y) & 255;
                    int tx = (int)i.page.x, ty = (int)i.page.y + v, cx = (int)i.page.z, cy = (int)i.page.w;
                    int depth = (int)(i.mode.x + 0.5);
                    uint c;
                    if (depth == 0) { uint w = Word(tx + (u >> 2), ty); c = Word(cx + ((w >> ((u & 3) * 4)) & 15), cy); }
                    else if (depth == 1) { uint w = Word(tx + (u >> 1), ty); c = Word(cx + ((w >> ((u & 1) * 8)) & 255), cy); }
                    else c = Word(tx + u, ty);
                    if (c == 0) discard;                         // 0x0000 = transparent texel
                    stp = (c & 0x8000) != 0;
                    float3 t5 = float3(c & 31, (c >> 5) & 31, (c >> 10) & 31);
                    c255 = t5 * 8.0 * shade;                     // GPU works on 5-bit texels shifted to 8 bits
                }
                else c255 = 255.0 * shade * 0.5;
                if (_StpPass > 1.5 && !stp) discard;
                if (_StpPass > 0.5 && _StpPass < 1.5 && stp) discard;
                // 4x4 ordered dither, then truncate to 5 bits per channel (15-bit framebuffer)
                int2 px = (int2)i.positionCS.xy & 3;
                c255 = clamp(c255 + Dither[px.y * 4 + px.x], 0, 255);
                float3 c5 = floor(c255 / 8.0);
                float3 srgb = c5 / 31.0;
                return half4(ToLinear(srgb), _StpPass > 1.5 ? _BlendAlpha : 1);
            }
            ENDHLSL
        }
    }
}
