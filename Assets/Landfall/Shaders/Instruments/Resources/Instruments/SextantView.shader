// Landfall sextant: a texture seen at optical infinity. Each fragment samples _MainTex by the direction from the
// eye (per eye in stereo) to the fragment, expressed in a view frame (_ViewRotation, world -> view, +Z forward):
//   uv = 0.5 + _Scale * view.xy / view.z
// so both eyes see the same image direction (zero disparity) whatever surface carries it. Used for the eyepiece
// portal (head-locked, circular mask and eyecup rim) and for the magnifier lens (_Radius large, no rim).
// Premultiplied alpha; the lens writes depth so labels behind it stay hidden. Loaded with Resources.Load by SextantDevice.
Shader "Landfall/Instruments/SextantView"
{
    Properties
    {
        _MainTex("Image", 2D) = "black" {}
        _Scale("UV per unit tangent", Float) = 1.58
        _Radius("Mask radius (uv)", Float) = 0.5
        _Rim("Rim width (uv)", Float) = 0.04
        _Brightness("Brightness", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest("ZTest", Float) = 8
        [Enum(Off, 0, On, 1)] _ZWrite("ZWrite", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "IgnoreProjector" = "True" }

        Pass
        {
            Name "SextantView"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite [_ZWrite]
            ZTest [_ZTest]
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4x4 _ViewRotation;

            CBUFFER_START(UnityPerMaterial)
                float _Scale;
                float _Radius;
                float _Rim;
                float _Brightness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 dir = normalize(input.positionWS - GetCameraPositionWS());
                float3 v = mul((float3x3)_ViewRotation, dir);
                if (v.z <= 1e-4) discard;
                float2 uv = 0.5 + _Scale * v.xy / v.z;
                float r = length(uv - 0.5);
                float aa = max(fwidth(r), 1e-5);
                float inside = 1.0 - smoothstep(_Radius - aa, _Radius + aa, r);
                float outer = 1.0 - smoothstep(_Radius + _Rim - aa, _Radius + _Rim + aa, r);
                if (outer <= 0.0) discard;
                half3 image = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb * _Brightness;
                // Eyecup rim: black, fading out over its outer half so the edge is soft against the periphery.
                float rimFade = _Rim > 0.0 ? saturate((_Radius + _Rim - r) / (0.5 * _Rim)) : 1.0;
                float alpha = max(inside, outer * rimFade);
                return half4(image * inside, alpha);
            }
            ENDHLSL
        }
    }
}
