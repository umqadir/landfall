// The sky background: atmosphere above the sea horizon, the sea below it, and the eye's glare around the Sun and
// Moon. One full-screen triangle at the far plane (queue 2500, after opaques, so the boat hides it by early-z).
// Per pixel (sky): 2 sky-view LUT samples (Sun, Moon; the Moon only while it is up), the night-sky gradient, glare,
// tone and dither. Sea pixels add the analytic water ray, up to 12 resolved waves near the eye, the reflected sky
// (2 taps x 2 samples), the horizon sky for aerial perspective (2 samples) and the Sun/Moon glitter.
Shader "Hidden/Landfall/Sky/Background"
{
    Properties
    {
        [HideInInspector] [NoScaleOffset] _BgSunLut ("Sky view LUT, Sun", 2D) = "black" {}
        [HideInInspector] [NoScaleOffset] _BgMoonLut ("Sky view LUT, Moon", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+500" }
        Pass
        {
            Name "Background"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyCommon.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkyAtmosphere.hlsl"
            #include "Assets/Landfall/Shaders/Sky/SkySea.hlsl"

            TEXTURE2D(_BgSunLut);
            TEXTURE2D(_BgMoonLut);

            float4 _BgLutScale;   // x, y = Sun, Moon sky-view LUT to cd/m2 (0 when that light is absent)
            float4 _BgSunE;       // rgb = Sun's illuminance at the eye on a surface facing it (lux, after extinction and the sea horizon)
            float4 _BgMoonE;      // rgb = the same for the Moon
            float4 _BgNight;      // x = natural night-sky luminance at the zenith (cd/m2), yzw = -0.4 log2(10) k per channel
            float4 _BgWater;      // rgb = water-leaving luminance (cd/m2), w = unresolved slope variance per axis (Cox-Munk minus resolved waves)
            float4 _BgAir;        // rgb = extinction coefficient of the air at sea level (1/m), w = sea sphere radius (m)
            float4 _BgSea;        // x = sin(geometric dip), y = h (2R + h)/(R + h) (m), z = distance to the horizon (m)
            float4 _BgGlare;      // x = 1 + (A/62.5)^4, y = pigmentation p, z = scope veil (1/sr) for a light in the field

            #define WHITE_KNEE 0.6
            #define WHITE_SHOULDER 0.85
            #define GLARE_DISPLAY_MAX 0.6                                   // glare display input cap: SkyTone(0.6) = 0.45 of white
            #define NIGHT_TINT float3(0.5896, 1.0024, 2.1816)               // linear sRGB, Rec. 709 luminance 1
            #define NIGHT_SHIFT 0.65
            // Sea horizon contrast on screen: Core's horizon contrast C (a visibility index, 0.5 at the end of nautical
            // twilight) seen through the eye's contrast threshold: none at C <= 0.3, so in a moonless night the line
            // vanishes; SEA_HORIZON_CMAX (the sea just below the line that much darker than the sky just above it)
            // at C >= 0.9, from nautical twilight up. It sets the far sea over SEA_HORIZON_BAND (rad) below the line;
            // nearer water is the physical sea. Rendering choices.
            #define SEA_HORIZON_CMAX 0.7
            #define SEA_HORIZON_BAND 0.00873

            struct Attributes
            {
                float4 positionOS : POSITION;   // clip-space xy of the full-screen triangle
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 ray : TEXCOORD0;          // world direction (unnormalised), linear in screen space
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = float4(v.positionOS.xy, UNITY_RAW_FAR_CLIP_VALUE, 1.0);
                // Unproject onto the near plane: points on a plane are affine in screen position, so the ray
                // interpolates exactly across the triangle.
                float4 w = mul(UNITY_MATRIX_I_VP, float4(v.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1.0));
                o.ray = w.xyz / w.w - GetCameraPositionWS();
                return o;
            }

            // Sky luminance (cd/m2) along a unit direction at or above the horizon.
            float3 SkyLuminance(float3 dir)
            {
                float3 L = SAMPLE_TEXTURE2D_LOD(_BgSunLut, sampler_LinearClamp, SkyViewUv(dir, _SkySunDirTrue.xyz), 0).rgb * _BgLutScale.x;
                UNITY_BRANCH if (_BgLutScale.y > 0.0)
                    L += SAMPLE_TEXTURE2D_LOD(_BgMoonLut, sampler_LinearClamp, SkyViewUv(dir, _SkyMoonDirTrue.xyz), 0).rgb * _BgLutScale.y;
                // Natural night sky: Krisciunas and Schaefer (1991), PASP 103, 1033, eqs. 2-3,
                // B(Z) = B_zen 10^(-0.4 k (X - 1)) X, X = (1 - 0.96 sin^2 Z)^(-1/2) (airglow brightening toward the horizon).
                float y = saturate(dir.y);
                float X = rsqrt(0.04 + 0.96 * y * y);
                L += _BgNight.x * X * exp2(_BgNight.yzw * (X - 1.0));
                return L;
            }

            // Disability glare of the eye around a light (CIE 146:2002 general glare equation, Vos 2003, as quoted by
            // Bara and Bao-Varela 2023, eq. 2): L = E [10/th^3 + (5/th^2 + 0.1 p/th)(1 + (A/62.5)^4) + 0.0025 p],
            // th in degrees, valid 0.1..100 deg. A function of the angle from the light only (chord of the two unit
            // directions), so it is round about the light in angle wherever the light sits in the view; a rectilinear
            // image stretches it radially toward its edges as it does everything else, and the headset's lens undoes
            // that. Returns the display input (luminance x exposure), compressed (see GLARE_DISPLAY_MAX).
            float3 EyeGlare(float3 dir, float3 lightDir, float3 E, float exposure)
            {
                float th = max(length(dir - lightDir) * 57.29578, 0.1);
                float psi = 10.0 / (th * th * th) + (5.0 / (th * th) + 0.1 * _BgGlare.y / th) * _BgGlare.x + 0.0025 * _BgGlare.y;
                psi *= saturate((110.0 - th) / 20.0);
                // Next to the limb the eye's veil is hundreds of times fainter than the disc, but both exceed the
                // display's white. Compressing the veil (linear where faint, at most GLARE_DISPLAY_MAX of white)
                // keeps that order on screen: a soft glow that never swallows the crisp, true-size disc drawn on top.
                float3 x = E * psi * exposure;
                return GLARE_DISPLAY_MAX * (1.0 - exp(-x * (1.0 / GLARE_DISPLAY_MAX)));
            }

            // In a scope camera a light inside the field also veils the whole field. Luminance, cd/m2; added after the
            // highlight shoulder (see Frag), so an unshaded Sun whites out the field.
            float3 ScopeVeil(float3 dir, float3 lightDir, float3 E)
            {
                float field = 1.414 / abs(UNITY_MATRIX_P._m11);   // half-diagonal of the field, rad (small fields)
                return E * (_BgGlare.z * saturate(2.0 - length(dir - lightDir) / field));
            }

            // Dark-adapted colour: below the photopic range the eye's colour fades and the scene reads cool. The
            // luminance is kept and the colour moves toward NIGHT_TINT with the scotopic share, 1 at and below
            // 0.005 cd/m2 down to 0 at 5 cd/m2 (the CIE 191:2010 mesopic range), on a log scale, by NIGHT_SHIFT.
            // The tint is the film and painting convention for night that Jensen et al. (2001, "A Physically-Based
            // Night Sky Model", SIGGRAPH; and the companion report "Night Rendering", UUCS-00-016) adopt for
            // scotopic tone mapping; its value and NIGHT_SHIFT are rendering choices. Brighter light keeps more of
            // its own colour, so a moonlit sky is deep blue away from the Moon, paler in the glow and the haze at the
            // horizon, and twilight keeps its warm band.
            float3 NightColour(float3 L)
            {
                float Y = dot(L, float3(0.2126, 0.7152, 0.0722));
                float scotopic = 1.0 - smoothstep(-2.30103, 0.69897, log10(max(Y, 1e-9)));
                return lerp(L, Y * NIGHT_TINT, scotopic * NIGHT_SHIFT);
            }

            float4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d = normalize(i.ray);
                float cov = SkyAboveHorizon(d);

                // Water: per-eye ray against a sphere whose geometric horizon is the Almanac dip. Core's dip is
                // 0.0293 deg sqrt(h) = 5.114e-4 sqrt(h) rad, and a sphere of radius R seen from height h has
                // dip ~ sqrt(2h/R), so R = 2 / (5.114e-4)^2 = 7.647e6 m. Stable form of the near root:
                // t = (2Rh + h^2) / ((R + h)(s + sqrt(s^2 - sin^2 dip))), s = sin(depression).
                float s = -d.y;
                float sd = _BgSea.x;
                float disc = (s - sd) * (s + sd);
                float t = disc > 0.0 ? _BgSea.y / (s + sqrt(disc)) : _BgSea.z;   // beyond the horizon: no nearer water
                t = min(t, _BgSea.z);
                float3 eye = GetCameraPositionWS();
                float2 p = eye.xz + t * d.xz;
                float2 dpdx = ddx(p), dpdy = ddy(p);

                float3 L = 0.0;
                UNITY_BRANCH if (cov > 0.0) L = cov * SkyLuminance(d);
                UNITY_BRANCH if (cov < 1.0)
                {
                    float R = _BgAir.w;
                    float h = _SkyHorizon.w;
                    float3 n = normalize(float3(t * d.x, R + h + t * d.y, t * d.z));   // sphere normal at the water point
                    float3 V = -d;
                    float sigma2 = _BgWater.w;
                    float2 slope = SeaWaveSlope(p, _SkyExposure.w, dpdx, dpdy, dot(V, n), sigma2);
                    n = normalize(float3(n.x - slope.x, n.y, n.z - slope.y));
                    float cosV = saturate(dot(V, n));
                    float3 r = reflect(d, n);
                    // The unresolved slopes spread the reflection over a lobe about 2 sigma wide in altitude, which
                    // matters where the sky changes fast (the bands of twilight just above the horizon): two taps at
                    // +- sigma stand in for it. A ray reflected below the horizon meets the next wave, not the sky: it
                    // takes the horizon row. (Folding it back up with abs() drew bright contours around such patches.)
                    float sigma = sqrt(sigma2);
                    float3 rLo = float3(r.x, max(r.y - sigma, 0.0), r.z), rHi = float3(r.x, max(r.y + sigma, 0.0), r.z);
                    float3 sky = 0.5 * (SkyLuminance(rLo) + SkyLuminance(rHi));
                    float3 sea = SeaMeanFresnel(cosV, sigma) * sky + _BgWater.rgb;
                    float3 glitter = _BgSunE.rgb * SeaGlitter(_SkySunDirApp.xyz, V, n, sigma2);
                    UNITY_BRANCH if (_BgMoonE.g > 0.0) glitter += _BgMoonE.rgb * SeaGlitter(_SkyMoonDirApp.xyz, V, n, sigma2);
                    // Aerial perspective toward the horizon sky (Koschmieder): the air's own extinction. Then Core's
                    // horizon contrast sets the far sea against the sky at the line (SEA_HORIZON_*). The glitter path is
                    // not part of that veil: under a low Sun or Moon it runs bright to the horizon.
                    float3 tr = exp(-_BgAir.rgb * t);
                    float2 hz = d.xz * rsqrt(max(dot(d.xz, d.xz), 1e-12));
                    float3 horizon = SkyLuminance(float3(hz.x, 0.0, hz.y));
                    float contrast = SEA_HORIZON_CMAX * smoothstep(0.3, 0.9, _SkyExposure.z);
                    float nearLine = exp(-max(s - sd, 0.0) * (1.0 / SEA_HORIZON_BAND));
                    float3 water = lerp(lerp(horizon, sea, tr), horizon * (1.0 - contrast), nearLine) + glitter * tr;
                    L += (1.0 - cov) * water;
                }
                float exposure = _SkyExposure.x * _SkyCam.x;
                float3 veil = 0.0;
                UNITY_BRANCH if (_SkyCam.z > 0.5)
                {
                    veil = ScopeVeil(d, _SkySunDirApp.xyz, _BgSunE.rgb);
                    UNITY_BRANCH if (_BgMoonE.g > 0.0) veil += ScopeVeil(d, _SkyMoonDirApp.xyz, _BgMoonE.rgb);
                }
                // Glare is the eye's own light, added after the dark-adapted colour so the glow keeps the light's colour.
                float3 glare = EyeGlare(d, _SkySunDirApp.xyz, _BgSunE.rgb, exposure);
                UNITY_BRANCH if (_BgMoonE.g > 0.0) glare += EyeGlare(d, _SkyMoonDirApp.xyz, _BgMoonE.rgb, exposure);

                float3 c = SkyTone(NightColour(L) * exposure + glare);
                // Highlight shoulder: the background stops short of white (WHITE_SHOULDER at most) so the Sun's and
                // the Moon's discs, screen-added on top, stay the one white thing in a saturated aureole and glare.
                // Unchanged below the knee, so night, twilight and the tests' linear range are untouched.
                float3 over = max(c - WHITE_KNEE, 0.0);
                c -= over * over * ((1.0 - WHITE_SHOULDER) / ((1.0 - WHITE_KNEE) * (1.0 - WHITE_KNEE)));
                // The scope veil is light over the whole field, not sky: screen-added after the shoulder (SkyTone(a + b)
                // = 1 - (1 - SkyTone(a))(1 - SkyTone(b))). Inside the shoulder it was held to 0.85 of white, so an
                // unshaded Sun left the horizon showing through and the first shade changed nothing.
                c = 1.0 - (1.0 - c) * exp(-veil * exposure);
                return float4(SkyDither(c, i.positionCS.xy), 1.0);
            }
            ENDHLSL
        }
    }
}
