// stereo-check: skip shared functions only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_ATMOSPHERE_INCLUDED
#define LANDFALL_SKY_ATMOSPHERE_INCLUDED

// Sky-view LUT addressing, shared by the LUT bake (AtmosphereLut.shader) and the background.
// The sky-view LUT holds the luminance of the upper hemisphere lit by one light (Sun or Moon), relative to the light:
//   u = sin(dAz / 2), dAz = azimuth of the view from the light's azimuth, 0..pi (the sky is mirror-symmetric about
//       the light's vertical); linear near the light (where the aureole is), compressed toward the anti-light point;
//   v = sqrt(sin(altitude)), altitude 0..90 deg, so texels crowd at the horizon (the first row spans 0.003 deg).
// Both are cheap to evaluate per pixel (one rsqrt and two sqrt, no inverse trigonometry).
// Lookups use texel centres: the bake writes u, v = 0 and 1 exactly on the first and last texel centres.

#define SKY_VIEW_LUT_W 192
#define SKY_VIEW_LUT_H 128

float2 SkyViewUnitToUv(float2 unit)
{
    const float2 n = float2(SKY_VIEW_LUT_W, SKY_VIEW_LUT_H);
    return (0.5 + unit * (n - 1.0)) / n;
}

// dir: unit view direction (world); lightDir: unit direction of the light (world). Altitudes below 0 use the horizon row.
float2 SkyViewUv(float3 dir, float3 lightDir)
{
    float2 dh = dir.xz, lh = lightDir.xz;
    float c = dot(dh, lh) * rsqrt(max(dot(dh, dh) * dot(lh, lh), 1e-16));
    float u = sqrt(saturate(0.5 - 0.5 * c));
    float v = sqrt(saturate(dir.y));
    return SkyViewUnitToUv(float2(u, v));
}

#endif
