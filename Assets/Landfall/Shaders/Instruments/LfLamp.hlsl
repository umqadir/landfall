// Landfall: the red chart lamp, one analytic spot light shared by the instrument and desk shaders. Globals are set by
// Landfall.Play.InstrumentLighting (the boat drives them).
#ifndef LANDFALL_LAMP_INCLUDED
#define LANDFALL_LAMP_INCLUDED

float4 _LfLampPositionWS;   // xyz world position, w range in metres
float4 _LfLampColor;        // rgb irradiance at 1 m (linear), w unused
float4 _LfLampSpot;         // xyz beam axis (world, unit; zero = no cone), w cosine of the cone's outer edge
float4 _LfLampCone;         // x cosine of the cone's inner edge (full strength inside it)
float4 _LfLampBounce;       // rgb the pool's light thrown back off the table and paper (linear irradiance), w radius (m)
float4 _LfLampBounceCentre; // xyz world centre of the bounce (the pool)

bool LfLampOn() { return dot(_LfLampColor.rgb, _LfLampColor.rgb) > 0.0; }

// Irradiance the lamp sends toward positionWS (before the surface's cosine), and the unit direction to the lamp:
// inverse square with a smooth window to zero at the range, and a soft-edged cone.
float3 LfLampIrradiance(float3 positionWS, out float3 Lp)
{
    float3 lv = _LfLampPositionWS.xyz - positionWS;
    float d2 = max(dot(lv, lv), 1e-4);
    Lp = lv * rsqrt(d2);
    float range = max(_LfLampPositionWS.w, 0.01);
    float win = saturate(1.0 - (d2 * d2) / (range * range * range * range));
    float spot = 1.0;
    if (dot(_LfLampSpot.xyz, _LfLampSpot.xyz) > 0.0)
    {
        spot = smoothstep(_LfLampSpot.w, _LfLampCone.x, dot(-Lp, _LfLampSpot.xyz));
        spot *= spot;
    }
    return _LfLampColor.rgb * (win * win * spot / max(d2, 0.0025));
}

// The pool's bounce: a faint, even fill around the pool, so metal and dark parts on the table catch a little of the
// lamp from every side and stay findable at night, while things beyond the table stay dark.
float3 LfLampBounce(float3 positionWS)
{
    float3 lv = _LfLampBounceCentre.xyz - positionWS;
    float d2 = dot(lv, lv);
    float r = max(_LfLampBounce.w, 0.01);
    float win = saturate(1.0 - (d2 * d2) / (r * r * r * r));
    return _LfLampBounce.rgb * (win * win);
}

#endif
