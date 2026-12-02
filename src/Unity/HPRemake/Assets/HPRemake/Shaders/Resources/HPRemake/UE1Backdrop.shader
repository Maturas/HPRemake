// PF_FakeBackdrop surfaces: show the sky zone as seen by the sky camera (SkyZoneRig) at this pixel.
// UE1 rule: the SkyZoneInfo zone is rendered from the sky zone's location with the viewer's rotation and appears
// wherever a backdrop surface is (Engine ZoneInfo.uc LinkToSkybox picks the SkyZoneInfo; URender draws it behind).
// Without a sky zone the surface is drawn with its own texture.
Shader "HPRemake/UE1Backdrop"
{
    Properties
    {
        _MainTex ("Texture (no sky zone)", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "UE1Backdrop"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
            CBUFFER_END
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_HPSkyTex); SAMPLER(sampler_HPSkyTex);
            float _HPSkyEnabled;
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float4 screen : TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                // Viewport-relative position (the sky target has the camera's pixel size, also for split-screen views).
                o.screen = ComputeScreenPos(o.positionCS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                if (_HPSkyEnabled > 0.5)
                {
                    float2 suv = i.screen.xy / i.screen.w;
                    return half4(SAMPLE_TEXTURE2D(_HPSkyTex, sampler_HPSkyTex, suv).rgb, 1);
                }
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex V
            #pragma fragment F
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float4 V(float4 p : POSITION) : SV_POSITION { return TransformObjectToHClip(p.xyz); }
            half F(float4 p : SV_POSITION) : SV_Target { return p.z; }
            ENDHLSL
        }
    }
}
