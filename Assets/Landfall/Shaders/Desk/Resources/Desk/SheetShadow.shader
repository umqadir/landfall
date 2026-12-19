// Soft contact shadow of the sheet on the table: multiplies the table colour down just outside the paper edge.
// Drawn on a quad slightly larger than the paper, under it; the paper hides the inner part by depth.
Shader "Landfall/Desk/SheetShadow"
{
    Properties
    {
        _PaperHalf ("Paper half size (m)", Vector) = (0.22, 0.17, 0, 0)
        _Strength ("Strength", Range(0, 1)) = 0.45
        _Reach ("Reach (m)", Float) = 0.006
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }

        Pass
        {
            Name "Shadow"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _PaperHalf;
                float _Strength;
                float _Reach;
            CBUFFER_END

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

            half4 Frag(Varyings i) : SV_Target
            {
                // Rounded-box distance outside the paper; a tight dark core and a soft skirt.
                float2 q = abs(i.paper) - (_PaperHalf.xy - 0.001);
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0);
                float x = saturate(d / _Reach);
                float s = _Strength * (0.65 * exp(-6.0 * x) + 0.35 * (1.0 - x) * (1.0 - x));
                s *= step(0.0, 1.0 - x);
                return half4((1.0 - s).xxx, 1);
            }
            ENDHLSL
        }
    }
}
