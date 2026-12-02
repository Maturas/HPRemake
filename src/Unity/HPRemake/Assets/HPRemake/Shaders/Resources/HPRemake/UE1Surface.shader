// UE1 surface / mesh draw modes for the HP1 remake (docs/milestones/M1.md §1 "Materials").
//
// Blend states follow HP1's D3D device, D3DDrv.dll!0x92c0 UD3DRenderDevice::SetBlending (D3D7 render states):
//   PF_Translucent (0x4)   ALPHABLEND, SRC=ONE(2),       DEST=INVSRCCOLOR(4)
//   PF_Modulated   (0x40)  ALPHABLEND, SRC=DESTCOLOR(9), DEST=SRCCOLOR(3)
//   PF_Invisible   (0x1)   ALPHABLEND, SRC=ZERO(1),      DEST=ONE(2)
//   ZWRITEENABLE only when none of Translucent|Modulated|0x10000000 is set
//   ALPHATESTENABLE = PF_Masked, cleared when PF_Translucent is set
//   MAG/MINFILTER = POINT for PF_NoSmooth (0x800), else LINEAR
// The C# side (MaterialLibrary) turns PolyFlags into the _SrcBlend/_DstBlend/_ZWrite/_AlphaClip/_Cull values.
//
// Lighting is a global keyword set by LightingController:
//   (none)                 "Unlit" placeholder: texture colour at full brightness (UE1 PF_Unlit look).
//   HP_LIGHTING_MODERN     Not the original: Unity realtime lights (Forward+), optional shadows (modern option).
//   HP_LIGHTING_LIGHTMAP   Faithful UE1 lighting (docs/specs/ue1-lighting.md §8, §11): vertex colour alpha selects
//                          1 = BSP lightmap (atlas _HPLightMap via UV1, animated layers _HPLayers), 0.5 = per-vertex
//                          UE1 mesh lighting (colour.rgb), 0 = no lighting (texture as is). Modulation happens on
//                          sRGB-encoded values like the original D3D device; converted to linear once at the end.
Shader "HPRemake/UE1Surface"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst Blend", Float) = 0
        [Toggle] _ZWrite ("ZWrite", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _AlphaClip ("Alpha test (PF_Masked)", Float) = 0
        _Cutoff ("Alpha ref", Float) = 0.5
        _NoSmooth ("PF_NoSmooth (point sampling)", Float) = 0
        _Unlit ("PF_Unlit / bUnlit", Float) = 0
        _OutputScale ("Output scale (modulated in linear space)", Float) = 1
        _Pan ("Auto pan (UV/s xy), small wavy (z), unused (w)", Vector) = (0,0,0,0)
        _TexelToUV ("1/(USize*DrawScale), 1/(VSize*DrawScale)", Vector) = (0,0,0,0)
        _DepthOffsetFactor ("Depth offset factor (movers behind coplanar BSP)", Float) = 0
        _DepthOffsetUnits ("Depth offset units", Float) = 0
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _MainTex_ST;
        half4 _Color;
        half _AlphaClip;
        half _Cutoff;
        half _NoSmooth;
        half _Unlit;
        half _OutputScale;
        float4 _Pan;
        float4 _TexelToUV;
    CBUFFER_END

    TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
    // Faithful lighting globals (FaithfulLighting.cs).
    TEXTURE2D(_HPLightMap); SAMPLER(sampler_HPLightMap);
    TEXTURE2D_ARRAY(_HPLayers); SAMPLER(sampler_HPLayers);
    TEXTURE2D(_HPLightData);      // per animated light: row 0 colour c(t) rgb + flags, row 1 Unreal location + phase term, row 2 waver a,b, wave kind
    TEXTURE2D(_HPSurfLayers);     // per lightmap rect with layers: texel k = animated light index of layer k
    float _HPFrame;
    float _HPAtlasSize;
    // Moving ("dynamic", ue1-lighting.md §4 Opt 2) lights, FaithfulLighting.SetDynamicLights: Unreal location + world
    // radius R; palette colour c (rgb) + waver a; waver b, kind (1 = LE_NonIncidence), R/(R-Inner), unused.
    #define HP_MAX_DYN 8
    float4 _HPDynPos[HP_MAX_DYN];
    float4 _HPDynCol[HP_MAX_DYN];
    float4 _HPDynPar[HP_MAX_DYN];
    float _HPDynCount;
    // Mover brushes (owner feedback L52, FaithfulLighting.LightMover, set per renderer by a MaterialPropertyBlock): the
    // static lights reaching the mover (Unreal location + world radius R; colour rgb + 1 for bDarkLight; unused,
    // 1 = LE_NonIncidence, R/(R-Inner), unused) and the zone ambient in 7-bit lightmap units (w = 1 marks a lit mover).
    #define HP_MAX_MOV 8
    float4 _HPMovPos[HP_MAX_MOV];
    float4 _HPMovCol[HP_MAX_MOV];
    float4 _HPMovPar[HP_MAX_MOV];
    float _HPMovCount;
    float4 _HPMovAmbient;
    SAMPLER(sampler_point_repeat);

    // Level.TimeSeconds of the presentation clock (set by LightingController every frame).
    float _HPTime;
    half4 _HPAmbient;

    // Auto pan and small-wavy, Render.dll!0x251b0 URender::DrawFrame:
    //   PanU += round(Zone.TexUPanSpeed * TimeSeconds * 8960) & 0x3ffff) / 256   (PF_AutoUPan, same for V)
    //   PF_SmallWavy: PanU += 8 sin(t) + 4 cos(2.3 t);  PanV += 8 cos(t) + 4 sin(2.3 t)
    // and the device subtracts the (negated) pan, so U grows by pan / (USize * DrawScale).
    // _Pan.xy already holds TexPanSpeed * 35 * _TexelToUV (texels per second → UV per second).
    float2 UE1Pan(float2 uv)
    {
        float2 pan = frac(_Pan.xy * _HPTime / 1.0);
        if (_Pan.z > 0.5)
        {
            float t = _HPTime;
            pan += float2(8.0 * sin(t) + 4.0 * cos(2.3 * t), 8.0 * cos(t) + 4.0 * sin(2.3 * t)) * _TexelToUV.xy;
        }
        return uv + pan;
    }

    // Debug view matching reflauncher -whitetex (lighting-only comparison captures): texture colour white, alpha kept.
    float _HPWhiteTex;

    half4 SampleUE1(float2 uv)
    {
        half4 c = _NoSmooth > 0.5 ? SAMPLE_TEXTURE2D(_MainTex, sampler_point_repeat, uv) : SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
        if (_HPWhiteTex > 0.5) c.rgb = 1;
        return c * _Color;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "UE1Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_Cull]
            Offset [_DepthOffsetFactor], [_DepthOffsetUnits]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ HP_LIGHTING_MODERN HP_LIGHTING_LIGHTMAP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float2 uv2        : TEXCOORD2;
                // Mover brushes (L52 round-4 follow-up, FaithfulLighting.LightMover): per vertex, the weight of each of the
                // up to 8 mover lights on this vertex's surface — the mean of that light's stored shadow mask, 0 when the
                // surface's stored light list does not hold the light.
                float4 movW0      : TEXCOORD3;
                float4 movW1      : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float2 uv1        : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half3 normalWS    : TEXCOORD3;
                half4 color       : COLOR;
                // Layer row / layer count of the lightmap rect (integers, constant per polygon). Owner feedback L43/L46
                // (render4): interpolated, they came out as e.g. 4.9999997 on some pixels and (int) truncated them, so
                // those pixels read another rect's layer lights or dropped the last layer — the thin lines/speckles on
                // every surface with animated/script-controlled light layers (HP1 TriggerLights, HP2 Torch_light/Darklight).
                nointerpolation float2 uv2 : TEXCOORD4;
                nointerpolation float4 movW0 : TEXCOORD5;
                nointerpolation float4 movW1 : TEXCOORD6;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = UE1Pan(v.uv);
                o.uv1 = v.uv1;
                o.uv2 = v.uv2;
                o.movW0 = v.movW0;
                o.movW1 = v.movW1;
                o.color = v.color;
                return o;
            }

            half3 ModernLighting(float3 positionWS, half3 normalWS, float4 positionCS)
            {
                InputData inputData = (InputData)0;
                inputData.positionWS = positionWS;
                inputData.normalWS = normalWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
                half4 shadowMask = half4(1, 1, 1, 1);
                half3 c = _HPAmbient.rgb;
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(positionWS), positionWS, shadowMask);
                c += mainLight.color * (mainLight.distanceAttenuation * mainLight.shadowAttenuation) * saturate(dot(normalWS, mainLight.direction));
            #if defined(_ADDITIONAL_LIGHTS)
                uint pixelLightCount = GetAdditionalLightsCount();
            #if USE_CLUSTER_LIGHT_LOOP
                [loop] for (uint li = 0; li < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); li++)
                {
                    Light dl = GetAdditionalLight(li, positionWS, shadowMask);
                    c += dl.color * (dl.distanceAttenuation * dl.shadowAttenuation) * saturate(dot(normalWS, dl.direction));
                }
            #endif
                LIGHT_LOOP_BEGIN(pixelLightCount)
                    Light light = GetAdditionalLight(lightIndex, positionWS, shadowMask);
                    c += light.color * (light.distanceAttenuation * light.shadowAttenuation) * saturate(dot(normalWS, light.direction));
                LIGHT_LOOP_END
            #endif
                return c;
            }

            float SinTab(int i) { return sin(6.28318530718 * (float)(i & 0x3fff) / 16384.0); }

            // SpatialEffects.WaveFactor (Render.dll!0x4350 SlowWave, !0x5320 Interference), per pixel here, per texel in
            // the original. d = pixel − light in Unreal units, phase = WaveTime + Phase·256.
            float WaveFactor(float kind, float3 d, int phase)
            {
                if (kind < 1.5)
                {
                    int w = (int)round(length(d) * 1024.0);
                    return 0.7 + 0.3 * SinTab((w - phase) >> 2);
                }
                float a = atan2(sqrt(d.x * d.x + d.y * d.y), d.z);
                int wi = (int)round((a * 11.0 + (float)phase * 9.58738e-05) * 65536.0 * 0.15915494);
                return (SinTab((wi + 0x4000) >> 2) + 1.0) * 0.5;
            }

            float Hash(float2 p, float f) { return frac(sin(dot(p, float2(12.9898, 78.233)) + f * 0.618034) * 43758.5453); }

            // UE1 lightmap value L7 (0..127) at this pixel: base atlas (2·L7) + animated/dynamic layers merged like
            // FLightManager Merge (Render.dll!0x3420): 7-bit saturating add, or subtract for bDarkLight.
            // Dynamic lights on a lightmapped pixel (no shadow mask: illumination 127·term, SurfaceLighting rules per pixel):
            // Point term Falloff(d)/d · |(L−O)·N|/R = Falloff(d)·|cos|, NonIncidence Falloff(d); ×R/(R−Inner) clamped to 1;
            // waver; then the 7-bit palette min(127, I·c) added with saturation. Not occluded (no mask, as the original).
            float3 DynamicL7(float3 base, float3 pU, float3 nU, float2 uv)
            {
                [loop] for (int k = 0; k < min((int)_HPDynCount, HP_MAX_DYN); k++)
                {
                    float4 L = _HPDynPos[k];
                    float3 D = pU - L.xyz;
                    float d2 = dot(D, D);
                    float q = d2 / max(L.w * L.w, 1.0);
                    if (q >= 1.0) continue;
                    float dn = max(sqrt(q), 1.0 / 64.0);
                    float fall = 2.0 * dn * dn * dn - 3.0 * dn * dn + 1.0;
                    float4 P = _HPDynPar[k];
                    float term = P.y > 0.5 ? fall : fall * abs(dot(D, nU)) / max(sqrt(d2), 1e-3);
                    term = min(1.0, term * P.z);
                    float I = round(127.0 * term);
                    float4 C = _HPDynCol[k];
                    if (C.w > 0 || P.x > 0) I = floor(I * (C.w + P.x * Hash(floor(uv * _HPAtlasSize), _HPFrame + 97 + k)));
                    base = min(127.0, base + min(127.0, floor(I * C.rgb)));
                }
                return base;
            }

            // UE1 mesh lighting of a dynamic light at a pixel (ue1-lighting.md §7): min(1, (R−dist)/(R−Inner))·inc·colour,
            // inc = 2·ScaleGlow·cos (ScaleGlow 1 assumed), added to the vertex colour.
            float3 DynamicMesh(float3 m, float3 pU, float3 nU)
            {
                [loop] for (int k = 0; k < min((int)_HPDynCount, HP_MAX_DYN); k++)
                {
                    float4 L = _HPDynPos[k];
                    float3 D = L.xyz - pU;
                    float dist = length(D);
                    if (dist >= L.w || dist < 1e-3) continue;
                    float4 P = _HPDynPar[k];
                    float f = min(1.0, (L.w - dist) / max(L.w / max(P.z, 1.0), 1.0));
                    float inc = max(0.0, 2.0 * dot(D / dist, nU));
                    m += f * inc * _HPDynCol[k].rgb;
                }
                return min(m, 1.0);
            }

            // Mover brush surfaces (L52): BSP surface rules per pixel (ue1-lighting.md §6: zone ambient, then each light
            // Falloff(d)·cos·R/(R−Inner), I = round(127·term), 7-bit saturating add / bDarkLight subtract of min(127, I·c)),
            // then the moving lights. **Not the original (labelled)**: no shadow mask (the brush's own shadow bits are not
            // rebuilt), lights facing the back of a face add nothing, spot cones and time effects are not evaluated
            // (colour at the last relight). Before this movers took the UE1 *mesh* rule with its specular term, which with
            // the eye along the normal added up to 2·cos² per light: wall pieces far brighter than the walls around them.
            //
            // L52 round-4 follow-up: a mover whose brush stores per-surface lighting (MoverLighting; every mover on the HP1/HP2
            // maps checked) takes only the lights its surface lists, each weighted by the mean of its stored shadow mask
            // (_HPMovPar.w = 1 marks such a light; movW = the per-surface weights). **Not the original (labelled):** the mask
            // is averaged over the surface instead of applied per lumel.
            float3 MoverL7(float3 pU, float3 nU, float4 w0, float4 w1)
            {
                float3 base = _HPMovAmbient.rgb;
                [loop] for (int k = 0; k < min((int)_HPMovCount, HP_MAX_MOV); k++)
                {
                    float4 L = _HPMovPos[k];
                    float3 D = L.xyz - pU;
                    float d2 = dot(D, D);
                    float q = d2 / max(L.w * L.w, 1.0);
                    if (q >= 1.0) continue;
                    float dn = max(sqrt(q), 1.0 / 64.0);
                    float fall = 2.0 * dn * dn * dn - 3.0 * dn * dn + 1.0;
                    float4 P = _HPMovPar[k];
                    float term = P.y > 0.5 ? fall : fall * max(0.0, dot(D, nU)) / max(sqrt(d2), 1e-3);
                    term = min(1.0, term * P.z);
                    if (P.w > 0.5) term *= (k < 4 ? w0[k & 3] : w1[k & 3]);
                    float4 C = _HPMovCol[k];
                    float3 add = min(127.0, floor(round(127.0 * term) * C.rgb));
                    base = C.w > 0.5 ? max(0.0, base - add) : min(127.0, base + add);
                }
                return base;
            }

            float3 LightMapL7(float2 uv, float2 layerInfo, float3 positionWS, float3 normalWS)
            {
                float3 base = SAMPLE_TEXTURE2D(_HPLightMap, sampler_HPLightMap, uv).rgb * 255.0 / 2.0;
                int row = (int)round(layerInfo.x);
                int n = (int)round(layerInfo.y);
                float3 pU = float3(positionWS.z, positionWS.x, positionWS.y) / 0.02; // UnrealSpace inverse
                if (_HPDynCount > 0.5) base = DynamicL7(base, pU, normalize(float3(normalWS.z, normalWS.x, normalWS.y)), uv);
                if (n <= 0) return base;
                [loop] for (int k = 0; k < min(n, 32); k++)
                {
                    int li = (int)LOAD_TEXTURE2D(_HPSurfLayers, int2(k, row)).r;
                    float4 L = SAMPLE_TEXTURE2D_ARRAY(_HPLayers, sampler_HPLayers, uv, k >> 2);
                    float I = L[k & 3] * 255.0;
                    float4 c0 = LOAD_TEXTURE2D(_HPLightData, int2(li, 0));
                    float4 c1 = LOAD_TEXTURE2D(_HPLightData, int2(li, 1));
                    float4 c2 = LOAD_TEXTURE2D(_HPLightData, int2(li, 2));
                    if (c2.x > 0 || c2.y > 0)  // waver: I' = floor(I·(a + b·r)), r per texel and frame
                        I = floor(I * (c2.x + c2.y * Hash(floor(uv * _HPAtlasSize), _HPFrame + li)));
                    if (c2.z > 0.5) I = round(I * WaveFactor(c2.z, pU - c1.xyz, (int)c1.w));
                    float3 add = min(127.0, floor(I * c0.rgb));
                    base = c0.a > 0.5 ? max(0.0, base - add) : min(127.0, base + add);
                }
                return base;
            }

            half4 Frag(Varyings i, bool isFront : SV_IsFrontFace) : SV_Target
            {
                half4 c = SampleUE1(i.uv);
                if (_AlphaClip > 0.5) clip(c.a - _Cutoff);
                half3 light = half3(1, 1, 1);
            #if defined(HP_LIGHTING_MODERN)
                if (_Unlit < 0.5)
                {
                    half3 n = normalize(i.normalWS) * (isFront ? 1.0 : -1.0);
                    light = ModernLighting(i.positionWS, n, i.positionCS);
                }
            #elif defined(HP_LIGHTING_LIGHTMAP)
                if (_Unlit < 0.5 && i.color.a > 0.25)
                {
                    // D3D device (spec §8): pixel = min(255, texture · 4·L7/255) on stored (sRGB-encoded) values;
                    // mesh vertex colour modulates 1x (spec §11, **uncertain**). Convert to linear once at the end.
                    float3 tex = LinearToSRGB(c.rgb);
                    float3 m;
                    if (i.color.a > 0.75) m = 4.0 * LightMapL7(i.uv1, i.uv2, i.positionWS, i.normalWS) / 255.0;
                    else if (_HPMovAmbient.w > 0.5)
                    {
                        float3 pU = float3(i.positionWS.z, i.positionWS.x, i.positionWS.y) / 0.02;
                        float3 nw = normalize(i.normalWS) * (isFront ? 1.0 : -1.0);
                        float3 nU = float3(nw.z, nw.x, nw.y);
                        float3 l7 = MoverL7(pU, nU, i.movW0, i.movW1);
                        if (_HPDynCount > 0.5) l7 = DynamicL7(l7, pU, nU, i.uv1);
                        m = 4.0 * l7 / 255.0;
                    }
                    else
                    {
                        m = i.color.rgb;
                        if (_HPDynCount > 0.5)
                        {
                            float3 nw = normalize(i.normalWS) * (isFront ? 1.0 : -1.0);
                            m = DynamicMesh(m, float3(i.positionWS.z, i.positionWS.x, i.positionWS.y) / 0.02, float3(nw.z, nw.x, nw.y));
                        }
                    }
                    c.rgb = SRGBToLinear(saturate(tex * m)) * _OutputScale;
                    return c;
                }
            #endif
                c.rgb *= light * _OutputScale;
                return c;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings ShadowVert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS)));
                o.uv = v.uv;
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
                if (_AlphaClip > 0.5) clip(SampleUE1(UE1Pan(i.uv)).a - _Cutoff);
                return 0;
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
            Offset [_DepthOffsetFactor], [_DepthOffsetUnits]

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
                if (_AlphaClip > 0.5) clip(SampleUE1(UE1Pan(i.uv)).a - _Cutoff);
                return i.positionCS.z;
            }
            ENDHLSL
        }
    }
}
