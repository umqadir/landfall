// stereo-check: skip functions only; no vertex or fragment programs here
#ifndef LANDFALL_SKY_REFRACTION_INCLUDED
#define LANDFALL_SKY_REFRACTION_INCLUDED

// The refraction formula, and nothing else. Included by SkyCommon.hlsl (which declares _SkyRefraction and SKY_PI).
// Its C# float mirror is Assets/Landfall/Sky/SkyRefraction.cs: change both together. SkyAgreementTests holds the
// mirror to Landfall.Core.Corrections.ApparentFromTrueAltitude within 0.02'.

#define SKY_REFRACTION_JOIN_DEG (-1.0)

// ---------------------------------------------------------------- refraction (Landfall.Core.Corrections, in float)
// Mean refraction R0 (degrees) and dR0/dH at APPARENT altitude h (degrees): the Nautical Almanac's
// R0 = 0.0167 / tan(H + 7.32/(H + 4.32)) down to -1 deg, Core's smooth continuation below.
void SkyR0(float h, out float r0, out float slope)
{
    if (h >= SKY_REFRACTION_JOIN_DEG)
    {
        float d = h + 4.32;
        float a = (h + 7.32 / d) * (SKY_PI / 180.0);
        float s = sin(a), c = cos(a);
        r0 = 0.0167 * c / s;
        slope = -0.0167 / (s * s) * (1.0 - 7.32 / (d * d)) * (SKY_PI / 180.0);
    }
    else
    {
        float e = exp(h - SKY_REFRACTION_JOIN_DEG);     // tau = 1 deg
        r0 = _SkyRefraction.y - _SkyRefraction.z * (1.0 - e);
        slope = _SkyRefraction.z * e;
    }
}

// True (unrefracted) altitude from apparent altitude, degrees.
float SkyTrueAltDeg(float apparentAltDeg)
{
    float r0, slope;
    SkyR0(apparentAltDeg, r0, slope);
    return apparentAltDeg - _SkyRefraction.x * r0;
}

// Apparent altitude from true altitude, degrees: Newton on g(H) = H - f R0(H) - true, as Core does.
float SkyApparentAltDeg(float trueAltDeg)
{
    float f = _SkyRefraction.x;
    float r0, slope;
    SkyR0(trueAltDeg, r0, slope);
    float h = trueAltDeg + f * r0;
    for (int i = 0; i < 4; i++)
    {
        SkyR0(h, r0, slope);
        h -= (h - f * r0 - trueAltDeg) / (1.0 - f * slope);
    }
    return h;
}

#endif
