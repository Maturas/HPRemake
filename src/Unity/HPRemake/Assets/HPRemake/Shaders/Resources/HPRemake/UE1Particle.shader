// Camera-facing particle quads for the HP.Fx ParticleFX simulation (UE1 PPRIM_Billboard): every vertex carries its
// particle's centre (POSITION, world space) and its corner offset in view space (TEXCOORD1, metres, spin applied on
// the CPU), so one mesh serves every splitscreen camera. Blend = the system's Style through the same device states as
// UE1Surface (MaterialLibrary.ApplyDeviceState). Vertex colour = the particle's colour × alpha (translucent) or colour
// with alpha (masked/normal).
Shader "HPRemake/UE1Particle"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 10
        [Toggle] _ZWrite ("ZWrite", Float) = 0
        _AlphaClip ("Alpha test", Float) = 0
        _Cutoff ("Alpha ref", Float) = 0.5
        _OutputScale ("Output scale", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Name "UE1Particle"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half _AlphaClip;
                half _Cutoff;
                half _OutputScale;
            CBUFFER_END
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 corner : TEXCOORD1; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 centerWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 vs = TransformWorldToView(centerWS) + float3(v.corner.xy, 0);
                o.positionCS = TransformWViewToHClip(vs);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv) * i.color;
                if (_AlphaClip > 0.5) clip(c.a - _Cutoff);
                c.rgb *= _OutputScale;
                return c;
            }
            ENDHLSL
        }
    }
}
