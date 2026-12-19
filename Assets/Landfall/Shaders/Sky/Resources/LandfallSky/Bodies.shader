// Sun and Moon discs (LANDFALL_MOON selects the Moon). One quad per body around its apparent centre, at the far plane.
// Every pixel's apparent direction is mapped back to its true direction (SkyTrueDir) and tested against the true
// disc, so each limb point is refracted on its own and the low Sun flattens with no special code. The limb and the
// Moon's terminator are anti-aliased analytically over one pixel of whatever camera draws them (eye or scope).
Shader "Landfall/Sky/Bodies"
{
    Properties
    {
        _MoonLuminance ("Moon luminance scale (cd/m2), set by BodyRenderer", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent-400" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Name "Bodies"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend OneMinusDstColor One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ LANDFALL_MOON

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyCommon.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyBodies.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _MoonLuminance;   // full-Moon luminance x phase law / Lommel-Seeliger disc integral; see BodyRenderer
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;   // quad corner (+-1, +-1, 0)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 offset : TEXCOORD0;      // point on the tangent plane at the apparent centre, minus the centre
                UNITY_VERTEX_OUTPUT_STEREO
            };

            #if defined(LANDFALL_MOON)
                #define BODY_APP _SkyMoonDirApp
                #define BODY_TRUE _SkyMoonDirTrue
            #else
                #define BODY_APP _SkySunDirApp
                #define BODY_TRUE _SkySunDirTrue
            #endif

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 c = normalize(BODY_APP.xyz);
                float3 e = cross(float3(0.0, 1.0, 0.0), c);
                e = dot(e, e) > 1e-10 ? normalize(e) : float3(1.0, 0.0, 0.0);
                float3 n = cross(c, e);

                // Angular size of one pixel at the centre of this camera's view (the largest anywhere on screen).
                float pixel = 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                // The apparent disc lies within one true semi-diameter of the apparent centre (refraction only
                // compresses it); 2% and three pixels of margin cover the anti-aliasing ramp.
                float halfAngle = min(BODY_APP.w * 1.02 + 3.0 * pixel, 1.0);
                float3 offset = (v.positionOS.x * e + v.positionOS.y * n) * tan(halfAngle);

                // Rotation only (w = 0 drops the camera translation); depth at the far plane for either Z direction.
                float4 cs = mul(UNITY_MATRIX_VP, float4(c + offset, 0.0));
                cs.z = UNITY_RAW_FAR_CLIP_VALUE * cs.w;
                o.positionCS = cs;
                o.offset = offset;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                // Apparent view direction of this pixel: the interpolated tangent-plane offset is exact (the quad
                // is planar) and small, so it keeps its precision; the centre is added back here.
                float3 d = normalize(normalize(BODY_APP.xyz) + i.offset);
                float h = SkyAltDeg(d);
                float3 t = SkyLift(d, SkyTrueAltDeg(h) - h);     // = SkyTrueDir(d), reusing h

                // Angular distance from the true centre, from the chord (no acos): theta = 2 asin(chord / 2).
                float3 c = BODY_TRUE.xyz;
                float sd = BODY_TRUE.w;
                float3 delta = t - c;
                float chord = length(delta);
                float theta = chord + chord * chord * chord * (1.0 / 24.0);
                float s = theta - sd;                              // signed, radians, positive outside the limb
                float limb = saturate(0.5 - s / max(length(float2(ddx(s), ddy(s))), 1e-12));
                float cover = limb * SkyAboveHorizon(d);

                float rho = min(theta / sd, 1.0);                  // fraction of the disc radius
                float mu = sqrt(max(1.0 - rho * rho, 0.0));        // cosine of the emission angle on the body's surface

            #if defined(LANDFALL_MOON)
                // Surface normal of the Moon's sphere at this pixel, in world space: the in-plane part is the offset
                // from the centre perpendicular to the line of sight, scaled to the disc; the rest faces the observer.
                float3 q = delta - c * dot(delta, c);
                float qLen = length(q);
                float3 qDir = qLen > 0.0 ? q / qLen : float3(0.0, 0.0, 0.0);
                float3 normal = qDir * rho - c * mu;
                float mu0 = dot(normal, _SkyMoonLight.xyz);        // cosine of the incidence angle
                float w0 = length(float2(ddx(mu0), ddy(mu0)));
                // x2: at full Moon mu0 = mu and the shading is 1/2 everywhere, so _MoonLuminance is the disc luminance.
                float3 luminance = (2.0 * _MoonLuminance * SkyLommelSeeligerFiltered(mu0, mu, w0)).xxx;
            #else
                float3 luminance = SkySunLuminance(mu);
            #endif

                luminance *= SkyExtinction(h);
                float3 col = SkyTone(luminance * (_SkyExposure.x * _SkyCam.x)) * cover;
                col = cover > 0.0 ? SkyDither(col, i.positionCS.xy) : 0.0;
                return float4(max(col, 0.0), 0.0);
            }
            ENDHLSL
        }
    }
}
