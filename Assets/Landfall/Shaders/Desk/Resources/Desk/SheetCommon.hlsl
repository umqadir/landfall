#ifndef LANDFALL_SHEET_COMMON_INCLUDED
#define LANDFALL_SHEET_COMMON_INCLUDED

// Shared helpers for the plotting-sheet shaders. Paper coordinates are metres, x east, y north, origin at the
// sheet centre (object space x and z of the sheet's meshes).

float SheetHash(float2 p)
{
    p = frac(p * float2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x);
}

// Value noise in [0, 1], quintic interpolation.
float SheetNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float2 u = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    float a = SheetHash(i);
    float b = SheetHash(i + float2(1, 0));
    float c = SheetHash(i + float2(0, 1));
    float d = SheetHash(i + float2(1, 1));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Weight that fades a noise octave of the given cell size out as the pixel footprint approaches it, so fine
// detail never aliases at a distance and appears when the head leans in.
float SheetOctaveWeight(float cellMetres, float footprintMetres)
{
    return 1.0 - smoothstep(0.25, 0.6, footprintMetres / cellMetres);
}

// Pencil/graphite tooth: graphite catches on the paper's high points. Returns a factor near 1 (0.6..1).
float SheetGrain(float2 p, float footprint)
{
    float w = SheetOctaveWeight(0.00022, footprint);
    float n = SheetNoise(p * (1.0 / 0.00022)) * 0.6 + SheetNoise(p * (1.0 / 0.00011) + 17.0) * 0.4;
    return lerp(1.0, 0.62 + 0.38 * n, w);
}

// Coverage of a stroke of physical half width h (metres) at unsigned distance d, for a pixel footprint fp across
// the stroke. Strokes thinner than a pixel are drawn one pixel wide at reduced intensity, so a
// hairline stays one crisp pixel far away (intensity falling as the square root of
// the width ratio, so thin lines stay legible) and resolves to its real width when the head leans in.
float SheetStroke(float d, float h, float fp)
{
    fp = max(fp, 1e-7);
    float w = max(2.0 * h, fp);
    return saturate((0.5 * w - d) / fp + 0.5) * sqrt(2.0 * h / w);
}

// Coverage of the inside of an interval end (distance e inside, negative outside), pixel footprint fp.
float SheetEdge(float e, float fp)
{
    return saturate(e / max(fp, 1e-7) + 0.5);
}

#endif
