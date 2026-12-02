// Modern render mode (docs/milestones/P1.0.md §4): perspective-correct, trilinear-filtered decoded atlas at the
// native resolution, Gouraud colour (128 = 1.0) in float, alpha-tested transparent texels, no snapping or dither.
// P1.1: the same semi-transparency split as the faithful mode (_StpPass, abr blend state from the material); the
// texel's STP bit is read from the VRAM (the decoded atlas keeps only "transparent or not").
Shader "HPRemake/PsxModern"
{
    Properties
    {
        _MainTex ("Decoded atlas (RGBA)", 2D) = "white" {}
        _Vram ("VRAM (R16, 1024x512)", 2D) = "black" {}
        _Cutoff ("Alpha cutoff", Float) = 0.5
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
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        Pass
        {
            Name "PsxModern"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite [_ZWrite]
            BlendOp [_BlendOp]
            Blend [_SrcBlend] [_DstBlend]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            Texture2D<float> _Vram;
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Cutoff, _StpPass, _BlendAlpha, _SrcBlend, _DstBlend, _BlendOp, _ZWrite, _Discard;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float2 texel : TEXCOORD0; float4 page : TEXCOORD1; float4 mode : TEXCOORD2; float2 atlasUv : TEXCOORD3; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; float2 texel : TEXCOORD2; nointerpolation float4 page : TEXCOORD3; nointerpolation float4 mode : TEXCOORD1; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.atlasUv;
                o.texel = v.texel;
                o.page = v.page;
                o.mode = v.mode;
                return o;
            }

            uint Word(int x, int y) { return (uint)round(_Vram.Load(int3(x & 1023, y & 511, 0)) * 65535.0); }

            half4 Frag(Varyings i, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                if (_Discard > 0.5) discard;
                if (i.mode.w > 0.5 && !IS_FRONT_VFACE(facing, true, false)) discard;
                float3 shade = i.color.rgb * 255.0 / 128.0;
                float3 c;
                bool stp = true;
                if (i.mode.z > 0.5)
                {
                    half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);   // gamma-encoded art (linear texture import)
                    clip(t.a - _Cutoff);
                    c = saturate(t.rgb * shade);
                    if (_StpPass > 0.5)
                    {
                        int u = (int)floor(i.texel.x) & 255, v = (int)floor(i.texel.y) & 255;
                        int tx = (int)i.page.x, ty = (int)i.page.y + v, cx = (int)i.page.z, cy = (int)i.page.w;
                        int depth = (int)(i.mode.x + 0.5);
                        uint w;
                        if (depth == 0) { w = Word(tx + (u >> 2), ty); w = Word(cx + ((w >> ((u & 3) * 4)) & 15), cy); }
                        else if (depth == 1) { w = Word(tx + (u >> 1), ty); w = Word(cx + ((w >> ((u & 1) * 8)) & 255), cy); }
                        else w = Word(tx + u, ty);
                        stp = (w & 0x8000) != 0;
                    }
                }
                else c = saturate(0.5 * shade);
                if (_StpPass > 1.5 && !stp) discard;
                if (_StpPass > 0.5 && _StpPass < 1.5 && stp) discard;
                return half4(c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4), _StpPass > 1.5 ? _BlendAlpha : 1);
            }
            ENDHLSL
        }
    }
}
