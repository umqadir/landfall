// stereo-check: skip functions only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_POINT_SOURCE_INCLUDED
#define LANDFALL_SKY_POINT_SOURCE_INCLUDED

// Display mapping of a point source (stars, planets): from how far it is above the visibility threshold to the peak
// and width of an analytic Gaussian sprite in screen pixels, plus a concentric glow for the brightest. Include after
// SkyCommon.hlsl.
//
// x = limiting magnitude - effective magnitude (magnitudes above threshold; the source is visible when x > 0).
// Core: the peak of the minimum-footprint sprite (display linear) is
//     p = SKY_PS_P1 (10^(0.3 x) - 1) / (10^0.3 - 1),
// zero at threshold with a finite slope (sources fade in smoothly as the limit passes them, no popping) and growing
// as flux^0.75, so each magnitude is a clear step: x = 1, 2, 3 peak at 0.075, 0.23, 0.53 (sRGB 77, 132, 192 on
// black), and x = 4 is at the knee. Near SKY_PS_PEAK the peak saturates smoothly (r = p / SKY_PS_PEAK, peak = p / (1 + r^4)^(1/4)) and
// the core widens very slowly, sigma0 (1 + r^4)^(1/32) (Sirius at night 1.37x the minimum width), so stars stay
// pinpoints. Glow: what the saturated core cannot show goes into a soft concentric glow SKY_PS_HALO_WIDTH times wider,
// peak SKY_PS_HALO log2(1 + r^4) / 4 capped at SKY_PS_HALO_MAX (a first-magnitude star under a full Moon about 0.15,
// 0.3 on a dark night; Sirius and the planets at the cap), widening by SKY_PS_HALO_GROWTH per unit of that log. It stands in for the eye's own
// scatter around a bright point, which a display with no HDR cannot otherwise show. Both parts are centred, so the
// centroid is exact. The calibration is a display choice, not a published value.
// Colour: stars near threshold are seen without colour (rod vision); the B-V tint fades in from 1 to 5 mag above
// threshold (SkyPointSourceChroma).

#define SKY_PS_P1 0.075           // core peak 1 mag above threshold, display linear
#define SKY_PS_PEAK 1.0           // saturation level of the core peak, display linear
#define SKY_PS_HALO 0.16          // glow peak per unit of log2(1 + r^4) / 4
#define SKY_PS_HALO_MAX 0.35      // glow peak cap
#define SKY_PS_HALO_WIDTH 3.0     // glow sigma / minimum core sigma
#define SKY_PS_HALO_GROWTH 0.12   // relative glow widening per unit of log2(1 + r^4) / 4
#define SKY_PS_WINDOW 3.0         // sprite half size in sigmas; the Gaussian is windowed to exactly zero there
#define SKY_FWHM_TO_SIGMA 0.42466

// Unsaturated core peak p (display linear) for x magnitudes above threshold; 0 at and below threshold.
float SkyPointSourcePeak(float magAboveLimit)
{
    // 10^(0.3 x) = 2^(0.3 log2(10) x); 1 / (10^0.3 - 1) = 1.00475
    return SKY_PS_P1 * 1.00475 * max(exp2(0.9965784 * magAboveLimit) - 1.0, 0.0);
}

// pLin: unsaturated core peak (SkyPointSourcePeak, times any scintillation); sigma0: minimum-footprint sigma in px.
// Returns the core's peak and sigma (px) and the glow's peak and sigma (px).
void SkyPointSourceShape(float pLin, float sigma0, out float peak, out float sigma, out float haloPeak, out float haloSigma)
{
    float r = pLin / SKY_PS_PEAK;
    float r4 = 1.0 + r * r * r * r;
    peak = pLin * rsqrt(sqrt(r4));                       // pLin / r4^(1/4): linear, then a knee at SKY_PS_PEAK
    sigma = sigma0 * exp2(log2(r4) * (1.0 / 32.0));      // r4^(1/32)
    float l = 0.25 * log2(r4);                           // ~ log2(r) above the knee, ~ r^4 / 2.8 below it
    haloPeak = min(SKY_PS_HALO * l, SKY_PS_HALO_MAX);
    haloSigma = SKY_PS_HALO_WIDTH * sigma0 * (1.0 + SKY_PS_HALO_GROWTH * l);
}

// 0 (white) to 1 (full B-V tint) with magnitudes above threshold.
float SkyPointSourceChroma(float magAboveLimit)
{
    return smoothstep(1.0, 5.0, magAboveLimit);
}

// Windowed Gaussian, 1 at the centre and exactly 0 at SKY_PS_WINDOW sigmas. invTwoSigma2 = 1 / (2 sigma^2).
float SkyPointSourceProfile(float2 offsetPx, float invTwoSigma2)
{
    const float edge = 0.011108996538;   // exp(-SKY_PS_WINDOW^2 / 2)
    float g = exp(-dot(offsetPx, offsetPx) * invTwoSigma2);
    return saturate((g - edge) * (1.0 / (1.0 - edge)));
}

#endif
