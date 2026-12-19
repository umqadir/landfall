// The navigator's plot on the sheet, evaluated analytically per pixel: circles of equal altitude, azimuth lines,
// intercepts and lines of position as curves in the well-conditioned form of SheetCurve (nearest point Q to the
// sheet centre, unit normal M, signed curvature K, arc range), and the DR, fix and GP symbols. Distances are
// computed as a line with a curvature correction, |K w·w − 2 w·M| / (1 + sqrt(1 − 2K w·M + K² w·w)), which is
// exact for any radius and has no switch between circle and line. Pencil and ink multiply the paper below.
Shader "Landfall/Desk/SheetPlot"
{
    Properties
    {
        _MapHalf ("Map half size (m)", Vector) = (0.204, 0.154, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+1" }

        Pass
        {
            Name "Plot"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SheetCommon.hlsl"

            #define MAX_CURVES 32
            #define MAX_MARKS 16

            CBUFFER_START(UnityPerMaterial)
                float4 _MapHalf;
            CBUFFER_END

            // Per curve: A = (Qx, Qy, Mx, My); B = (K, S0, S1, circumference) with S0 < -1e29 for a whole circle;
            // C = (ink transmission rgb, alpha); D = (half width m, grain amount, unused, unused).
            float4 _CurveA[MAX_CURVES];
            float4 _CurveB[MAX_CURVES];
            float4 _CurveC[MAX_CURVES];
            float4 _CurveD[MAX_CURVES];
            float _CurveCount;
            // Per mark: A = (x, y, kind, alpha), B = (ink rgb, radius m). Kinds: 0 dot, 1 DR, 2 fix, 3 hover.
            float4 _MarkA[MAX_MARKS];
            float4 _MarkB[MAX_MARKS];
            float _MarkCount;

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 paper : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.paper = v.positionOS.xz;
                return o;
            }

            float Footprint(float2 dir, float2 dx, float2 dy)
            {
                return length(float2(dot(dir, dx), dot(dir, dy)));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.paper;
                float2 dx = ddx(p), dy = ddy(p);
                float fp = max(length(dx), length(dy));
                float2 e = _MapHalf.xy - abs(p);
                float inMap = SheetEdge(e.x, length(float2(dx.x, dy.x))) * SheetEdge(e.y, length(float2(dx.y, dy.y)));
                float grain = SheetGrain(p, fp);

                float3 T = float3(1, 1, 1);
                int curves = (int)_CurveCount;
                for (int c = 0; c < curves; c++)
                {
                    float4 A = _CurveA[c], B = _CurveB[c], C = _CurveC[c], D = _CurveD[c];
                    float2 m = A.zw;
                    float k = B.x;
                    float2 w = p - A.xy;
                    float wm = dot(w, m);
                    float wt = dot(w, float2(-m.y, m.x));
                    float w2 = dot(w, w);
                    float dist = abs(k * w2 - 2.0 * wm) / (sqrt(max(0.0, 1.0 - 2.0 * k * wm + k * k * w2)) + 1.0);
                    float2 g = m - k * w;
                    g *= rsqrt(max(dot(g, g), 1e-20));
                    float cov = SheetStroke(dist, D.x, Footprint(g, dx, dy));
                    if (B.y > -1e29)
                    {
                        float s = abs(k) * sqrt(w2) < 1e-4 ? wt : atan2(k * wt, 1.0 - k * wm) / k;
                        if (s < B.y) s += B.w;
                        cov *= SheetEdge(min(s - B.y, B.z - s), Footprint(float2(-g.y, g.x), dx, dy));
                    }
                    cov *= C.w * lerp(1.0, grain, D.y);
                    T *= lerp(float3(1, 1, 1), C.rgb, cov);
                }
                T = lerp(float3(1, 1, 1), T, inMap);

                int marks = (int)_MarkCount;
                for (int k2 = 0; k2 < marks; k2++)
                {
                    float4 A = _MarkA[k2], B = _MarkB[k2];
                    float2 d = p - A.xy;
                    float r = length(d);
                    float2 n = d / max(r, 1e-9);
                    float fpR = max(Footprint(n, dx, dy), 1e-7);
                    float radius = B.w;
                    float cov;
                    if (A.z < 0.5)            // dot
                        cov = SheetEdge(radius - r, fpR);
                    else if (A.z < 1.5)       // DR: dot under a semicircle
                        cov = max(SheetEdge(0.00045 - r, fpR),
                                  SheetStroke(abs(r - radius), 0.00011, fpR) * SheetEdge(d.y + 0.00005, length(float2(dx.y, dy.y))));
                    else if (A.z < 2.5)       // fix: dot in a circle
                        cov = max(SheetEdge(0.00045 - r, fpR), SheetStroke(abs(r - radius), 0.00012, fpR));
                    else                      // hover: soft shade under the hand
                        cov = 1.0 - smoothstep(0.0, radius, r);
                    if (A.z < 2.5) cov *= inMap * lerp(1.0, grain, 0.25);
                    T *= lerp(float3(1, 1, 1), B.rgb, cov * A.w);
                }
                return half4(T, 1);
            }
            ENDHLSL
        }
    }
}
