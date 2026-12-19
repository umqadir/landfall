// Catalog stars and planets as analytic Gaussian point sprites at infinity (Landfall.Sky.StarRenderer).
// Vertex: rotate (stars: equator of date -> world), refract with Core's formula, project with the camera rotation
// only onto the far plane, expand a quad in real pixels of the camera being drawn. Fragment: windowed Gaussian
// about the exact projected centre, cut by the sea horizon. Screen-blended (Blend OneMinusDstColor One).
Shader "Landfall/Sky/Stars"
{
    Properties
    {
        [HideInInspector] _PlanetMode ("Planet mode", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Geometry+110" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Stars"
            Blend OneMinusDstColor One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyCommon.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyPointSource.hlsl"

            float _PlanetMode;
            float4 _SkyPlanetDir[4];   // xyz true topocentric world direction, w semi-diameter (rad)
            float4 _SkyPlanetMag[4];   // x V magnitude, y 1 when present

            struct Attributes
            {
                float3 dir : POSITION;     // stars: equator-of-date unit vector
                float4 uv0 : TEXCOORD0;    // corner xy (+-1), V magnitude, twinkle phase
                float4 uv1 : TEXCOORD1;    // linear colour (luminance 1), planet index (-1 = star)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 offsetPx : TEXCOORD0;                  // this fragment's offset from the exact centre, px
                nointerpolation float4 shape : TEXCOORD1;     // rgb = colour x peak, a = 1 / (2 sigma^2)
                nointerpolation float4 halo : TEXCOORD3;      // rgb = colour x glow peak, a = 1 / (2 sigma_glow^2)
                float3 ray : TEXCOORD2;                       // unnormalised apparent view ray (exact under linear interpolation)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Scintillation amplitude: none above 25 deg apparent altitude, growing toward the horizon (0.3 at 0 deg).
            #define TWINKLE_TOP_DEG 25.0
            #define TWINKLE_AMP 0.3

            Varyings Collapsed(Varyings o)
            {
                o.positionCS = float4(2.0, 2.0, 2.0, 1.0);   // outside the clip volume on every API
                o.offsetPx = 0;
                o.shape = 0;
                o.halo = 0;
                o.ray = float3(0.0, 1.0, 0.0);
                return o;
            }

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                bool planet = _PlanetMode > 0.5;
                int pi = (int)max(v.uv1.w, 0.0);
                float3 dirTrue;
                float mag, sdRad = 0.0;
                if (planet)
                {
                    float4 pd = _SkyPlanetDir[pi];
                    if (_SkyPlanetMag[pi].y < 0.5) return Collapsed(o);
                    dirTrue = normalize(pd.xyz);
                    sdRad = pd.w;
                    mag = _SkyPlanetMag[pi].x;
                }
                else
                {
                    dirTrue = normalize(mul((float3x3)_SkyEquatorToWorld, v.dir));
                    mag = v.uv0.z;
                }
                mag += _SkyCam.y;

                // Cheap rejections before refraction: well below the horizon (refraction lifts at most about 1.2 deg
                // even in cold dense air; the horizon is within a few arcminutes of 0), or fainter than the limit
                // even without extinction.
                if (dirTrue.y < -0.0523 || mag > _SkyExposure.y) return Collapsed(o);

                // Occulted by the Moon: inside its true disc, tested in true (unrefracted) space.
                float moonLen = length(_SkyMoonDirTrue.xyz);
                if (_SkyMoonDirTrue.w > 0.0 && moonLen > 0.5
                    && dot(dirTrue, _SkyMoonDirTrue.xyz / moonLen) > cos(_SkyMoonDirTrue.w))
                    return Collapsed(o);

                // Refraction: exactly SkyApparentDir (mirrored by Landfall.Sky.SkyRefraction.ApparentDir), keeping
                // the apparent altitude for extinction and twinkle.
                float altTrue = SkyAltDeg(dirTrue);
                float altApp = SkyApparentAltDeg(altTrue);
                float3 dirApp = SkyLift(dirTrue, altApp - altTrue);

                float above = _SkyExposure.y - (mag + SkyExtinctionMag(altApp));
                float pLin = SkyPointSourcePeak(above);
                if (!planet)
                {
                    float a = TWINKLE_AMP * pow(saturate(1.0 - altApp / TWINKLE_TOP_DEG), 3.0);
                    // Frequencies are whole cycles per 3600 s, so the wrap of _SkyExposure.w is seamless.
                    float t = _SkyExposure.w, ph = v.uv0.w;
                    float n = 0.6 * sin(2.0 * SKY_PI * frac(1.7 * t + ph)) + 0.4 * sin(2.0 * SKY_PI * frac(4.3 * t + 3.7 * ph));
                    pLin *= 1.0 + a * n;
                }
                if (pLin <= 1e-3) return Collapsed(o);

                float4 clip = mul(UNITY_MATRIX_VP, float4(dirApp, 0.0));   // rotation only: no translation, no disparity
                if (clip.w <= 0.0) return Collapsed(o);

                float sigma0 = _SkyCam.w * SKY_FWHM_TO_SIGMA;
                float peak, sigma, haloPeak, haloSigma;
                SkyPointSourceShape(pLin, sigma0, peak, sigma, haloPeak, haloSigma);
                if (planet)
                {
                    // True disc diameter in pixels of this camera (centre-of-view scale; the scope's field is 7 deg).
                    float pxPerRad = 0.5 * _ScreenParams.x * abs(UNITY_MATRIX_P._m00);
                    float sigmaDisc = 2.0 * sdRad * pxPerRad * SKY_FWHM_TO_SIGMA;
                    if (sigmaDisc > sigma)
                    {
                        peak *= (sigma * sigma) / (sigmaDisc * sigmaDisc);
                        sigma = sigmaDisc;
                    }
                }

                if (haloPeak < 1.0 / 1024.0) haloPeak = 0.0;
                float2 offsetPx = v.uv0.xy * (SKY_PS_WINDOW * (haloPeak > 0.0 ? max(sigma, haloSigma) : sigma));
                float2 offsetClip = offsetPx * (2.0 / _ScreenParams.xy) * clip.w;
                o.positionCS = float4(clip.xy + offsetClip, UNITY_RAW_FAR_CLIP_VALUE * clip.w, clip.w);
                o.offsetPx = offsetPx;
                float3 colour = lerp(float3(1.0, 1.0, 1.0), v.uv1.rgb, SkyPointSourceChroma(above));
                // The saturated core keeps its hue: no channel above 1. The glow carries the colour at full strength.
                float3 core = colour * peak;
                o.shape = float4(core / max(max(core.r, max(core.g, core.b)), 1.0), 0.5 / (sigma * sigma));
                o.halo = float4(colour * haloPeak, 0.5 / (haloSigma * haloSigma));

                // View ray of this corner: A^-1 (clip.xy + offset, w) with A the x, y, w rows of VP restricted to
                // directions; = dirApp + A^-1 (offset, 0). Linear in screen space, so interpolation is exact.
                float3 r0 = UNITY_MATRIX_VP[0].xyz, r1 = UNITY_MATRIX_VP[1].xyz, r2 = UNITY_MATRIX_VP[3].xyz;
                float3 c0 = cross(r1, r2), c1 = cross(r2, r0);
                float det = dot(r0, c0);
                o.ray = dirApp + (c0 * offsetClip.x + c1 * offsetClip.y) / det;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float g = SkyPointSourceProfile(i.offsetPx, i.shape.a);
                float glow = i.halo.a > 0.0 ? SkyPointSourceProfile(i.offsetPx, i.halo.a) : 0.0;
                float cut = SkyAboveHorizon(normalize(i.ray));
                float3 c = 1.0 - (1.0 - i.shape.rgb * g) * (1.0 - i.halo.rgb * glow);   // core and glow add as light
                return half4(c * cut, 1.0);
            }
            ENDHLSL
        }
    }
}
