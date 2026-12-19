// Heavy chart paper: warm off-white with procedural formation, fibre and tooth (each octave faded by the pixel
// footprint so nothing aliases), slightly darker toward the edges, and the printed border: a fine neat line round
// the map and a heavier outer frame line, with the scale band between them. Matte, lit by the main light and
// ambient and the red chart lamp, with a self-illumination floor so it stays readable under a dim lamp.
Shader "Landfall/Desk/SheetPaper"
{
    Properties
    {
        _PaperColor ("Paper", Color) = (0.925, 0.905, 0.85, 1)
        _FrameInk ("Frame ink", Color) = (0.16, 0.18, 0.22, 1)
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.08
        _PaperHalf ("Paper half size (m)", Vector) = (0.22, 0.17, 0, 0)
        _MapHalf ("Map half size (m)", Vector) = (0.204, 0.154, 0, 0)
        _Band ("Scale band width (m)", Float) = 0.0032
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _PaperColor;
            half4 _FrameInk;
            half _SelfIllum;
            float4 _PaperHalf;
            float4 _MapHalf;
            float _Band;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Paper"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "SheetCommon.hlsl"
            #include "Assets/Landfall/Shaders/Instruments/LfLamp.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 paper : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.paper = v.positionOS.xz;
                o.normalWS = TransformObjectToWorldNormal(float3(0, 1, 0));
                return o;
            }

            float BoxSdf(float2 p, float2 b)
            {
                float2 q = abs(p) - b;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.paper;
                float2 dx = ddx(p), dy = ddy(p);
                float fp = max(length(dx), length(dy));

                // Formation: soft cloudiness of the pulp, a few millimetres across.
                float cloud = SheetNoise(p * (1.0 / 0.011)) * 0.55 + SheetNoise(p * (1.0 / 0.004) + 3.1) * 0.45;
                // Fibres: noise stretched along two directions, ~2 mm long and 0.12 mm across.
                float2 r1 = float2(dot(p, float2(0.940, 0.342)), dot(p, float2(-0.342, 0.940)));
                float2 r2 = float2(dot(p, float2(0.259, -0.966)), dot(p, float2(0.966, 0.259)));
                float fib = SheetNoise(r1 * float2(1.0 / 0.0021, 1.0 / 0.00013))
                          + SheetNoise(r2 * float2(1.0 / 0.0017, 1.0 / 0.00012) + 7.7);
                float wf = SheetOctaveWeight(0.00013, fp);
                // Tooth: the fine grain of the surface.
                float tooth = SheetNoise(p * (1.0 / 0.00034) + 11.0);
                float wt = SheetOctaveWeight(0.00034, fp);

                half3 albedo = _PaperColor.rgb;
                albedo *= 1.0 + 0.040 * (cloud - 0.5) + 0.060 * wf * (fib - 1.0) + 0.090 * wt * (tooth - 0.5);

                // Slightly darker toward the edges (handling and age), and a faint line at the cut edge.
                float2 e2 = _PaperHalf.xy - abs(p);
                float edge = min(e2.x, e2.y);
                albedo *= lerp(0.935, 1.0, smoothstep(0.0, 0.03, edge));
                albedo *= lerp(0.90, 1.0, SheetEdge(edge - 0.0003, fp));

                // Printed frame: fine neat line at the map edge, heavier frame line outside the scale band.
                float sIn = BoxSdf(p, _MapHalf.xy);
                float sOut = BoxSdf(p, _MapHalf.xy + _Band);
                float fIn = length(float2(ddx(sIn), ddy(sIn)));
                float fOut = length(float2(ddx(sOut), ddy(sOut)));
                float cov = max(SheetStroke(abs(sIn), 0.00009, fIn), SheetStroke(abs(sOut), 0.00030, fOut));
                albedo *= lerp(1.0, _FrameInk.rgb, cov * 0.92);

                // Matte paper: ambient plus main light, with a floor so ink stays readable in the dark.
                float3 n = normalize(i.normalWS);
                Light light = GetMainLight();
                half3 lighting = SampleSH(n) + light.color * saturate(dot(n, light.direction));
                if (LfLampOn())
                {
                    float3 Lp;
                    float3 E = LfLampIrradiance(i.positionWS, Lp);
                    lighting += E * saturate(dot(n, Lp));
                }
                // Smooth floor (not max): a hard max leaves a visible crease where the lamp's pool falls below it.
                half3 lit = albedo * (lighting + _SelfIllum * _SelfIllum / (lighting + _SelfIllum));
                return half4(lit, 1);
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
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half Frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
