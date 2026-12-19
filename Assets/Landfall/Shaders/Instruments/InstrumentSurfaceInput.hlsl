// Landfall instruments: per-material properties of InstrumentSurface.shader (one UnityPerMaterial cbuffer, shared
// by every pass so the SRP Batcher accepts it).
#ifndef LANDFALL_INSTRUMENT_SURFACE_INPUT_INCLUDED
#define LANDFALL_INSTRUMENT_SURFACE_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _BaseColor;
    float4 _PatternColor;
    float4 _PatternAxis;
    float4 _EmissionColor;
    float _Metallic;
    float _Roughness;
    float _Specular;
    float _CoatStrength;
    float _CoatRoughness;
    float _PatternScale;
    float _PatternStrength;
    float _Anisotropy;
    float _Sheen;
    float _Opacity;
    float _Pattern;
    float _SrcBlend;
    float _DstBlend;
    float _ZWrite;
CBUFFER_END

#endif
