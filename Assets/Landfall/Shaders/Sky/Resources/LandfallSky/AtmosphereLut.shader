// stereo-check: skip off-screen LUT bakes into 2D render textures (CommandBuffer.DrawProcedural); never drawn to eye buffers
// Look-up tables of the atmosphere model (Hillaire 2020, "A Scalable and Production Ready Sky and Atmosphere Rendering
// Technique", EGSR; texture parameterisations of the transmittance table from Bruneton 2017, "Precomputed Atmospheric
// Scattering: a New Implementation"). Spherical Earth, three channels at 611, 549 and 464 nm (the dominant wavelengths of the
// sRGB primaries) treated as linear sRGB R, G, B. Distances in km. Coefficients are set from Landfall.Sky.Atmosphere (BackgroundRenderer.cs), where their sources are cited.
//   pass 0  transmittance: vertical-and-slant optical depth to the top of the atmosphere (r, mu), 256 x 64, baked once
//   pass 1  multiple scattering: Hillaire's isotropic all-orders term Psi_ms (r, mu_s), 32 x 32, baked once
//   pass 2  sky view: luminance of the upper hemisphere for one light per unit illuminance x _AtmLight.z, 192 x 128,
//           rebaked when that light's altitude moves (see SkyAtmosphere.hlsl for the addressing)
//   pass 3  irradiance summary of both sky-view tables, 4 x 1, read back by C# for the lighting of solid objects
Shader "Hidden/Landfall/Sky/AtmosphereLut"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
    #include "Assets/Landfall/Shaders/Sky/SkyAtmosphere.hlsl"

    float4 _AtmRayleigh;     // rgb scattering at sea level (1/km), w = scale height (km)
    float4 _AtmMieExt;       // rgb aerosol extinction at sea level (1/km), w = scale height (km)
    float4 _AtmMieScat;      // rgb aerosol scattering at sea level (1/km), w = asymmetry g
    float4 _AtmOzone;        // rgb ozone absorption at the layer peak (1/km); tent 10..40 km peaking at 25 km
    float4 _AtmRadii;        // x = ground radius, y = top radius, z = viewer radius (km), w = sea albedo
    float4 _AtmLight;        // x = sin(light altitude), y = cos(light altitude), z = output scale, w = light angular radius (rad)
    float4 _AtmSummary;      // x, y = 1 / output scale of the Sun and Moon tables, z, w = 1 if that table holds a light
    float4 _TargetSize;      // xy = render target size in pixels

    TEXTURE2D(_TransmittanceLut);
    TEXTURE2D(_MultiScatLut);
    TEXTURE2D(_SunViewLut);
    TEXTURE2D(_MoonViewLut);
    SAMPLER(sampler_LinearClamp);

    #define RG _AtmRadii.x
    #define RT _AtmRadii.y
    #define TRANSMITTANCE_W 256.0
    #define TRANSMITTANCE_H 64.0
    #define MULTISCAT_N 32.0

    struct Varyings { float4 positionCS : SV_POSITION; };

    Varyings Vert(uint id : SV_VertexID)
    {
        Varyings o;
        o.positionCS = GetFullScreenTriangleVertexPosition(id);
        return o;
    }

    // Pixel centre in [0, 1] with texel centres at the ends (Bruneton's GetUnitRangeFromTextureCoord).
    float2 PixelUnit(float4 positionCS) { return (positionCS.xy - 0.5) / (_TargetSize.xy - 1.0); }
    float UnitToUv(float x, float n) { return (0.5 + x * (n - 1.0)) / n; }

    float DistanceToTop(float r, float mu)
    {
        float disc = r * r * (mu * mu - 1.0) + RT * RT;
        return max(0.0, -r * mu + sqrt(max(disc, 0.0)));
    }

    float DistanceToGround(float r, float mu)
    {
        float disc = r * r * (mu * mu - 1.0) + RG * RG;
        return max(0.0, -r * mu - sqrt(max(disc, 0.0)));
    }

    bool HitsGround(float r, float mu) { return mu < 0.0 && r * r * (mu * mu - 1.0) + RG * RG >= 0.0; }

    // x = Rayleigh, y = aerosol, z = ozone number density relative to sea level (ozone: to the layer peak).
    float3 Densities(float r)
    {
        float h = max(r - RG, 0.0);
        return float3(exp(-h / _AtmRayleigh.w), exp(-h / _AtmMieExt.w), max(0.0, 1.0 - abs(h - 25.0) / 15.0));
    }

    float3 Extinction(float3 d) { return _AtmRayleigh.rgb * d.x + _AtmMieExt.rgb * d.y + _AtmOzone.rgb * d.z; }

    // Bruneton 2017, GetTransmittanceTextureUvFromRMu.
    float2 TransmittanceUv(float r, float mu)
    {
        float H = sqrt(RT * RT - RG * RG);
        float rho = sqrt(max(r * r - RG * RG, 0.0));
        float d = DistanceToTop(r, mu);
        float dMin = RT - r, dMax = rho + H;
        float xMu = (d - dMin) / (dMax - dMin);
        return float2(UnitToUv(saturate(xMu), TRANSMITTANCE_W), UnitToUv(rho / H, TRANSMITTANCE_H));
    }

    float3 Transmittance(float r, float mu)
    {
        return exp(-SAMPLE_TEXTURE2D_LOD(_TransmittanceLut, sampler_LinearClamp, TransmittanceUv(r, mu), 0).rgb);
    }

    // Transmittance toward the light, faded over the light's disc as it sets behind the Earth (Bruneton 2017).
    float3 TransmittanceToLight(float r, float muL)
    {
        float sinH = RG / r;
        float cosH = -sqrt(max(1.0 - sinH * sinH, 0.0));
        return Transmittance(r, muL) * smoothstep(-sinH * _AtmLight.w, sinH * _AtmLight.w, muL - cosH);
    }

    float3 MultiScattering(float r, float muL)
    {
        float2 uv = float2(UnitToUv(saturate(muL * 0.5 + 0.5), MULTISCAT_N), UnitToUv(saturate((r - RG) / (RT - RG)), MULTISCAT_N));
        return SAMPLE_TEXTURE2D_LOD(_MultiScatLut, sampler_LinearClamp, uv, 0).rgb;
    }

    // Integral of S exp(-sigma s) over a step of length dt, divided by S; safe when sigma dt is tiny.
    float3 StepIntegral(float3 sigma, float dt, float3 tStep)
    {
        float3 x = sigma * dt;
        return x < 1e-3 ? dt * (1.0 - 0.5 * x) : (1.0 - tStep) / sigma;
    }

    // ---------------------------------------------------------------- pass 0
    float4 FragTransmittance(Varyings i) : SV_Target
    {
        float2 x = PixelUnit(i.positionCS);
        float H = sqrt(RT * RT - RG * RG);
        float rho = H * x.y;
        float r = sqrt(rho * rho + RG * RG);
        float dMin = RT - r, dMax = rho + H;
        float d = dMin + x.x * (dMax - dMin);
        float mu = d == 0.0 ? 1.0 : clamp((H * H - rho * rho - d * d) / (2.0 * r * d), -1.0, 1.0);
        // Optical depth along the ray to the top boundary: midpoint rule, steps crowded at the start (lowest point
        // for upward rays), 256 steps.
        float dTop = DistanceToTop(r, mu);
        float3 od = 0.0;
        const int N = 256;
        for (int k = 0; k < N; k++)
        {
            float a = (float)k / N, b = (float)(k + 1) / N;
            float t0 = dTop * a * a, t1 = dTop * b * b, t = 0.5 * (t0 + t1);
            float rr = sqrt(r * r + t * t + 2.0 * r * mu * t);
            od += Extinction(Densities(rr)) * (t1 - t0);
        }
        return float4(od, 1.0);
    }

    // ---------------------------------------------------------------- pass 1
    // Hillaire 2020 sec. 5.5: second-order luminance L2 and transfer f_ms for an isotropic phase, from 64 directions;
    // Psi_ms = L2 / (1 - f_ms). Ground (sea) is Lambertian with albedo _AtmRadii.w.
    float4 FragMultiScattering(Varyings i) : SV_Target
    {
        float2 x = PixelUnit(i.positionCS);
        float muL = x.x * 2.0 - 1.0;
        float r = RG + max(x.y, 1e-4) * (RT - RG);
        float3 lightDir = float3(sqrt(saturate(1.0 - muL * muL)), muL, 0.0);
        float3 origin = float3(0.0, r, 0.0);
        const float isotropic = 1.0 / (4.0 * PI);
        float3 l2 = 0.0, fms = 0.0;
        const int SQ = 8, STEPS = 20;
        for (int a = 0; a < SQ; a++)
        for (int b = 0; b < SQ; b++)
        {
            float cosT = 1.0 - 2.0 * (a + 0.5) / SQ;
            float sinT = sqrt(saturate(1.0 - cosT * cosT));
            float phi = 2.0 * PI * (b + 0.5) / SQ;
            float3 dir = float3(sinT * cos(phi), cosT, sinT * sin(phi));
            bool ground = HitsGround(r, cosT);
            float tMax = ground ? DistanceToGround(r, cosT) : DistanceToTop(r, cosT);
            float dt = tMax / STEPS;
            float3 T = 1.0, lum = 0.0, f = 0.0;
            for (int k = 0; k < STEPS; k++)
            {
                float3 p = origin + dir * ((k + 0.5) * dt);
                float rr = length(p);
                float3 dens = Densities(rr);
                float3 sigmaS = _AtmRayleigh.rgb * dens.x + _AtmMieScat.rgb * dens.y;
                float3 sigmaT = Extinction(dens);
                float3 tStep = exp(-sigmaT * dt);
                float3 w = T * StepIntegral(sigmaT, dt, tStep);
                lum += w * sigmaS * isotropic * TransmittanceToLight(rr, dot(p, lightDir) / rr);
                f += w * sigmaS;
                T *= tStep;
            }
            if (ground)
            {
                float3 p = origin + dir * tMax;
                float muG = dot(normalize(p), lightDir);
                lum += T * TransmittanceToLight(RG, muG) * saturate(muG) * _AtmRadii.w / PI;
            }
            l2 += lum;
            fms += f * isotropic;
        }
        l2 /= SQ * SQ;
        fms *= 4.0 * PI / (SQ * SQ);
        return float4(l2 / max(1.0 - fms, 1e-3), 1.0);
    }

    // ---------------------------------------------------------------- pass 2
    float4 FragSkyView(Varyings i) : SV_Target
    {
        float2 x = saturate(PixelUnit(i.positionCS));
        float sinAlt = x.y * x.y;
        float cosAlt = sqrt(saturate(1.0 - sinAlt * sinAlt));
        float cosAz = 1.0 - 2.0 * x.x * x.x, sinAz = 2.0 * x.x * sqrt(saturate(1.0 - x.x * x.x));
        float3 view = float3(cosAlt * cosAz, sinAlt, cosAlt * sinAz);
        float3 lightDir = float3(_AtmLight.y, _AtmLight.x, 0.0);
        float r0 = _AtmRadii.z;
        float3 origin = float3(0.0, r0, 0.0);
        float tMax = DistanceToTop(r0, sinAlt);

        float nu = dot(view, lightDir);
        float g = _AtmMieScat.w;
        float phaseR = 3.0 / (16.0 * PI) * (1.0 + nu * nu);
        // Cornette and Shanks (1992) phase function, as Hillaire 2020 and Bruneton 2017 use for aerosols.
        float phaseM = 3.0 / (8.0 * PI) * (1.0 - g * g) * (1.0 + nu * nu) / ((2.0 + g * g) * pow(max(1.0 + g * g - 2.0 * g * nu, 1e-6), 1.5));

        float3 T = 1.0, lum = 0.0;
        const int N = 64;
        for (int k = 0; k < N; k++)
        {
            float a = (float)k / N, b = (float)(k + 1) / N;
            float t0 = tMax * a * a, t1 = tMax * b * b, t = 0.5 * (t0 + t1), dt = t1 - t0;
            float3 p = origin + view * t;
            float rr = length(p);
            float muL = dot(p, lightDir) / rr;
            float3 dens = Densities(rr);
            float3 sR = _AtmRayleigh.rgb * dens.x, sM = _AtmMieScat.rgb * dens.y;
            float3 sigmaT = Extinction(dens);
            float3 S = (sR * phaseR + sM * phaseM) * TransmittanceToLight(rr, muL) + (sR + sM) * MultiScattering(rr, muL);
            float3 tStep = exp(-sigmaT * dt);
            lum += T * S * StepIntegral(sigmaT, dt, tStep);
            T *= tStep;
        }
        return float4(lum * _AtmLight.z, 1.0);
    }

    // ---------------------------------------------------------------- pass 3
    // Texel 0: Sun sky light on a horizontal surface facing up (lux); 1: its mean on vertical surfaces over all facing
    // azimuths (lux); 2, 3: the same for the Moon. Midpoint rule over 16 altitudes x 32 azimuths (half circle, mirrored).
    float4 FragSummary(Varyings i) : SV_Target
    {
        int texel = (int)i.positionCS.x;
        bool moon = texel >= 2;
        bool vertical = (texel & 1) == 1;
        float present = moon ? _AtmSummary.w : _AtmSummary.z;
        if (present == 0.0) return 0.0;
        float inv = moon ? _AtmSummary.y : _AtmSummary.x;
        const int NA = 16, NZ = 32;
        float dAlt = 0.5 * PI / NA, dAz = PI / NZ;
        float3 e = 0.0;
        for (int a = 0; a < NA; a++)
        {
            float alt = (a + 0.5) * dAlt;
            float sa = sin(alt), ca = cos(alt);
            float weight = (vertical ? ca / PI : sa) * ca * dAlt * dAz * 2.0;
            for (int z = 0; z < NZ; z++)
            {
                float hz = 0.5 * (z + 0.5) * dAz;   // half the azimuth from the light
                float2 uv = SkyViewUnitToUv(float2(sin(hz), sqrt(sa)));
                float3 L = moon ? SAMPLE_TEXTURE2D_LOD(_MoonViewLut, sampler_LinearClamp, uv, 0).rgb
                                : SAMPLE_TEXTURE2D_LOD(_SunViewLut, sampler_LinearClamp, uv, 0).rgb;
                e += L * weight;
            }
        }
        return float4(e * inv, 1.0);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass { Name "Transmittance" HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragTransmittance
            ENDHLSL }
        Pass { Name "MultiScattering" HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragMultiScattering
            ENDHLSL }
        Pass { Name "SkyView" HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragSkyView
            ENDHLSL }
        Pass { Name "Summary" HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragSummary
            ENDHLSL }
    }
}
