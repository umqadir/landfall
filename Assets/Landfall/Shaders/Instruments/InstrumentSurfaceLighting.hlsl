// Landfall instruments: lighting and procedural detail for InstrumentSurface.shader.
// Lighting comes only from what the sky drives: the ambient probe (RenderSettings Flat or Trilight, read through
// the standard SH uniforms), the main directional light, and an optional analytic red chart lamp fed by globals
// (InstrumentLighting.cs). Metals reflect a small analytic environment built from those same inputs (no probes).
#ifndef LANDFALL_INSTRUMENT_SURFACE_LIGHTING_INCLUDED
#define LANDFALL_INSTRUMENT_SURFACE_LIGHTING_INCLUDED

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/AmbientProbe.hlsl"
#include "LfLamp.hlsl"

// Globals set by Landfall.Play.InstrumentLighting (all optional: zero means "not set").
float4 _LfEnvGroundColor;   // rgb albedo of the deck seen low down in reflections (linear)
float  _LfLampGlow;         // 0..1 multiplier on emissive lamp lenses

// ------------------------------------------------------------------ noise (float precision, object space)

float LfHash13(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}

// Value noise in [0, 1] with a quintic fade.
float LfNoise3(float3 p)
{
    float3 i = floor(p);
    float3 f = p - i;
    float3 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float n000 = LfHash13(i);
    float n100 = LfHash13(i + float3(1, 0, 0));
    float n010 = LfHash13(i + float3(0, 1, 0));
    float n110 = LfHash13(i + float3(1, 1, 0));
    float n001 = LfHash13(i + float3(0, 0, 1));
    float n101 = LfHash13(i + float3(1, 0, 1));
    float n011 = LfHash13(i + float3(0, 1, 1));
    float n111 = LfHash13(i + float3(1, 1, 1));
    return lerp(lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y),
                lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.y), u.z);
}

// Noise with its object-space gradient by forward differences (4 lookups).
float LfNoiseGrad(float3 p, out float3 grad)
{
    const float e = 0.12;
    float n = LfNoise3(p);
    grad = float3(LfNoise3(p + float3(e, 0, 0)), LfNoise3(p + float3(0, e, 0)), LfNoise3(p + float3(0, 0, e))) - n;
    grad /= e;
    return n;
}

// 1 while a feature of one unit of coord is several pixels wide, fading to 0 before it would alias.
float LfDetailFade(float footprint) { return 1.0 - smoothstep(0.22, 0.6, footprint); }

// Any unit vector perpendicular to a.
float3 LfPerpendicular(float3 a)
{
    float3 t = abs(a.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0);
    return normalize(cross(a, t));
}

// ------------------------------------------------------------------ surface description

struct LfSurface
{
    float3 albedo;          // linear diffuse colour (dielectric) or specular colour (metal)
    float  metallic;
    float  roughness;       // perceptual
    float  f0;              // dielectric reflectance at normal incidence
    float  coat;            // clear coat (varnish, lacquer, enamel gloss) strength
    float  coatRoughness;
    float  sheen;           // cloth-like rim
    float  anisotropy;      // -1..1, along tangentOS
    float3 tangentOS;       // anisotropy direction, object space, unit (or zero)
    float3 bumpOS;          // object-space normal perturbation (gradient, tangential part used)
    float  coatFollowsBump; // 1: coat uses the bumped normal (enamel); 0: coat stays smooth (varnish over grain)
};

// ------------------------------------------------------------------ lighting helpers

float LfPow5(float x) { float x2 = x * x; return x2 * x2 * x; }

float3 LfFresnel(float3 f0, float cosTheta) { return f0 + (1.0 - f0) * LfPow5(1.0 - cosTheta); }

// Karis' analytic approximation of the split-sum environment BRDF.
float2 LfEnvBRDF(float roughness, float NoV)
{
    const float4 c0 = float4(-1, -0.0275, -0.572, 0.022);
    const float4 c1 = float4(1, 0.0425, 1.04, -0.04);
    float4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * NoV)) * r.x + r.y;
    return float2(-1.04, 1.04) * a004 + r.zw;
}

// Isotropic GGX * Smith-joint visibility, times PI (Unity lights are pre-multiplied by PI).
float LfSpecGGX(float a2, float NoH, float NoV, float NoL)
{
    float d = NoH * NoH * (a2 - 1.0) + 1.0;
    float D = a2 / max(d * d, 1e-7);
    float a = sqrt(a2);
    float vis = 0.5 / max(NoL * (NoV * (1.0 - a) + a) + NoV * (NoL * (1.0 - a) + a), 1e-5);
    return D * vis;
}

// Anisotropic GGX (Burley) with Heitz's height-correlated visibility, times PI.
float LfSpecGGXAniso(float at, float ab, float3 H, float3 L, float3 V, float3 N, float3 T, float3 B)
{
    float ToH = dot(T, H), BoH = dot(B, H), NoH = saturate(dot(N, H));
    float ToV = dot(T, V), BoV = dot(B, V), NoV = saturate(dot(N, V));
    float ToL = dot(T, L), BoL = dot(B, L), NoL = saturate(dot(N, L));
    float3 v = float3(ToH / at, BoH / ab, NoH);
    float d = dot(v, v);
    float D = 1.0 / max(at * ab * d * d, 1e-7);
    float lv = NoL * length(float3(at * ToV, ab * BoV, NoV));
    float ll = NoV * length(float3(at * ToL, ab * BoL, NoL));
    float vis = 0.5 / max(lv + ll, 1e-5);
    return D * vis;
}

// ------------------------------------------------------------------ analytic environment

struct LfEnvironment
{
    float3 zenith;    // ambient seen looking up
    float3 horizon;   // ambient seen looking level
    float3 ground;    // ambient seen looking down
    float3 lightDir;  // to the main light, world
    float3 lightColor;
};

float3 LfGroundAlbedo()
{
    float3 g = _LfEnvGroundColor.rgb;
    return dot(g, g) > 0.0 ? g : float3(0.10, 0.065, 0.035); // scrubbed teak, linear
}

// What a perfect mirror would see in direction R, blurred analytically by roughness: sky above, a bright band at
// the horizon, dark sea below it and the deck when looking steeply down. Driven only by ambient and main light.
float3 LfEnvironmentColor(LfEnvironment env, float3 R, float roughness)
{
    float e = R.y;
    float blur = 0.015 + roughness * roughness * 0.9;

    // Sky: horizon brightness rising towards the zenith colour, plus a soft glow around the main light that wide
    // lobes need (the GGX term covers the sharp highlight).
    float3 skyH = env.horizon * 1.25;
    float3 sky = lerp(skyH, env.zenith * 0.95, smoothstep(0.0, 0.55 + blur, e));
    float sunCos = saturate(dot(R, env.lightDir));
    sky += env.lightColor * (0.10 * pow(sunCos, 6.0) + 0.04 * sunCos * sunCos);

    // Sea: Fresnel-bright near the horizon, dark and bluish below; the deck fills the steep downward view.
    float3 deep = env.horizon * float3(0.10, 0.15, 0.19) + env.ground * 0.05;
    float3 sea = lerp(skyH * 0.55, deep, smoothstep(0.0, 0.10 + blur, -e));
    float deckLight = saturate(env.lightDir.y);
    float3 deck = LfGroundAlbedo() * (env.ground + env.horizon * 0.6 + env.lightColor * deckLight);
    sea = lerp(sea, deck, smoothstep(0.30 - blur * 0.5, 0.65 + blur * 0.5, -e));

    float3 c = lerp(sea, sky, smoothstep(-blur, blur, e));

    // Bright haze band on the horizon, widened (and dimmed) by roughness.
    float w = 0.035 + blur * 0.6;
    c += (env.horizon * 0.35 + env.lightColor * 0.05) * exp(-(e * e) / (w * w)) * (0.06 / (0.06 + blur));
    return c;
}

// Smooth highlight compression above 0.8 so light near or past 1 rolls off instead of clipping flat (LDR target).
float3 LfShoulder(float3 c)
{
    const float t = 0.8;
    float3 over = max(c - t, 0.0);
    float3 soft = t + (1.0 - t) * (1.0 - exp(-over / (1.0 - t)));
    return lerp(c, soft, step(t, c));
}

#endif
