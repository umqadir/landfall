// Brass and dark enamel for the globe's stand, horizon ring and boat pin. Opaque, lit by the published main light
// and ambient (GGX specular, a soft procedural environment for reflections) with a self-illumination floor. Enamel
// is a dark dielectric under a clear coat. With _Ticks on, the top face carries engraved azimuth graduations
// (every 5 deg, longer every 10 and 30, longest at the cardinal points) measured from true north in object space.
Shader "Landfall/Desk/GlobeMetal"
{
    Properties
    {
        _BaseColor ("Base colour", Color) = (0.86, 0.66, 0.36, 1)
        _Metallic ("Metallic", Range(0, 1)) = 1
        _Roughness ("Roughness", Range(0.02, 1)) = 0.32
        _ClearCoat ("Clear coat", Range(0, 1)) = 0
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.06
        _Ticks ("Azimuth graduations", Float) = 0
        _TickInner ("Graduation inner radius (m)", Float) = 0.17
        _TickOuter ("Graduation outer radius (m)", Float) = 0.186
        _TickColor ("Graduation colour", Color) = (0.10, 0.07, 0.04, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            Name "GlobeMetal"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "GlobeCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Metallic;
                half _Roughness;
                half _ClearCoat;
                half _SelfIllum;
                float _Ticks;
                float _TickInner;
                float _TickOuter;
                half4 _TickColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 posWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 posOS : TEXCOORD2;
                float3 normalOS : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.posWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.posOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                return o;
            }

            float GlobeGgx(float nh, float a2) { float d = nh * nh * (a2 - 1.0) + 1.0; return a2 / (PI * d * d + 1e-7); }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 N = normalize(i.normalWS);
                float3 V = normalize(GetCameraPositionWS() - i.posWS);
                float3 L = normalize(_MainLightPosition.xyz);
                float3 lightCol = _MainLightColor.rgb;
                float3 amb = GlobeAmbient();
                float3 albedo = _BaseColor.rgb;
                float rough = _Roughness;

                // Engraved graduations on the top face: darker, slightly rougher metal in the cut.
                if (_Ticks > 0.5 && i.normalOS.y > 0.7)
                {
                    float2 xz = i.posOS.xz;
                    float rr = length(xz);
                    float az = atan2(xz.x, xz.y);                     // clockwise from true north
                    float2 dx = ddx(xz), dy = ddy(xz);
                    float r2 = max(dot(xz, xz), 1e-12);
                    float gAz = length(float2(xz.y * dx.x - xz.x * dx.y, xz.y * dy.x - xz.x * dy.y)) / r2;
                    float gR = max(length(float2(ddx(rr), ddy(rr))), 1e-7);
                    float step5 = PI / 36.0;
                    float k = round(az / step5);
                    int ik = ((int)k % 72 + 72) % 72;
                    float tickLen = (ik % 18 == 0) ? 0.55 : (ik % 6 == 0) ? 0.48 : (ik % 2 == 0) ? 0.36 : 0.22;
                    float tickW = (ik % 18 == 0) ? 1.7 : 1.15;
                    float dPx = abs(az - k * step5) / max(gAz, 1e-9);
                    float band = _TickOuter - _TickInner;
                    float inner = _TickOuter - band * tickLen;
                    float radial = saturate(0.5 - (inner - rr) / gR) * saturate(0.5 - (rr - (_TickOuter - band * 0.08)) / gR);
                    float tick = GlobeLine(dPx, tickW) * radial;
                    // A fine circle at the inner end of the shortest graduations.
                    float ringPx = abs(rr - (_TickOuter - band * 0.22)) / gR;
                    tick = max(tick, GlobeLine(ringPx, 1.0));
                    albedo = lerp(albedo, _TickColor.rgb, tick);
                    rough = lerp(rough, 0.7, tick);
                }

                float a = rough * rough;
                float a2 = a * a;
                float3 H = normalize(L + V);
                float nl = saturate(dot(N, L));
                float nv = saturate(dot(N, V)) + 1e-4;
                float nh = saturate(dot(N, H));
                float vh = saturate(dot(V, H));
                float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, _Metallic);
                float3 F = f0 + (1.0 - f0) * pow(1.0 - vh, 5.0);
                float k2 = a * 0.5;
                float Vis = 0.25 / ((nl * (1.0 - k2) + k2) * (nv * (1.0 - k2) + k2));
                float3 spec = GlobeGgx(nh, a2) * Vis * F * nl * lightCol;
                float3 diffuse = albedo * (1.0 - _Metallic) * (nl * lightCol + amb) / 1.0;

                float3 R = reflect(-V, N);
                float3 Rso = mul((float3x3)unity_WorldToObject, R);
                float3 envF = f0 + (max(1.0 - rough, f0) - f0) * pow(1.0 - nv, 5.0);
                float3 env = GlobeEnvironment(normalize(Rso), rough) * envF;

                float3 col = diffuse + spec + env;
                if (_ClearCoat > 0.001)
                {
                    float cF = GlobeFresnel(nv, 0.04) * _ClearCoat;
                    float nh2 = nh * nh, nh8 = nh2 * nh2 * nh2 * nh2, nh64 = nh8 * nh8 * nh8 * nh8 * nh8 * nh8 * nh8 * nh8;
                    col = col * (1.0 - cF) + GlobeEnvironment(normalize(Rso), 0.05) * cF + lightCol * nh64 * nh64 * 2.0 * _ClearCoat * nl;
                }
                col += albedo * _SelfIllum;
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
