// UE2 (HP3) level surfaces for the remake (H3.3, docs/milestones/H3.3.md).
//
// One shader for BSP sections, static meshes and terrain:
//   _LightMode 0  BSP: texture × lightmap (UV1, _LightMap page rebuilt at load by Ue2Lighting from the per-light
//                 visibility bits; texels hold irradiance/2).
//   _LightMode 1  static meshes / terrain: texture × vertex colour (StaticMeshInstance colours / terrain vertex colours).
//   _LightMode 2  unlit (PF_Unlit sections, materials without lighting): texture as is.
// Light is applied ×_LightScale (2 = the UE2 modulate-2× convention, **uncertain**) on sRGB-encoded values, then the
// result is converted to linear once (as UE1Surface does for the original's gamma-space device).
// Blend/ZWrite/Cull/alpha test come from Ue2LevelBuilder (UE2 material blend → device state, an approximation of the UE2
// material graph: Ue2Materials).
Shader "HPRemake/UE2Surface"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _LightMap ("Lightmap page", 2D) = "white" {}
        _LightMode ("Light mode (0 lightmap, 1 vertex colour, 2 unlit)", Float) = 0
        _LightScale ("Light scale", Float) = 2
        _Tint ("Tint", Color) = (1,1,1,1)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Toggle] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _AlphaClip ("Alpha test", Float) = 0
        _Cutoff ("Alpha ref", Float) = 0.5
        _Pan ("Pan (UV per second)", Vector) = (0,0,0,0)
        _VertexAlpha ("Alpha x vertex alpha (UE2 terrain layer passes)", Float) = 0
        _ZoneFog ("Zone distance fog (start, end in Unity units, enabled)", Vector) = (0,0,0,0)
        _ZoneFogColor ("Zone distance fog colour (sRGB)", Color) = (0,0,0,1)
        _Opacity ("Opacity (UE2 Actor.SetOpacity: FinalBlend FB_AlphaBlend + ColorModifier alpha)", Float) = 1
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _MainTex_ST;
        float4 _LightMap_ST;
        half _LightMode;
        half _LightScale;
        half4 _Tint;
        half _AlphaClip;
        half _Cutoff;
        float4 _Pan;
        half _VertexAlpha;
        float4 _ZoneFog;
        half4 _ZoneFogColor;
        half _Opacity;
    CBUFFER_END

    TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
    TEXTURE2D(_LightMap); SAMPLER(sampler_LightMap);
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "UE2Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                half4 color       : COLOR;
                float fog         : TEXCOORD2;
                float depth       : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv + frac(_Pan.xy * _Time.y);
                o.uv1 = v.uv1;
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                o.depth = o.positionCS.w;   // perspective: view depth
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                if (_AlphaClip > 0.5) clip(c.a - _Cutoff);
                // UE2 terrain layer passes: the layer's alpha map per vertex (Ue2TerrainGeometry).
                if (_VertexAlpha > 0.5) c.a *= i.color.a;
                float3 light;
                if (_LightMode < 0.5) light = SAMPLE_TEXTURE2D(_LightMap, sampler_LightMap, i.uv1).rgb * _LightScale;
                else if (_LightMode < 1.5) light = i.color.rgb * _LightScale;
                else light = float3(1, 1, 1);
                light *= _Tint.rgb;
                float3 tex = LinearToSRGB(c.rgb);
                // H3.11: UE2 zone distance fog — linear in view depth from DistanceFogStart to DistanceFogEnd, blended in the
                // device's gamma space (as the light above). Per renderer (Ue2LevelBuilder.ApplyFog); off when _ZoneFog.z = 0.
                float3 lit = saturate(tex * light);
                if (_ZoneFog.z > 0.5)
                {
                    float f = saturate((i.depth - _ZoneFog.x) / max(_ZoneFog.y - _ZoneFog.x, 1e-3));
                    lit = lerp(lit, _ZoneFogColor.rgb, f);
                }
                c.rgb = SRGBToLinear(lit);
                c.rgb = MixFog(c.rgb, i.fog);
                // FB1126 T20: AActor::SetOpacity's ColorModifier alpha (1 unless the presenter fades the actor).
                c.a *= _Opacity;
                return c;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings DepthVert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }
            half DepthFrag(Varyings i) : SV_Target
            {
                if (_AlphaClip > 0.5) clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a - _Cutoff);
                return i.positionCS.z;
            }
            ENDHLSL
        }
    }
}
