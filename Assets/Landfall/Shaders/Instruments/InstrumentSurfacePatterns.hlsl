// Landfall instruments: procedural object-space detail (models carry no UVs). Every pattern is band-limited: its
// amplitude fades with the screen-space footprint of its coordinate, so nothing shimmers at 25 px/deg.
// _PatternAxis is the grain direction (wood, teak, rope) or the turning axis (metal), in object space.
// _PatternScale is features per metre of the pattern's main coordinate; _PatternStrength scales the effect.
#ifndef LANDFALL_INSTRUMENT_SURFACE_PATTERNS_INCLUDED
#define LANDFALL_INSTRUMENT_SURFACE_PATTERNS_INCLUDED

// Axis frame: q.x along the axis, q.yz across it.
float3 LfAxisFrame(float3 p, float3 A, out float3 P1, out float3 P2)
{
    P1 = LfPerpendicular(A);
    P2 = cross(A, P1);
    return float3(dot(p, A), dot(p, P1), dot(p, P2));
}

float LfFootprint(float c) { return fwidth(c); }

// Orthonormal rotation so value-noise lattices do not line up with the (axis-aligned) faces of a part.
static const float3x3 LfNoiseRotation = float3x3(0.00, 0.80, 0.60, -0.80, 0.36, -0.48, -0.60, -0.48, 0.64);
float LfFootprint3(float3 c) { float3 w = fwidth(c); return max(w.x, max(w.y, w.z)); }

void LfApplyPattern(inout LfSurface s, float3 p, float3 nOS)
{
    float scale = _PatternScale;
    float k = _PatternStrength;
    float3 A = normalize(_PatternAxis.xyz + float3(0, 0, 1e-6));
    float3 P1, P2;
    float3 q = LfAxisFrame(p, A, P1, P2);

#if defined(_PATTERN_WOOD)
    // Varnished mahogany. Growth rings around a log centre off the part (quartersawn faces show straight, irregularly
    // spaced stripes; end grain shows rings), wobbling slowly along the grain; a broad ribbon figure (interlocked
    // grain) in long light and dark bands; fine pores that only appear up close.
    float2 c = q.yz - float2(0.23, -0.17);
    float lowWarp = LfNoise3(float3(q.x * 1.3, q.y * 7.0, q.z * 7.0)) - 0.5;
    float midWarp = LfNoise3(float3(q.x * 7.0, q.y * 45.0, q.z * 45.0)) - 0.5;
    float ringCoord = (length(c) + lowWarp * 0.035 + midWarp * 0.005) * scale;
    ringCoord += (LfNoise3(float3(ringCoord * 0.31, 3.1, 7.7)) - 0.5) * 1.6;      // uneven ring widths
    float ringFade = LfDetailFade(LfFootprint(ringCoord));
    float s1 = 0.5 + 0.5 * sin(ringCoord * 6.2831853);
    float s2 = s1 * s1;
    float late = lerp(0.3, s2 * s1, ringFade);
    float ribbon = LfNoise3(float3(q.x * 2.2, q.y * 40.0, q.z * 40.0));
    float3 poreCoord = float3(q.x * 170.0, q.y * 2600.0, q.z * 2600.0);
    float poreFade = LfDetailFade(LfFootprint3(poreCoord) * 0.7);
    float pore = smoothstep(0.66, 0.95, LfNoise3(poreCoord)) * poreFade;
    float t = saturate(late * 0.45 * k + (ribbon - 0.5) * 0.7 * k + 0.15);
    s.albedo = lerp(s.albedo, _PatternColor.rgb, t) * (1.0 - pore * 0.3 * k);
    s.roughness = saturate(s.roughness + pore * 0.2 - (ribbon - 0.5) * 0.15);
    s.coatFollowsBump = 0.0;

#elif defined(_PATTERN_TEAK)
    // Scrubbed, weathered teak: a silver-grey patina over golden brown (thinner where the grain is dense), dark open
    // grain lines along the plank, slightly raised grain.
    float3 sc = float3(q.x * 4.0, q.y * scale, q.z * scale);
    float fs = LfDetailFade(LfFootprint3(sc));
    float3 g1;
    float grain = LfNoiseGrad(sc, g1);
    float fine = LfNoise3(sc * float3(2.0, 3.1, 3.1) + 17.0);
    float broad = LfNoise3(float3(q.x * 1.5, q.y * 18.0, q.z * 18.0));
    float patina = saturate(0.45 + (broad - 0.5) * 0.5 * k);
    float3 col = lerp(s.albedo, _PatternColor.rgb, patina);
    float dark = smoothstep(0.58, 0.85, grain * 0.7 + fine * 0.3) * fs;
    s.albedo = col * (1.0 - dark * 0.35 * k) * (1.0 + (fine - 0.5) * 0.12 * fs);
    float3 gOS = (g1.y * P1 + g1.z * P2) * scale;   // gradient across the grain, per metre
    s.bumpOS += gOS * (0.00003 * k * fs);            // ~30 um raised grain
    s.roughness = saturate(s.roughness + dark * 0.1);

#elif defined(_PATTERN_METAL)
    // Turned or brushed metal: circumferential tooling marks around the axis, as a lathe leaves them, and the
    // matching anisotropic highlight (stretched across the marks).
    float r = length(q.yz);
    float lc = (r + q.x * 0.6) * scale;
    float lf = LfDetailFade(LfFootprint(lc));
    float lines = LfNoise3(float3(lc, q.y * 30.0, q.z * 30.0)) * 0.7 + LfNoise3(float3(lc * 2.7, 5.0, q.x * 40.0)) * 0.3;
    s.albedo *= 1.0 + (lines - 0.5) * 0.14 * k * lf;
    s.roughness = saturate(s.roughness + (lines - 0.5) * 0.10 * k * lf);
    float3 radial = q.y * P1 + q.z * P2;
    float rl = length(radial);
    s.tangentOS = rl > 1e-4 ? cross(A, radial / rl) : P1;
    s.anisotropy = _Anisotropy * smoothstep(0.001, 0.004, r);

#elif defined(_PATTERN_ENAMEL)
    // Black crackle (wrinkle) enamel: ~1.5 mm wrinkles with finer ones on top, glossier on the ridges.
    float3 g1, g2;
    float3 c1 = mul(LfNoiseRotation, p) * scale;
    float3 c2 = mul(LfNoiseRotation, c1) * 2.37 + 11.0;
    float n1 = LfNoiseGrad(c1, g1);
    float n2 = LfNoiseGrad(c2, g2);
    g1 = mul(g1, LfNoiseRotation);                       // back to object space
    g2 = mul(mul(g2, LfNoiseRotation), LfNoiseRotation);
    float f1 = LfDetailFade(LfFootprint3(c1));
    float f2 = LfDetailFade(LfFootprint3(c2));
    s.bumpOS += (g1 * f1 + g2 * 0.55 * f2) * (scale * 0.00009 * k);   // ~90 um relief
    s.roughness = saturate(s.roughness - (n1 - 0.5) * 0.25 * k * f1);
    s.albedo *= 1.0 + (n2 - 0.5) * 0.25 * k * f2;
    s.coatFollowsBump = 1.0;

#elif defined(_PATTERN_FIBRE)
    // Paper, felt and similar: two octaves of mottle and a soft fibre relief.
    float3 g1;
    float3 c1 = mul(LfNoiseRotation, p) * scale;
    float3 c2 = mul(LfNoiseRotation, c1) * 3.1 + 7.0;
    float n1 = LfNoiseGrad(c1, g1);
    g1 = mul(g1, LfNoiseRotation);
    float n2 = LfNoise3(c2);
    float f1 = LfDetailFade(LfFootprint3(c1));
    float f2 = LfDetailFade(LfFootprint3(c2));
    float m = (n1 - 0.5) * f1 * 0.6 + (n2 - 0.5) * f2 * 0.4;
    s.albedo *= 1.0 + m * k;
    s.bumpOS += g1 * f1 * (scale * 0.00002 * k);

#elif defined(_PATTERN_WEAVE)
    // Plain-weave canvas on the plane facing the dominant object-space normal axis.
    float3 an = abs(nOS);
    float2 uv = an.y > an.x && an.y > an.z ? p.xz : (an.x > an.z ? p.zy : p.xy);
    float2 w = uv * scale * 6.2831853;
    float fw = LfDetailFade(max(fwidth(uv.x), fwidth(uv.y)) * scale);
    float weave = sin(w.x) * sin(w.y);
    float slub = LfNoise3(float3(uv * scale * 0.21, 3.0));
    s.albedo *= 1.0 + (weave * 0.12 + (slub - 0.5) * 0.2) * k * fw;
    s.roughness = saturate(s.roughness + weave * 0.06 * fw);

#elif defined(_PATTERN_ROPE)
    // Three-strand laid rope along the axis: helical strands with fibre mottle.
    float r = max(length(q.yz), 1e-4);
    float theta = atan2(q.z, q.y);
    float phase = q.x * scale + theta * (3.0 / 6.2831853);
    float pf = LfDetailFade(LfFootprint(phase));
    float strand = sin(phase * 6.2831853);
    float3 dphase = A * scale + (3.0 / 6.2831853) * ((q.y * P2 - q.z * P1) / (r * r));
    s.bumpOS += cos(phase * 6.2831853) * dphase * (6.2831853 * 0.0006 * k * pf);   // ~0.6 mm strand relief
    float fib = LfNoise3(float3(q.x * 900.0, q.y * 300.0, q.z * 300.0));
    float ff = LfDetailFade(LfFootprint(q.x * 900.0));
    s.albedo *= 1.0 + (strand * 0.18 * pf + (fib - 0.5) * 0.25 * ff) * k;
#endif
}

#endif
