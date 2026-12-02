// P1.3 (p1next): the PS1 screen fade (!0x284F4): a full-screen monochrome rectangle drawn with semi-transparency
// mode 2 (screen - colour, clamped at 0), or opaque black once the fade value reaches 0x100.
// P1.3 round 6: also the transition wipes (PsxWipe): the subtracted grey is _Darken x the vertex grey.
Shader "HPRemake/PsxFade"
{
    Properties
    {
        _Darken ("Subtracted grey (0..1)", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Blend One One
            BlendOp RevSub
            ZTest Always
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            float _Darken;
            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; };
            Varyings vert(Attributes i) { Varyings o; o.positionCS = TransformObjectToHClip(i.positionOS.xyz); o.color = i.color; return o; }
            half4 frag(Varyings i) : SV_Target { half g = _Darken * i.color.r; return half4(g, g, g, 0); }
            ENDHLSL
        }
    }
}
