// Shared state and functions for the globe's shaders. Globals are set every frame by Landfall.Play.Globe.
// Object space of every globe renderer is the horizon frame (+X east, +Y up, +Z true north) centred on the globe.
#ifndef GLOBE_COMMON_INCLUDED
#define GLOBE_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

#define GLOBE_MAX_CIRCLES 9

float4x4 _GlobeHorizonToEarth;   // rows: earth x, y, z of a horizon-frame direction (transpose of EarthToHorizon)
float4x4 _GlobeEarthToHorizon;   // EarthToHorizon
float4 _GlobeLens;               // x zoom, y 1/zoom, z glass radius (m), w seconds (for the ghost's breath)
float4 _GlobeSun;                // xyz Sun GP direction (horizon frame), w 1 when set
float4 _GlobeGrid;               // x major step (rad), y minor step (rad), z minor alpha, w dash period (rad)
float4 _GlobeCircles[GLOBE_MAX_CIRCLES];       // xyz centre (horizon frame, map space), w radius (rad); last = ghost
float4 _GlobeCircleColors[GLOBE_MAX_CIRCLES];  // rgb colour, a strength
float4 _GlobeCircleInfo;         // x circle count (0..8), y ghost on (0/1), z ghost strength
float4 _GlobeLand;               // x 1 when the land mask is bound
TEXTURECUBE(_GlobeLandMask); SAMPLER(sampler_GlobeLandMask);

static const float GLOBE_PI = 3.14159265;

// Zoom lens, surface direction to map direction (both horizon frame): angle t from the top becomes t / zoom on the
// same azimuth. atan2 keeps it exact near the top, where acos would lose precision.
float3 GlobeSurfaceToMap(float3 s)
{
    float h = length(s.xz);
    float t = atan2(h, s.y) * _GlobeLens.y;
    float k = sin(t) / max(h, 1e-30);
    return float3(s.x * k, cos(t), s.z * k);
}

// Inverse lens. inside = false beyond 180 deg / zoom from the top, where nothing is shown.
float3 GlobeMapToSurface(float3 m, out bool inside)
{
    float h = length(m.xz);
    float t = atan2(h, m.y) * _GlobeLens.x;
    inside = t <= GLOBE_PI;
    float k = sin(t) / max(h, 1e-30);
    return float3(m.x * k, cos(t), m.z * k);
}

float3 GlobeMapToEarth(float3 m) { return mul((float3x3)_GlobeHorizonToEarth, m); }
float3 GlobeEarthToMap(float3 e) { return mul((float3x3)_GlobeEarthToHorizon, e); }

// Coverage of a line of width w pixels at distance d pixels from its centre, with a one-pixel ramp.
float GlobeLine(float dPx, float wPx) { return saturate(0.5 * wPx + 0.5 - dPx); }

// Light falling on the globe and its stand, from the published main light and ambient, plus a floor so that
// engraving and brass stay readable in the dark.
float3 GlobeAmbient() { return max(SampleSH(float3(0, 1, 0)), 0); }

float3 GlobeMainLightDirOS() { return normalize(mul((float3x3)unity_WorldToObject, _MainLightPosition.xyz)); }

// A soft studio environment derived from the ambient colour and the main light (there is no reflection probe):
// bright sky above, a horizon band, dark deck below and a broad lobe toward the light. Rough surfaces see a
// blurred version.
float3 GlobeEnvironment(float3 r, float roughness)
{
    float3 amb = GlobeAmbient();
    float3 L = GlobeMainLightDirOS();
    float spread = lerp(0.08, 0.6, roughness);
    float sky = smoothstep(-spread, spread, r.y);
    float3 env = lerp(amb * 0.16, amb * (1.05 + 0.55 * saturate(r.y)), sky);
    env += amb * 0.35 * exp(-abs(r.y) / (0.06 + spread * 0.5));
    // A soft "window" overhead and toward the light gives the glass and brass a shape-defining sheen.
    float3 win = normalize(float3(L.x * 0.5, 1.0, L.z * 0.5));
    float w = saturate(dot(r, win));
    env += amb * 0.9 * pow(w, lerp(40.0, 4.0, roughness));
    env += _MainLightColor.rgb * 0.35 * pow(saturate(dot(r, L)), lerp(24.0, 3.0, roughness));
    return env;
}

float GlobeFresnel(float nDotV, float f0) { float k = 1.0 - saturate(nDotV); float k2 = k * k; return f0 + (1.0 - f0) * k2 * k2 * k; }

#endif
