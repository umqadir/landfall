// Engraved polylines on the globe (coastlines): one screen-space quad per segment, built in the vertex shader from
// earth-frame endpoints through the true orientation and the zoom lens, so the line keeps a constant pixel width at
// any distance and any zoom. Each quad is shaded as a capsule (distance to the segment, round ends), anti-aliased
// analytically, and BlendOp Max unions them: a polyline of many sub-pixel segments stays one even hairline with no
// beads at the joints. Lines fade toward the limb, where the projection crowds them, and the far wall is drawn much
// dimmer and finer than the near wall, as if seen through the glass.
Shader "Landfall/Desk/GlobeLines"
{
    Properties
    {
        _Color ("Engraving", Color) = (0.95, 0.96, 0.92, 1)
        _Width ("Width (px)", Float) = 1.1
        _Strength ("Strength", Range(0, 1)) = 0.85
        _BackDim ("Far wall brightness", Range(0, 1)) = 0.16
        _BackWidth ("Far wall width (fraction)", Range(0.5, 1)) = 0.8
        _LimbFade ("Brightness at the limb", Range(0, 1)) = 0.3
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.10
        _Lift ("Height above the glass (m)", Float) = 0.0001
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GlobeLines"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            BlendOp Max
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "GlobeCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Width;
                half _Strength;
                half _BackDim;
                half _BackWidth;
                half _LimbFade;
                half _SelfIllum;
                float _Lift;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;   // this end, earth frame unit vector
                float4 other : TEXCOORD0;       // xyz other end (earth frame), w side (+1 / -1)
                float2 endSign : TEXCOORD1;     // x +1 at the segment's first end, -1 at its second
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                noperspective float3 seg : TEXCOORD0;     // x pixels across the centre line, y along from the first end, z length
                float2 bright : TEXCOORD1;                 // x brightness, y line width (px)
                float3 light : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                bool inA, inB;
                float3 sA = GlobeMapToSurface(GlobeEarthToMap(v.positionOS.xyz), inA);
                float3 sB = GlobeMapToSurface(GlobeEarthToMap(v.other.xyz), inB);
                float R = _GlobeLens.z + _Lift;
                float3 pA = sA * R, pB = sB * R;
                float4 cA = TransformObjectToHClip(pA);
                float4 cB = TransformObjectToHClip(pB);
                float2 half2Screen = _ScaledScreenParams.xy * 0.5;
                float2 nA = cA.xy / cA.w * half2Screen;
                float2 nB = cB.xy / cB.w * half2Screen;
                float2 d = nB - nA;
                float len = length(d);
                float2 dir = len > 1e-6 ? d / len : float2(1, 0);
                float2 perp = float2(-dir.y, dir.x);

                float3 camOS = TransformWorldToObject(GetCameraPositionWS());
                float facing = dot(sA, normalize(camOS - pA));
                float near = smoothstep(-0.03, 0.05, facing);
                float width = _Width * lerp(_BackWidth, 1.0, near);
                float halfW = width * 0.5 + 1.0;
                float side = v.other.w * v.endSign.x;
                float2 offPx = perp * side * halfW - dir * halfW;     // out to the side, and back past this end as a cap
                cA.xy += offPx / half2Screen * cA.w;
                o.positionCS = (inA && inB && cA.w > 0 && cB.w > 0) ? cA : float4(2, 2, 2, 1);
                o.seg = float3(v.other.w * halfW, v.endSign.x > 0 ? -halfW : len + halfW, len);

                float limb = lerp(_LimbFade, 1.0, smoothstep(0.0, 0.35, abs(facing)));
                o.bright = float2(lerp(_BackDim, 1.0, near) * limb * _Strength, width);
                float3 L = GlobeMainLightDirOS();
                o.light = GlobeAmbient() * 0.9 + _MainLightColor.rgb * (0.3 + 0.45 * saturate(dot(sA, L) * 0.5 + 0.5)) + _SelfIllum;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float along = max(max(-i.seg.y, i.seg.y - i.seg.z), 0.0);
                float cov = GlobeLine(length(float2(i.seg.x, along)), i.bright.y);
                return half4(_Color.rgb * i.light * i.bright.x * cov, cov);
            }
            ENDHLSL
        }
    }
}
