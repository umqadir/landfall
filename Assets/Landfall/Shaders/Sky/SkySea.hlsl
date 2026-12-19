// stereo-check: skip shared functions only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_SEA_INCLUDED
#define LANDFALL_SKY_SEA_INCLUDED

// Open-ocean surface for the background pass. Include after SkyCommon.hlsl.
// Resolved waves: 12 deep-water sinusoids from the Pierson-Moskowitz spectrum (set by C#, see SeaState in BackgroundRenderer.cs),
// each faded out between 16 and 8 pixels per wavelength (phase gradient over the pixel footprint in both screen
// directions), and faded with grazing angle once the view skims the water at less than twice the wave's own slope (there
// its faces are hidden and its reflection folds into the sky, which only aliases). The slope variance a faded wave
// carried moves into the statistical surface below, so the sea keeps its total roughness at every distance and
// nothing aliases or crawls (the LEAN / Bruneton 2010 idea). Unresolved waves: Cox and Munk (1954) isotropic
// slope distribution, reflected sky with the mean Fresnel factor and the Sun/Moon glitter as Bruneton, Neyret and
// Holzschuch (2010), "Real-time Realistic Ocean Lighting using Seamless Transitions from Geometry to BRDF".

#define SKY_SEA_WAVES 12   // Landfall.Sky.SeaState.Count

float4 _BgWaveK[SKY_SEA_WAVES];   // xy = wave vector (rad/m, world x and z), z = angular frequency (rad/s), w = phase
float4 _BgWaveA[SKY_SEA_WAVES];   // x = slope amplitude a|k|, y = |k|, z = slope variance per axis it carries (a|k|)^2/4

// Sum of resolved wave slopes at water position p (world xz, m) and time t; filtered by the pixel footprint
// (dpdx, dpdy = screen derivatives of p); grazing = sine of the view's elevation above the mean surface.
// sigma2 gets the slope variance per axis of the waves faded out.
float2 SeaWaveSlope(float2 p, float t, float2 dpdx, float2 dpdy, float grazing, inout float sigma2)
{
    float2 slope = 0.0;
    // Smallest footprint over all directions (a lower bound on every wave's phase gradient / |k|); when even the
    // longest wave is under 8 px along it, every wave is filtered and the loop is skipped (coherent: far water).
    float lx = length(dpdx), ly = length(dpdy);
    float fpMin = abs(dpdx.x * dpdy.y - dpdx.y * dpdy.x) / max(lx + ly, 1e-12);
    if (_BgWaveA[0].y * fpMin > 0.25 * SKY_PI)
    {
        [unroll] for (int j = 0; j < SKY_SEA_WAVES; j++) sigma2 += _BgWaveA[j].z;
        return slope;
    }
    [unroll] for (int i = 0; i < SKY_SEA_WAVES; i++)
    {
        float2 k = _BgWaveK[i].xy;
        // Phase change per pixel (gradient over both screen axes); full detail at <= pi/8 (16 px per wavelength),
        // none at pi/4 (8 px). The reflection is a steep function of slope near the horizon, so it makes harmonics
        // of each wave: twice the usual margin keeps them under the pixel rate too.
        float dph = length(float2(dot(k, dpdx), dot(k, dpdy)));
        float f = saturate(2.0 - dph * (8.0 / SKY_PI)) * saturate(grazing / (2.0 * _BgWaveA[i].x));
        float ph = dot(k, p) - _BgWaveK[i].z * t + _BgWaveK[i].w;
        slope += (f * _BgWaveA[i].x / _BgWaveA[i].y) * k * cos(ph);
        sigma2 += (1.0 - f * f) * _BgWaveA[i].z;
    }
    return slope;
}

// Bruneton 2010: Fresnel reflectance averaged over the slope distribution (fit), floored at normal incidence.
float SeaMeanFresnel(float cosV, float sigma)
{
    float x = pow(saturate(1.0 - cosV), 5.0 * exp(-2.69 * sigma)) / (1.0 + 22.7 * pow(sigma, 1.5));
    return max(x, 0.02);
}

// Smith shadowing for Beckmann slopes, rational fit of Walter et al. (2007), "Microfacet Models for Refraction
// through Rough Surfaces", eq. 27; sigma2 = slope variance per axis (Beckmann m^2 = 2 sigma2).
float SeaLambda(float cosT, float sigma2)
{
    float a = cosT * rsqrt(max((1.0 - cosT * cosT) * 2.0 * sigma2, 1e-12));
    return a < 1.6 ? (1.0 - 1.259 * a + 0.396 * a * a) / (3.535 * a + 2.181 * a * a) : 0.0;
}

// Radiance reflected toward V from a light of normal irradiance 1 in direction L (Bruneton 2010, reflectedSunRadiance,
// isotropic Cox-Munk slopes about the local normal N).
float SeaGlitter(float3 L, float3 V, float3 N, float sigma2)
{
    float zL = dot(L, N);
    if (zL <= 0.0) return 0.0;
    float3 H = normalize(L + V);
    float zV = max(dot(V, N), 0.01);
    float zH = max(dot(H, N), 1e-3), zH2 = zH * zH;
    float p = exp(-(1.0 - zH2) / (2.0 * sigma2 * zH2)) / (2.0 * SKY_PI * sigma2);
    float f = 1.0 - saturate(dot(V, H));
    float fresnel = 0.02 + 0.98 * f * f * f * f * f;
    return fresnel * p / ((1.0 + SeaLambda(max(zL, 0.01), sigma2) + SeaLambda(zV, sigma2)) * zV * zH2 * zH2 * 4.0);
}

#endif
