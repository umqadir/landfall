// Sextant scope image (Landfall.Sky.ScopeOptics).
// Pass 0 "Composite": full-screen triangle into the scope texture. Adds the direct and reflected images as light:
//   both are display-referred SkyTone outputs, and SkyTone(a + b) = 1 - (1 - SkyTone(a)) (1 - SkyTone(b)),
//   so out = 1 - (1 - direct)(1 - reflected) in linear colour (the sRGB targets decode on load and encode on store).
//   Then a circular field stop: black outside the circle inscribed in the square, edge anti-aliased.
//   Texel-for-texel (same size, Load at SV_Position), so no flip or filtering is involved.
// Pass 1 "View": the scope texture on a head-locked quad, cut to a disc (debug key scope.view=on).
Shader "Hidden/Landfall/Sky/ScopeComposite"
{
    Properties
    {
        _ScopeDirect ("Direct", 2D) = "black" {}
        _ScopeReflected ("Reflected", 2D) = "black" {}
        _ScopeTex ("Scope", 2D) = "black" {}
        // Declared so the value survives a shader reload in the editor (undeclared material values are dropped, which
        // zeroed the stop and blacked out the scope); the default is ScopeOptics' 1024 px stop with a 1.5 px edge.
        [HideInInspector] _ScopeStop ("Field stop", Vector) = (512, 512, 0.6666667, 0)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" }

        Pass
        {
            Name "Composite"
            // Not a tag URP draws: this pass runs only through ScopeOptics' command buffer.
            Tags { "LightMode" = "LandfallScopeComposite" }
            ZTest Always ZWrite Off Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_ScopeDirect);
            TEXTURE2D(_ScopeReflected);
            float4 _ScopeStop;   // x = centre (px), y = radius (px), z = 1 / edge width (px)

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 p = float2((input.vertexID << 1) & 2, input.vertexID & 2);
                o.positionCS = float4(p * 2.0 - 1.0, 0.5, 1.0);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                int2 texel = int2(input.positionCS.xy);
                float3 a = LOAD_TEXTURE2D(_ScopeDirect, texel).rgb;
                float3 b = LOAD_TEXTURE2D(_ScopeReflected, texel).rgb;
                float3 c = 1.0 - (1.0 - a) * (1.0 - b);
                float r = length(input.positionCS.xy - _ScopeStop.xx);
                float stop = saturate((_ScopeStop.y - r) * _ScopeStop.z);
                return half4(c * stop, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "View"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZTest Always ZWrite Off Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_ScopeTex);
            SAMPLER(sampler_ScopeTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = input.uv;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float r = length(input.uv * 2.0 - 1.0);
                float alpha = saturate((1.0 - r) / max(fwidth(r), 1e-5));
                float3 c = SAMPLE_TEXTURE2D(_ScopeTex, sampler_ScopeTex, input.uv).rgb;
                return half4(c, alpha);
            }
            ENDHLSL
        }
    }
}
