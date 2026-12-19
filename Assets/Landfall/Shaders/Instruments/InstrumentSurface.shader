// Landfall instruments: the one surface shader behind every shared instrument material (InstrumentMaterials).
// Forward, single pass (plus DepthOnly for URP depth prepasses), SRP Batcher compatible, single-pass instanced
// stereo. No textures, no shadows, no probes, no depth/opaque texture reads. See InstrumentSurfaceLighting.hlsl.
Shader "Landfall/Instruments/Surface"
{
    Properties
    {
        _BaseColor("Base colour", Color) = (0.8, 0.8, 0.8, 1)
        _Metallic("Metallic", Range(0, 1)) = 0
        _Roughness("Roughness (perceptual)", Range(0.02, 1)) = 0.5
        _Specular("Dielectric F0", Range(0, 0.1)) = 0.04
        _CoatStrength("Clear coat", Range(0, 1)) = 0
        _CoatRoughness("Clear coat roughness", Range(0.02, 1)) = 0.06
        [KeywordEnum(None, Wood, Teak, Metal, Enamel, Fibre, Weave, Rope)] _Pattern("Pattern", Float) = 0
        _PatternColor("Pattern colour", Color) = (0.5, 0.5, 0.5, 1)
        _PatternScale("Pattern scale (per metre)", Float) = 100
        _PatternStrength("Pattern strength", Range(0, 2)) = 1
        _PatternAxis("Pattern axis (object space)", Vector) = (1, 0, 0, 0)
        _Anisotropy("Anisotropy (metal pattern)", Range(-0.95, 0.95)) = 0
        _Sheen("Sheen", Range(0, 1)) = 0
        _EmissionColor("Emission (times lamp glow)", Color) = (0, 0, 0, 1)
        _Opacity("Opacity (glass)", Range(0, 1)) = 1
        [Toggle(_SURFACE_GLASS)] _Glass("Glass (premultiplied transparent)", Float) = 0
        [HideInInspector] _SrcBlend("Src blend", Float) = 1
        [HideInInspector] _DstBlend("Dst blend", Float) = 0
        [HideInInspector] _ZWrite("ZWrite", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex InstrumentVertex
            #pragma fragment InstrumentFragment
            #pragma shader_feature_local _PATTERN_NONE _PATTERN_WOOD _PATTERN_TEAK _PATTERN_METAL _PATTERN_ENAMEL _PATTERN_FIBRE _PATTERN_WEAVE _PATTERN_ROPE
            #pragma shader_feature_local_fragment _ _SURFACE_GLASS
            #pragma multi_compile_instancing
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "InstrumentSurfacePass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment
            #pragma multi_compile_instancing
            #include "InstrumentSurfaceInput.hlsl"

            struct DepthAttributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthVaryings DepthVertex(DepthAttributes input)
            {
                DepthVaryings o = (DepthVaryings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half DepthFragment(DepthVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
