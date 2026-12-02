// PF_Mirrored surfaces (HP2, owner feedback L13): the reflection rendered by MirrorRig, read at this pixel.
// UE1 rule (URender, mirror surfaces): the world is drawn again through the surface, reflected in its plane; the
// surface's own texture is not drawn over an opaque mirror (**uncertain**: translucent/modulated mirror textures, which
// the renderer blends over the reflection, are not handled — HP2's two mirrors are opaque).
// Drawn as an overlay on the BSP polygon (depth offset towards the viewer); without a reflection for this view the
// overlay draws nothing (the BSP surface underneath shows).
Shader "HPRemake/UE1Mirror"
{
    Properties { }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" }
        Pass
        {
            Name "UE1Mirror"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_HPMirrorTex); SAMPLER(sampler_HPMirrorTex);
            float _HPMirrorEnabled;
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 screen : TEXCOORD0; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.screen = ComputeScreenPos(o.positionCS);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                clip(_HPMirrorEnabled - 0.5);
                float2 suv = i.screen.xy / i.screen.w;
                return half4(SAMPLE_TEXTURE2D(_HPMirrorTex, sampler_HPMirrorTex, suv).rgb, 1);
            }
            ENDHLSL
        }
    }
}
