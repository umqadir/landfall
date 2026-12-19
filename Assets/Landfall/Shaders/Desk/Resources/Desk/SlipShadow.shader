// Soft contact shadow under a sight slip: darkens what lies just beneath the paper's outline (the table, or an
// older slip), wider under the lifted corner. uv0 = position in the slip's millimetres; the quad is a little larger
// than the slip. _Slip = (width, depth, curl reach x, curl reach y) in mm.
Shader "Landfall/Desk/SlipShadow"
{
    Properties
    {
        _Slip ("Slip size and curl reach (mm)", Vector) = (151, 70, 26, 14)
        _Strength ("Strength", Range(0, 1)) = 0.45
        _Radius ("Edge softness (mm)", Float) = 1.3
        _CurlRadius ("Softness under the curl (mm)", Float) = 4.0
        _Offset ("Offset away from the light (mm)", Vector) = (0.5, 0.4, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-20" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "SlipShadow"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Slip;
                half _Strength;
                float _Radius;
                float _CurlRadius;
                float4 _Offset;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 mm : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.mm = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.mm - _Offset.xy;
                // Signed distance to the slip rectangle (negative inside).
                float2 c = 0.5 * _Slip.xy;
                float2 q = abs(p - c) - c;
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                float curl = saturate(1.0 - p.x / _Slip.z - p.y / _Slip.w);
                float r = lerp(_Radius, _CurlRadius, curl);
                // Densest just inside the edge (seen only where the edge lifts), falling off outside.
                float a = exp(-max(d + 0.4, 0.0) / r) * saturate(1.0 + d / (2.0 * r) + 0.5);
                return half4(0.06, 0.04, 0.03, a * _Strength);
            }
            ENDHLSL
        }
    }
}
