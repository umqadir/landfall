// stereo-check: skip functions only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_BODIES_INCLUDED
#define LANDFALL_SKY_BODIES_INCLUDED

// Photometry of the Sun and Moon discs, used by Bodies.shader. Include after SkyCommon.hlsl.
// Luminances are cd/m2 in linear sRGB primaries.

// ---------------------------------------------------------------- Sun
// Mean luminance of the solar disc outside the atmosphere: the luminous solar constant 133.8 klx (Darula, Kittler and
// Gueymard 2005, Solar Energy 79, 559) over the disc's solid angle at 1 au, pi (959.63")^2 = 6.800e-5 sr:
// 1.968e9 cd/m2. Distance cancels, so it holds all year.
#define SKY_SUN_MEAN_LUMINANCE 1.968e9

// Limb darkening I(mu)/I(1) = 1 - u - v + u mu + v mu^2, the quadratic law of Allen's Astrophysical Quantities, with
// u(lambda), v(lambda) from the 5th-order fits to Allen's table in SolarSoft darklimb_u.pro / darklimb_v.pro
// (D. Alexander 1996), evaluated at about the dominant wavelengths of the sRGB primaries, 611, 549 and 464 nm.
// At 549 nm this is a0 = 0.30, a1 = 0.915, a2 = -0.215 (Allen 14th ed. gives 0.3, 0.93, -0.23 at 550 nm).
static const float3 kSunLimbU = float3(0.8435, 0.9150, 0.9783);
static const float3 kSunLimbV = float3(-0.2055, -0.2146, -0.1806);

// Luminance at mu = cos(angle from disc centre on the solar surface). Each channel is normalised so that its mean
// over the disc, 1 - u/3 - v/2 times the centre value, is the mean luminance: the disc as a whole is white.
float3 SkySunLuminance(float mu)
{
    float3 profile = 1.0 - kSunLimbU - kSunLimbV + mu * (kSunLimbU + mu * kSunLimbV);
    float3 discMean = 1.0 - kSunLimbU / 3.0 - kSunLimbV * 0.5;
    return SKY_SUN_MEAN_LUMINANCE * profile / discMean;
}

// ---------------------------------------------------------------- Moon
// Lommel-Seeliger reflectance, radiance proportional to mu0 / (mu0 + mu) (e.g. Hapke 2012, Theory of Reflectance and
// Emittance Spectroscopy, ch. 8): uniform at full Moon (mu0 = mu), no limb darkening, bright limb at other phases.
// The phase-dependent scale (full-Moon luminance and the phase curve) is set per frame from C# (BodyRenderer).
//
// Box-filtered over a pixel footprint w0 in mu0 so the terminator is anti-aliased analytically: the mean of
// max(x, 0) / (max(x, 0) + mu) for x in [mu0 - w0/2, mu0 + w0/2], with the antiderivative x - mu ln(1 + x/mu).
float SkyLommelSeeligerFiltered(float mu0, float mu, float w0)
{
    mu = max(mu, 1e-4);
    float a = max(mu0 - 0.5 * w0, 0.0);
    float b = max(mu0 + 0.5 * w0, 0.0);
    if (w0 < 1e-5) return max(mu0, 0.0) / (max(mu0, 0.0) + mu);
    float fb = b - mu * log(1.0 + b / mu);
    float fa = a - mu * log(1.0 + a / mu);
    return (fb - fa) / w0;
}

#endif
