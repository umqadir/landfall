// The glass sphere of the globe. Drawn twice from the same mesh: the far wall first (Cull Front, _Side -1) with
// its engraving dimmed and the glass body's tint over it, then the near wall (Cull Back, _Side 1) with the
// engraving, night side, circles of equal altitude, Fresnel reflection and the light's glint. The sphere surface is
// ray-traced per fragment (the mesh only covers it), so the silhouette is exact and anti-aliased analytically, and
// every line is anti-aliased from screen-space derivatives of the true earth direction behind the zoom lens.
Shader "Landfall/Desk/GlobeGlass"
{
    Properties
    {
        _Side ("Side (1 near wall, -1 far wall)", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
        _OceanTint ("Glass body tint", Color) = (0.05, 0.19, 0.24, 1)
        _Absorb ("Glass body absorption per metre", Float) = 1.6
        _Engrave ("Engraving", Color) = (0.93, 0.95, 0.92, 1)
        _GridAlpha ("Graticule strength", Range(0, 1)) = 0.30
        _LandColor ("Land frost", Color) = (0.80, 0.83, 0.82, 1)
        _LandAlpha ("Land frost strength", Range(0, 1)) = 0.22
        _Night ("Night tint", Color) = (0.01, 0.02, 0.06, 1)
        _NightAlpha ("Night strength", Range(0, 1)) = 0.55
        _Day ("Day side scatter", Color) = (1.0, 0.86, 0.62, 1)
        _DayAlpha ("Day side strength", Range(0, 1)) = 0.09
        _Terminator ("Terminator line", Color) = (1.0, 0.78, 0.45, 1)
        _BackDim ("Far wall brightness", Range(0, 1)) = 0.22
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.10
        _LineWidth ("Line width (px)", Float) = 1.15
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Name "GlobeGlass"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "GlobeCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Side;
                float _Cull;
                half4 _OceanTint;
                float _Absorb;
                half4 _Engrave;
                half _GridAlpha;
                half4 _LandColor;
                half _LandAlpha;
                half4 _Night;
                half _NightAlpha;
                half4 _Day;
                half _DayAlpha;
                half4 _Terminator;
                half _BackDim;
                half _SelfIllum;
                float _LineWidth;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 posOS : TEXCOORD0;
                float3 camOS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.posOS = v.positionOS.xyz;
                o.camOS = TransformWorldToObject(GetCameraPositionWS());
                return o;
            }

            void Over(inout float4 acc, float3 rgb, float a)
            {
                acc.rgb = rgb * a + acc.rgb * (1.0 - a);
                acc.a = a + acc.a * (1.0 - a);
            }

            // Distance in pixels to the nearest multiple of step of an angle whose gradient length (rad/px) is g.
            float StepDistPx(float x, float step, float g) { return abs(x - round(x / step) * step) / max(g, 1e-12); }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                bool nearWall = _Side > 0;
                float R = _GlobeLens.z;
                float3 o = i.camOS;
                float3 v = normalize(i.posOS - o);
                float b = dot(o, v);
                float q = sqrt(max(dot(o, o) - b * b, 0.0));          // miss distance of the eye ray from the centre
                float cover = saturate((R - q) / max(fwidth(q), 1e-7) + 0.5);
                float sd = sqrt(max(R * R - q * q, 0.0));
                float3 p = o + v * (nearWall ? (-b - sd) : (-b + sd));
                float3 n = p / R;                                      // outward normal = horizon-frame direction

                float3 m = GlobeSurfaceToMap(n);
                float3 mx = ddx(m), my = ddy(m);
                float3 e = GlobeMapToEarth(m);
                float3 ex = GlobeMapToEarth(mx), ey = GlobeMapToEarth(my);

                // Graticule. Gradients of latitude and longitude come from the smooth earth direction, so nothing jumps
                // at the date line or between lines.
                float w = _LineWidth;
                float cosLat = length(e.xy);
                float lat = atan2(e.z, cosLat);
                float lon = atan2(e.y, e.x);
                float gLat = length(float2(ex.z, ey.z)) / max(cosLat, 1e-6);
                float gLon = length(float2(e.x * ex.y - e.y * ex.x, e.x * ey.y - e.y * ey.x)) / max(cosLat * cosLat, 1e-12);

                float S = _GlobeGrid.x;
                float merFade = saturate((S / max(gLon, 1e-12) - 4.0) / 6.0);     // meridians thin out toward the poles
                float major = max(GlobeLine(StepDistPx(lat, S, gLat), w), GlobeLine(StepDistPx(lon, S, gLon), w) * merFade);
                float S2 = _GlobeGrid.y;
                float merFade2 = saturate((S2 / max(gLon, 1e-12) - 4.0) / 6.0);
                float minor = max(GlobeLine(StepDistPx(lat, S2, gLat), w), GlobeLine(StepDistPx(lon, S2, gLon), w) * merFade2) * _GlobeGrid.z;
                float axes = max(GlobeLine(abs(lat) / max(gLat, 1e-12), w * 1.4), GlobeLine(abs(lon) / max(gLon, 1e-12), w * 1.4) * merFade);
                // Tropics and polar circles (obliquity 23.436 deg, 2026), dashed.
                float tLat = 0.40904;                                   // 23.436 deg
                float dTrop = min(abs(abs(lat) - tLat), abs(abs(lat) - (GLOBE_PI * 0.5 - tLat))) / max(gLat, 1e-12);
                float P = _GlobeGrid.w;
                float f = frac(lon / P);
                float dashPx = (abs(f - 0.25) - 0.25) * P / max(gLon, 1e-12);
                float trop = GlobeLine(dTrop, w) * saturate(0.5 - dashPx);
                float aGrid = _GridAlpha * max(max(major, minor * 0.6), max(axes * 1.45, trop * 0.75));

                // Night side and terminator from the Sun's GP.
                float night = 0.0, term = 0.0;
                if (_GlobeSun.w > 0.5)
                {
                    float sa = clamp(dot(m, _GlobeSun.xyz), -1.0, 1.0);
                    float alt = asin(sa);
                    float gAlt = length(float2(dot(mx, _GlobeSun.xyz), dot(my, _GlobeSun.xyz))) / max(sqrt(1.0 - sa * sa), 1e-6);
                    night = smoothstep(0.0, -0.21, alt);                // to 12 deg below the horizon
                    term = GlobeLine(abs(alt) / max(gAlt, 1e-12), w);
                }

                float land = 0.0;
                if (_GlobeLand.x > 0.5)
                {
                    // Signed distance to the coast in degrees (land positive), cube direction (e.x, e.z, e.y). The frost
                    // edge is anti-aliased from its own screen-space gradient; the crisp coast comes from the polylines.
                    float sdf = SAMPLE_TEXTURECUBE(_GlobeLandMask, sampler_GlobeLandMask, e.xzy).r;
                    float gSdf = max(length(float2(ddx(sdf), ddy(sdf))), 1e-6);
                    land = saturate(0.5 + sdf / gSdf);
                }

                float3 L = GlobeMainLightDirOS();
                float3 amb = GlobeAmbient();
                float3 lightCol = _MainLightColor.rgb;
                float wrap = saturate(dot(n, L) * 0.5 + 0.5);
                float3 lit = amb * 0.9 + lightCol * (0.3 + 0.45 * wrap) + _SelfIllum;
                float dim = nearWall ? 1.0 : _BackDim;

                float4 acc = 0;
                Over(acc, _LandColor.rgb * lit * lerp(1.0, 0.35, night), land * _LandAlpha * (nearWall ? 1.0 : 0.35));
                Over(acc, _Night.rgb, night * _NightAlpha * (nearWall ? 1.0 : 0.6));
                // Sunlit side: a faint warm scatter in the glass, so day and night read against any background.
                if (_GlobeSun.w > 0.5) Over(acc, _Day.rgb * (lit * 0.6 + 0.25), (1.0 - night) * _DayAlpha * (nearWall ? 1.0 : 0.5));
                Over(acc, _Engrave.rgb * lit * lerp(1.0, 0.6, night) * dim, aGrid);
                Over(acc, _Terminator.rgb * (lit * 0.5 + 0.55) * dim, term * 0.85);

                // Circles of equal altitude: |angle(m, c) - r| in pixels, with the angle's gradient taken analytically.
                int count = (int)_GlobeCircleInfo.x;
                for (int k = 0; k < GLOBE_MAX_CIRCLES; k++)
                {
                    bool ghost = k == GLOBE_MAX_CIRCLES - 1;
                    if (!ghost && k >= count) continue;
                    if (ghost && _GlobeCircleInfo.y < 0.5) continue;
                    float4 C = _GlobeCircles[k];
                    float4 col = _GlobeCircleColors[k];
                    float sn = length(cross(m, C.xyz));
                    float ang = atan2(sn, dot(m, C.xyz));
                    float g = length(float2(dot(mx, C.xyz), dot(my, C.xyz))) / max(sn, 1e-7);
                    float dPx = abs(ang - C.w) / max(g, 1e-12);
                    float a;
                    if (ghost)
                    {
                        float breath = 0.78 + 0.22 * sin(_GlobeLens.w * 2.2);
                        a = (GlobeLine(dPx, w * 1.2) * 0.75 + 0.30 * exp(-dPx * dPx * 0.035)) * breath * _GlobeCircleInfo.z;
                    }
                    else
                    {
                        a = (GlobeLine(dPx, w * 1.45) + 0.20 * exp(-dPx * dPx * 0.08)) * col.a;
                    }
                    a = saturate(a) * (nearWall ? 1.0 : 0.55);
                    Over(acc, col.rgb * (lit * 0.45 + 0.65), a);
                }

                if (nearWall)
                {
                    float3 V = -v;
                    float F = GlobeFresnel(dot(n, V), 0.04);
                    float3 env = GlobeEnvironment(reflect(v, n), 0.03);
                    acc.rgb = acc.rgb * (1.0 - F) + env * F;
                    acc.a = 1.0 - (1.0 - acc.a) * (1.0 - F);
                    // A small, crisp glint of the light (a sharp reflection of the sun on polished glass).
                    float nh = saturate(dot(n, normalize(L + V)));
                    float glint = exp2((nh - 1.0) * 60000.0) * 1.6 + exp2((nh - 1.0) * 1500.0) * 0.10;
                    acc.rgb += lightCol * glint;
                }
                else
                {
                    // The glass body between the walls: tint by path length, over the far wall.
                    float aBody = 1.0 - exp(-_Absorb * 2.0 * sd);
                    Over(acc, _OceanTint.rgb * (amb + lightCol * 0.35 + _SelfIllum), aBody);
                }
                return half4(acc * cover);
            }
            ENDHLSL
        }
    }
}
