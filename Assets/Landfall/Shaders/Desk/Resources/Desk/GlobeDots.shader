// GP dots: one camera-facing quad per dot, placed from its earth-frame direction through the true orientation and
// the zoom lens, drawn analytically (stars as soft luminous points, planets as small crisp discs, the Sun as a ring
// with a centre point, the Moon as a crescent). Size is physical (millimetres on the glass) but never below about
// two pixels, so nothing sparkles. Dots on the far wall are dimmed as if seen through the glass.
Shader "Landfall/Desk/GlobeDots"
{
    Properties
    {
        _StarColor ("Star", Color) = (1.0, 0.94, 0.82, 1)
        _PlanetColor ("Planet", Color) = (1.0, 0.86, 0.62, 1)
        _SunColor ("Sun", Color) = (1.0, 0.74, 0.30, 1)
        _MoonColor ("Moon", Color) = (0.82, 0.88, 1.0, 1)
        _HighlightColor ("Highlight reticle", Color) = (0.92, 0.96, 1.0, 1)
        _BackDim ("Far wall brightness", Range(0, 1)) = 0.32
        _MinPx ("Minimum radius (px)", Float) = 1.3
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GlobeDots"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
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
                half4 _StarColor;
                half4 _PlanetColor;
                half4 _SunColor;
                half4 _MoonColor;
                half4 _HighlightColor;
                half _BackDim;
                float _MinPx;
            CBUFFER_END

            float4 _GlobeDotState;   // x highlighted dot index (-1 none), y hovered dot index, z hover amount (0..1)

            struct Attributes
            {
                float4 positionOS : POSITION;   // earth frame unit vector of the GP
                float4 corner : TEXCOORD0;      // xy corner (+-1), z kind (0 star, 1 planet, 2 Sun, 3 Moon), w dot index
                float2 style : TEXCOORD1;       // x radius (m), y brightness
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;          // in units of the dot's radius
                float4 info : TEXCOORD1;        // x kind, y brightness, z highlight (0/1), w radius in pixels
                UNITY_VERTEX_OUTPUT_STEREO
            };

            static const float Extent = 3.2;    // quad half-size in dot radii (room for the glow and the highlight ring)

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                bool inside;
                float3 s = GlobeMapToSurface(GlobeEarthToMap(v.positionOS.xyz), inside);
                float3 P = s * (_GlobeLens.z + 0.0004);
                float3 camOS = TransformWorldToObject(GetCameraPositionWS());
                float3 toCam = camOS - P;
                float dist = length(toCam);
                float facing = dot(s, toCam / dist);

                // Pixel size at this distance; the dot never shrinks below _MinPx pixels in radius.
                float pxM = dist * 2.0 / (abs(UNITY_MATRIX_P[1][1]) * _ScaledScreenParams.y);
                float radius = max(v.style.x, _MinPx * pxM);
                float3 right = normalize(mul((float3x3)unity_WorldToObject, UNITY_MATRIX_V[0].xyz));
                float3 up = normalize(mul((float3x3)unity_WorldToObject, UNITY_MATRIX_V[1].xyz));
                // Room for the glow and, at any size, the highlight reticle (which keeps a minimum size in pixels).
                float rpx = radius / pxM;
                float extent = max(Extent, (max(1.75 * rpx, 4.0) + max(1.1 * rpx, 4.0) + 1.5) / rpx);
                float3 pos = P + (right * v.corner.x + up * v.corner.y) * radius * extent;
                o.positionCS = inside ? TransformObjectToHClip(pos) : float4(2, 2, 2, 1);
                o.uv = v.corner.xy * extent;

                float idx = v.corner.w;
                float hl = abs(idx - _GlobeDotState.x) < 0.5 ? 1.0 : 0.0;
                float hv = abs(idx - _GlobeDotState.y) < 0.5 ? _GlobeDotState.z : 0.0;
                // Fainter dots shrink less than they dim when small, so the sky on the glass stays calm.
                float bright = v.style.y * (1.0 + 0.6 * max(hl, hv));
                bright *= lerp(_BackDim, 1.0, smoothstep(-0.04, 0.06, facing));
                o.info = float4(v.corner.z, bright, max(hl, hv * 0.6), radius / pxM);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float r = length(i.uv);
                float aa = max(fwidth(r), 1e-4);                     // one pixel, in dot radii
                int kind = (int)round(i.info.x);
                float3 col;
                float a;
                if (kind == 2)          // Sun: ring and centre point
                {
                    float ring = saturate(0.5 - (abs(r - 0.82) - 0.13) / aa);
                    float core = saturate(0.5 - (r - 0.26) / aa);
                    a = max(ring, core);
                    col = _SunColor.rgb;
                }
                else if (kind == 3)     // Moon: crescent
                {
                    float disc = saturate(0.5 - (r - 0.95) / aa);
                    float bite = saturate(0.5 - (length(i.uv - float2(0.42, 0.18)) - 0.86) / aa);
                    a = disc * (1.0 - bite);
                    col = _MoonColor.rgb;
                }
                else if (kind == 1)     // planet: crisp small disc with a faint glow
                {
                    a = saturate(0.5 - (r - 0.8) / aa) + 0.25 * exp(-r * r * 1.2);
                    col = _PlanetColor.rgb;
                }
                else                    // star: luminous point
                {
                    a = saturate(0.5 - (r - 0.55) / aa) * 0.85 + 0.45 * exp(-r * r * 1.6);
                    col = _StarColor.rgb;
                }
                a = saturate(a) * saturate(i.info.y);
                float3 rgb = col * a * max(i.info.y, 1.0);

                // Highlight: four short ticks around the dot (a reticle; a ring would read as the Sun's glyph).
                if (i.info.z > 0.001)
                {
                    float2 q = abs(i.uv) * i.info.w;                  // pixels from the dot's centre
                    float along = max(q.x, q.y), across = min(q.x, q.y);
                    float inner = max(1.75 * i.info.w, 4.0), outer = inner + max(1.1 * i.info.w, 4.0);
                    float tick = saturate(1.05 - across) * saturate(0.5 + along - inner) * saturate(0.5 + outer - along);
                    tick *= i.info.z;
                    rgb += _HighlightColor.rgb * tick;
                    a = max(a, tick);
                }
                return half4(rgb, a);
            }
            ENDHLSL
        }
    }
}
