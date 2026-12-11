// Surfmancer - Ice Track
// Look reference: Frozone ice slides — frosty white snow deck on top, translucent
// turquoise ice body with vertical white streaks, icicle fringe hanging underneath,
// bright fresnel rim, sparkles, and a glowing "crystallize" flash as each segment forms.
//
// Mesh data contract (written by IceTrack.cs):
//   uv0     : x = distance along track (m), y = profile param (0 top -> 1 icicle tip)
//   uv1     : x = across (-1..1), y = spawn time (_SurfTime when the segment was created)
//   uv2     : xyz = centerline position (used to grow geometry out of the spine)
//   color   : r = top deck, g = icicle curtain, b = taper (0..1)
// Global   : _SurfTime (set by IceTrack every frame)
Shader "Surfmancer/IceTrack"
{
    Properties
    {
        _FrostColor ("Frost (Top Deck)", Color) = (0.78, 0.86, 0.96, 1)
        _IceColor ("Ice", Color) = (0.32, 0.78, 0.92, 1)
        _DeepColor ("Deep Ice", Color) = (0.06, 0.36, 0.62, 1)
        _RimColor ("Rim", Color) = (0.78, 0.96, 1.0, 1)
        _RimPower ("Rim Power", Range(0.5, 8)) = 2.6
        _FormColor ("Formation Glow", Color) = (0.35, 0.8, 1.0, 1)
        _FormTime ("Formation Time", Float) = 0.35
        _FrostScale ("Frost Noise Scale", Float) = 1.6
        _StreakScale ("Streak Scale", Float) = 3
        _SparkleDensity ("Sparkle Threshold", Range(0, 1)) = 0.93
        _SparkleIntensity ("Sparkle Intensity", Float) = 2.5
        _IcicleFreq ("Icicle Frequency (per m)", Float) = 2.2
        _IcicleMin ("Icicle Min Length", Range(0, 1)) = 0.25
        _InnerDepth ("Inner Crack Depth", Float) = 0.6
        _Translucency ("Translucency", Range(0, 2)) = 0.9
        _Melt ("Melt", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _FrostColor;
            half4 _IceColor;
            half4 _DeepColor;
            half4 _RimColor;
            half4 _FormColor;
            float _RimPower;
            float _FormTime;
            float _FrostScale;
            float _StreakScale;
            float _SparkleDensity;
            float _SparkleIntensity;
            float _IcicleFreq;
            float _IcicleMin;
            float _InnerDepth;
            float _Translucency;
            float _Melt;
        CBUFFER_END

        float _SurfTime;

        // ---------- noise ----------
        float Hash11(float p)
        {
            p = frac(p * 0.1031);
            p *= p + 33.33;
            p *= p + p;
            return frac(p);
        }

        float Hash31(float3 p3)
        {
            p3 = frac(p3 * 0.1031);
            p3 += dot(p3, p3.zyx + 31.32);
            return frac((p3.x + p3.y) * p3.z);
        }

        float3 Hash33(float3 p3)
        {
            p3 = frac(p3 * float3(0.1031, 0.1030, 0.0973));
            p3 += dot(p3, p3.yxz + 33.33);
            return frac((p3.xxy + p3.yxx) * p3.zyx);
        }

        float VNoise(float3 p)
        {
            float3 i = floor(p);
            float3 f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            float a = lerp(lerp(Hash31(i), Hash31(i + float3(1, 0, 0)), f.x),
                           lerp(Hash31(i + float3(0, 1, 0)), Hash31(i + float3(1, 1, 0)), f.x), f.y);
            float b = lerp(lerp(Hash31(i + float3(0, 0, 1)), Hash31(i + float3(1, 0, 1)), f.x),
                           lerp(Hash31(i + float3(0, 1, 1)), Hash31(i + float3(1, 1, 1)), f.x), f.y);
            return lerp(a, b, f.z);
        }

        float Fbm(float3 p)
        {
            float s = 0.0;
            float a = 0.5;
            [unroll] for (int k = 0; k < 4; k++)
            {
                s += a * VNoise(p);
                p = p * 2.03 + 17.1;
                a *= 0.5;
            }
            return s;
        }

        // ---------- shared geometry ----------
        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float2 uv0        : TEXCOORD0;
            float2 uv1        : TEXCOORD1;
            float3 center     : TEXCOORD2;
            half4  color      : COLOR;
        };

        float EaseOutBack(float x)
        {
            const float c1 = 1.70158;
            const float c3 = c1 + 1.0;
            float t = x - 1.0;
            return 1.0 + c3 * t * t * t + c1 * t * t;
        }

        // Grows each ring of the profile out of the track spine as it forms, shrinks it as it melts.
        float3 GrowPositionOS(Attributes v, out float age)
        {
            age = _SurfTime - v.uv1.y;
            float formTime = max(_FormTime, 0.01) * (v.color.g > 0.5 ? 2.5 : 1.0);
            float g = EaseOutBack(saturate(age / formTime));
            g *= (1.0 - _Melt * 0.45) * v.color.b;
            return lerp(v.center, v.positionOS.xyz, g);
        }

        // > 0 where the icicle curtain is solid. t = 0 at the hull, 1 at the deepest tip.
        float IcicleMask(float dist, float t)
        {
            float m = 1.0 - _Melt;

            float c1 = dist * _IcicleFreq;
            float id1 = floor(c1);
            float len1 = lerp(_IcicleMin, 1.0, Hash11(id1 * 1.37 + 0.5)) * m;
            float s1 = (1.0 - t / max(len1, 1e-3)) * 0.5 - abs(frac(c1) - 0.5);

            float c2 = dist * _IcicleFreq * 2.3 + 0.37;
            float id2 = floor(c2);
            float len2 = lerp(_IcicleMin * 0.5, 0.65, Hash11(id2 * 2.11 + 3.1)) * m;
            float s2 = (1.0 - t / max(len2, 1e-3)) * 0.5 - abs(frac(c2) - 0.5);

            float solid = 0.1 * m - t;
            return max(max(s1, s2), solid);
        }

        void ClipIce(float3 positionWS, float dist, float v, half curtain)
        {
            // Melt dissolve
            float n = Fbm(positionWS * _FrostScale);
            clip(n + 0.3 - _Melt * 1.3);
            if (curtain > 0.5)
                clip(IcicleMask(dist, v));
        }
        ENDHLSL

        // ------------------------------------------------------------------ Forward
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 data       : TEXCOORD2; // dist, v, across, age
                half4  color      : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float age;
                float3 posOS = GrowPositionOS(v, age);
                o.positionWS = TransformObjectToWorld(posOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.data = float4(v.uv0.x, v.uv0.y, v.uv1.x, age);
                o.color = v.color;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                float dist = i.data.x;
                float v = i.data.y;
                float across = i.data.z;
                float age = i.data.w;
                half top = i.color.r;
                half curtain = i.color.g;

                ClipIce(i.positionWS, dist, v, curtain);

                float3 N = normalize(i.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
                float3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float atten = light.shadowAttenuation * light.distanceAttenuation;
                float ndl = dot(N, light.direction);
                float wrap = saturate((ndl + 0.5) / 1.5);

                // --- body ice (sides + icicles): turquoise -> deep, with parallax cracks and white streaks
                float3 inner = i.positionWS - V * _InnerDepth;
                float cracks = 1.0 - abs(VNoise(inner * 1.7) * 2.0 - 1.0);
                cracks = pow(saturate(cracks), 10.0);
                float depthMix = saturate(v * 1.1 + (Fbm(inner * 0.9) - 0.5) * 0.7);
                half3 sideCol = lerp(_IceColor.rgb, _DeepColor.rgb, depthMix);
                float vstreak = smoothstep(0.55, 0.85, VNoise(float3(dist * 3.0, v * 0.6, across * 2.0)));
                sideCol = lerp(sideCol, _FrostColor.rgb, vstreak * 0.6 * (1.0 - v * 0.5));
                sideCol += cracks * _RimColor.rgb * 0.6;
                // icicle tips go clear/bright
                sideCol = lerp(sideCol, _RimColor.rgb, curtain * smoothstep(0.5, 1.0, v) * 0.5);

                // --- top deck: packed snow / frost with skate scratches along the track
                float frost = Fbm(i.positionWS * _FrostScale * 2.0);
                float scratch = VNoise(float3(dist * _StreakScale * 0.15, across * _StreakScale * 8.0, 0.0));
                half3 topCol = _FrostColor.rgb * lerp(0.8, 1.06, frost);
                topCol = lerp(topCol, _IceColor.rgb, smoothstep(0.58, 0.85, scratch) * 0.5);
                topCol = lerp(topCol, _IceColor.rgb * 0.9, smoothstep(0.45, 1.0, abs(across)) * 0.8);
                // frosty lavender shading in the dips, like the reference
                topCol *= lerp(float3(0.82, 0.8, 0.95), 1.0, frost);

                half3 albedo = lerp(sideCol, topCol, top);

                // --- lighting
                half3 ambient = SampleSH(N);
                half3 col = albedo * (light.color * wrap * atten + ambient);

                // light bleeding through the ice
                float3 transDir = normalize(light.direction + N * 0.4);
                float trans = pow(saturate(dot(V, -transDir)), 4.0) * _Translucency;
                col += _IceColor.rgb * light.color * trans * (1.0 - top * 0.7);

                // glossy highlight
                float3 H = normalize(light.direction + V);
                float spec = pow(saturate(dot(N, H)), 96.0) * atten * (0.5 + top);
                col += spec * light.color;

                // fresnel rim
                float fres = pow(1.0 - saturate(dot(N, V)), _RimPower);
                col += fres * _RimColor.rgb * 0.75;

                // sparkles: tiny cells that glint depending on view angle
                float3 cell = floor(i.positionWS * 14.0);
                float sh = Hash31(cell);
                float3 facet = normalize(Hash33(cell) - 0.5);
                float glint = pow(saturate(dot(reflect(-V, N), normalize(light.direction + facet * 0.6))), 24.0);
                col += step(_SparkleDensity, sh) * glint * _SparkleIntensity * (0.4 + top) * atten;

                // crystallize flash when the segment forms
                float form = 1.0 - saturate(age / (_FormTime * 2.0));
                col += _FormColor.rgb * form * form * 1.2;

                // melting: wetter and darker
                col = lerp(col, col * 0.65 + _IceColor.rgb * 0.15, _Melt);

                col = MixFog(col, i.fogFactor);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------ Shadows
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 data       : TEXCOORD1;
                half4  color      : TEXCOORD2;
            };

            Varyings ShadowVert(Attributes v)
            {
                Varyings o;
                float age;
                float3 posWS = TransformObjectToWorld(GrowPositionOS(v, age));
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDir = normalize(_LightPosition - posWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(posWS, nWS, lightDir)));
                o.positionWS = posWS;
                o.data = v.uv0;
                o.color = v.color;
                return o;
            }

            half4 ShadowFrag(Varyings i) : SV_Target
            {
                ClipIce(i.positionWS, i.data.x, i.data.y, i.color.g);
                return 0;
            }
            ENDHLSL
        }

        // ------------------------------------------------------------------ Depth (water foam / intersections use it)
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 data       : TEXCOORD1;
                half4  color      : TEXCOORD2;
            };

            Varyings DepthVert(Attributes v)
            {
                Varyings o;
                float age;
                o.positionWS = TransformObjectToWorld(GrowPositionOS(v, age));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.data = v.uv0;
                o.color = v.color;
                return o;
            }

            half DepthFrag(Varyings i) : SV_Target
            {
                ClipIce(i.positionWS, i.data.x, i.data.y, i.color.g);
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DNVert
            #pragma fragment DNFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float2 data       : TEXCOORD2;
                half4  color      : TEXCOORD3;
            };

            Varyings DNVert(Attributes v)
            {
                Varyings o;
                float age;
                o.positionWS = TransformObjectToWorld(GrowPositionOS(v, age));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.data = v.uv0;
                o.color = v.color;
                return o;
            }

            half4 DNFrag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                ClipIce(i.positionWS, i.data.x, i.data.y, i.color.g);
                float3 n = normalize(i.normalWS) * IS_FRONT_VFACE(face, 1.0, -1.0);
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 oct = PackNormalOctQuadEncode(n);
                    float2 remapped = saturate(oct * 0.5 + 0.5);
                    return half4(PackFloat2To888(remapped), 0.0);
                #else
                    return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }
    FallBack Off
}
