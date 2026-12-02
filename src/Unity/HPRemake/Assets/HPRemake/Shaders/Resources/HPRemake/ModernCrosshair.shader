// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §1): our own stylised crosshair,
// drawn procedurally from signed distances on a camera-facing quad (no game data): a centre dot in a thin circle that
// tightens, turns gold and gains four diamond notches when the aim is locked on a spell target (K12); a soft dark halo
// keeps it readable on bright and dark walls.
Shader "HPRemake/ModernCrosshair"
{
    Properties
    {
        _Color ("Colour", Color) = (0.96, 0.93, 0.82, 1)
        _LockColor ("Locked colour", Color) = (1.0, 0.78, 0.25, 1)
        _Lock ("Locked (0..1)", Float) = 0
        _Alpha ("Opacity", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ModernCrosshair"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _LockColor;
                half _Lock;
                half _Alpha;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            float SdBox(float2 p, float2 b) { float2 d = abs(p) - b; return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0); }

            // K12 (owner 2026-11-13): restyled after the minimal reticle of modern wizarding action games (Hogwarts Legacy
            // style, our own procedural art): a small centre dot inside a thin circle; on lock-on the circle tightens and
            // turns gold and four small diamond notches appear on it (N/E/S/W). A soft dark halo instead of a hard outline.
            float SdDiamond(float2 p, float s) { p = abs(p); return (p.x + p.y - s) * 0.7071068; }

            // Distance to the crosshair shape (negative inside), p in [-1, 1].
            float Shape(float2 p, float lockT)
            {
                float d = length(p) - 0.06;                                    // centre dot
                float rr = lerp(0.62, 0.50, lockT);                            // the circle tightens on lock-on
                float ring = abs(length(p) - rr) - lerp(0.022, 0.03, lockT);
                d = min(d, ring);
                float notches = 1e3;                                           // four diamonds on the circle when locked
                notches = min(notches, SdDiamond(p - float2(rr, 0), 0.11));
                notches = min(notches, SdDiamond(p + float2(rr, 0), 0.11));
                notches = min(notches, SdDiamond(p - float2(0, rr), 0.11));
                notches = min(notches, SdDiamond(p + float2(0, rr), 0.11));
                notches += (1.0 - lockT) * 0.5;
                return min(d, notches);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float lockT = saturate(_Lock);
                float d = Shape(i.uv, lockT);
                float w = max(fwidth(d), 1e-4);
                float fill = 1.0 - smoothstep(-w, w, d);
                float halo = 1.0 - smoothstep(0.0, 0.12, d);                   // soft shadow around the strokes
                half3 col = lerp(_Color.rgb, _LockColor.rgb, lockT);
                half3 rgb = lerp(half3(0.02, 0.02, 0.04), col, fill / max(max(fill, halo * 0.45), 1e-4));
                half alpha = max(fill, halo * 0.45) * _Alpha;
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
