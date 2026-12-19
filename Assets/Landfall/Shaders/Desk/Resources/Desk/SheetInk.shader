// Printed ink on the sheet (graticule, border ticks, scale bar, coastlines) from expanded-line geometry built on
// the CPU. The vertex shader pushes each vertex out from the centre line by the stroke's half width plus a
// pixel-size margin; the fragment shader computes coverage analytically from the interpolated cross-line distance
// (and along-line distance for square ends), so strokes are crisp and anti-aliased at any distance. Ink multiplies
// the paper below it, so it takes the paper's lighting.
Shader "Landfall/Desk/SheetInk"
{
    Properties
    {
        _MapHalf ("Map half size (m)", Vector) = (0.204, 0.154, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "Ink"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "SheetCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MapHalf;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 frame : TEXCOORD0;   // miter normal xy, side ±1, half width
                float4 style : TEXCOORD1;   // alpha, clip to map, end side (−1/0/+1), length
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 stroke : TEXCOORD0;    // cross distance, half width, along distance, length
                float4 style : TEXCOORD1;   // alpha, clip, paper x, paper y
                float3 color : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Size of a pixel at this vertex, and how foreshortened the paper is seen.
                float3 centreWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 toCam = GetCameraPositionWS() - centreWS;
                float dist = length(toCam);
                float pix = 2.0 * dist / (abs(UNITY_MATRIX_P[1][1]) * _ScreenParams.y);
                float3 upWS = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
                float grazing = max(abs(dot(toCam / dist, upWS)), 0.15);
                float pad = 1.5 * pix / grazing;

                float h = v.frame.w;
                float expand = h + pad;
                float2 n = v.frame.xy;
                float2 t = float2(n.y, -n.x);
                float endSide = v.style.z;
                float along = 0.0;
                float3 pos = v.positionOS.xyz;
                pos.xz += n * (v.frame.z * expand);
                if (endSide != 0.0)
                {
                    float2 tu = normalize(t);
                    pos.xz += tu * (pad * endSide);
                    along = endSide > 0.0 ? v.style.w + pad : -pad;
                }

                o.positionCS = TransformObjectToHClip(pos);
                o.stroke = float4(v.frame.z * expand, h, along, endSide != 0.0 ? v.style.w : -1.0);
                o.style = float4(v.style.x, v.style.y, pos.x, pos.z);
                o.color = v.color.rgb;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float c = i.stroke.x;
                float fpN = length(float2(ddx(c), ddy(c)));
                float cov = SheetStroke(abs(c), i.stroke.y, fpN);
                if (i.stroke.w >= 0.0)
                {
                    float a = i.stroke.z;
                    float fpA = length(float2(ddx(a), ddy(a)));
                    cov *= SheetEdge(min(a, i.stroke.w - a), fpA);
                }
                if (i.style.y > 0.5)
                {
                    float2 e = _MapHalf.xy - abs(i.style.zw);
                    float fpx = length(float2(ddx(i.style.z), ddy(i.style.z)));
                    float fpy = length(float2(ddx(i.style.w), ddy(i.style.w)));
                    cov *= SheetEdge(e.x, fpx) * SheetEdge(e.y, fpy);
                }
                cov *= i.style.x;
                return half4(lerp(float3(1, 1, 1), i.color, cov), 1);
            }
            ENDHLSL
        }
    }
}
