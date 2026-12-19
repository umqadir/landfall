// stereo-check: skip shared functions and globals only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_COMMON_INCLUDED
#define LANDFALL_SKY_COMMON_INCLUDED

// Shared by every sky shader (background, stars, bodies). Include after URP's Core.hlsl.
// All directions are world space = local horizon frame: +X east, +Y up, +Z true north. Sky objects are at
// infinity: use direction only. Globals are set by Landfall.Sky.SkyGlobals (per frame and per camera).

// ---- per frame
float4x4 _SkyEquatorToWorld;   // rotation, equator-of-date -> world
float4 _SkyRefraction;         // x = f (Almanac refraction factor x World.RefractionScale), y = R0 at the join (deg), z = dR0/dH at the join
float4 _SkyHorizon;            // x = sin(-dip), y = dip (rad), z = sea level world y, w = height of eye (m)
float4 _SkyExposure;           // x = exposure (display = SkyTone(luminance cd/m2 * x)), y = limiting magnitude (naked eye, zenith), z = horizon contrast 0..1, w = time (s, wrapped at 3600)
float4 _SkySunDirTrue;         // xyz topocentric unrefracted, w = semi-diameter (rad)
float4 _SkySunDirApp;          // xyz apparent (refracted) centre, w = semi-diameter (rad)
float4 _SkyMoonDirTrue;        // as the Sun
float4 _SkyMoonDirApp;
float4 _SkyMoonLight;          // xyz = unit vector from the Moon's centre toward the light (Sun) for shading its sphere, w = illuminated fraction
float4 _SkyZenithTau;          // rgb = vertical optical depth of the atmosphere, a = the V-band value (stars)

// ---- per camera
float4 _SkyCam;                // x = light gain of this optical path (shade and mirror transmission; 1 naked eye),
                               // y = magnitude offset added to every point source (negative = brighter; -2 in the scope, plus shades),
                               // z = 1 in a scope camera, 0 otherwise, w = minimum star footprint (px)

#define SKY_PI 3.14159265358979

#include "Assets/Landfall/Shaders/Sky/SkyRefraction.hlsl"

float SkyAltDeg(float3 dir)
{
    return atan2(dir.y, length(dir.xz)) * (180.0 / SKY_PI);
}

// Rotates a unit direction toward the zenith by liftDeg (negative lowers it), keeping its azimuth.
float3 SkyLift(float3 dir, float liftDeg)
{
    float horiz = length(dir.xz);
    if (horiz < 1e-6) return dir;
    float3 up = float3(-dir.x * dir.y / horiz, horiz, -dir.z * dir.y / horiz);
    float s, c;
    sincos(liftDeg * (SKY_PI / 180.0), s, c);
    return dir * c + up * s;
}

float3 SkyApparentDir(float3 dirTrue)
{
    float t = SkyAltDeg(dirTrue);
    return SkyLift(dirTrue, SkyApparentAltDeg(t) - t);
}

float3 SkyTrueDir(float3 dirApparent)
{
    float h = SkyAltDeg(dirApparent);
    return SkyLift(dirApparent, SkyTrueAltDeg(h) - h);
}

// ---------------------------------------------------------------- sea horizon
// Coverage of the sky side of the sea horizon for a pixel looking along the unit apparent direction:
// 1 above, 0 below, anti-aliased over one pixel from the screen-space derivative. Fragment shaders only.
// The horizon is at apparent altitude -dip, one value for both eyes.
float SkyAboveHorizon(float3 dirApparent)
{
    float s = dirApparent.y - _SkyHorizon.x;
    return saturate(s / max(fwidth(s), 1e-7) + 0.5);
}

// ---------------------------------------------------------------- extinction
// Relative air mass at apparent altitude (Kasten and Young 1989, Applied Optics 28, 4735), clamped below -1 deg.
float SkyAirMass(float apparentAltDeg)
{
    float h = max(apparentAltDeg, -1.0);
    return 1.0 / (sin(h * (SKY_PI / 180.0)) + 0.50572 * pow(h + 6.07995, -1.6364));
}

float3 SkyExtinction(float apparentAltDeg)
{
    return exp(-_SkyZenithTau.rgb * SkyAirMass(apparentAltDeg));
}

// V-band extinction of a point source, magnitudes.
float SkyExtinctionMag(float apparentAltDeg)
{
    return 1.0857 * _SkyZenithTau.a * SkyAirMass(apparentAltDeg);
}

// ---------------------------------------------------------------- display
// There is no HDR target and no post stack: every sky shader ends in display-referred linear colour.
// x = luminance (cd/m2, as linear sRGB primaries) * _SkyExposure.x * _SkyCam.x. Exactly invertible.
// Because SkyTone(a + b) = 1 - (1 - SkyTone(a)) (1 - SkyTone(b)), light is added to what is already in the target
// exactly by "screen" blending: Blend OneMinusDstColor One. Every layer after the background uses that blend.
float3 SkyTone(float3 x) { return 1.0 - exp(-max(x, 0.0)); }
float3 SkyToneInverse(float3 c) { return -log(max(1.0 - c, 1e-6)); }

// Triangular noise of +-1 LSB of an 8-bit sRGB target, changing every frame. pixel = SV_POSITION.xy.
float3 SkyDither(float3 displayLinear, float2 pixel)
{
    float t = _SkyExposure.w * 60.0;
    float2 p = pixel + 5.588238 * frac(t * 0.61803399);
    float n1 = frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715))));
    float n2 = frac(52.9829189 * frac(dot(p + 17.0, float2(0.00583715, 0.06711056))));
    float3 enc = sqrt(max(displayLinear, 0.0)) + (n1 + n2 - 1.0) * (1.0 / 255.0);
    return enc * abs(enc);
}

#endif
