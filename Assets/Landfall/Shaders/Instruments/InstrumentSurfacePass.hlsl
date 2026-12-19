// Landfall instruments: forward pass of InstrumentSurface.shader.
#ifndef LANDFALL_INSTRUMENT_SURFACE_PASS_INCLUDED
#define LANDFALL_INSTRUMENT_SURFACE_PASS_INCLUDED

#include "InstrumentSurfaceInput.hlsl"
#include "InstrumentSurfaceLighting.hlsl"
#include "InstrumentSurfacePatterns.hlsl"

struct Attributes
{
    float4 positionOS : POSITION;
    float3 normalOS   : NORMAL;
    float4 color      : COLOR;      // r = baked ambient occlusion, white = open
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS   : TEXCOORD1;
    float3 positionOS : TEXCOORD2;
    float4 normalOSAo : TEXCOORD3;  // xyz object normal, w ambient occlusion
    half3 envZenith   : TEXCOORD4;
    half3 envHorizon  : TEXCOORD5;
    half3 envGround   : TEXCOORD6;
    UNITY_VERTEX_INPUT_INSTANCE_ID
    UNITY_VERTEX_OUTPUT_STEREO
};

Varyings InstrumentVertex(Attributes input)
{
    Varyings o = (Varyings)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, o);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

    o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
    o.positionCS = TransformWorldToHClip(o.positionWS);
    o.normalWS = TransformObjectToWorldNormal(input.normalOS);
    o.positionOS = input.positionOS.xyz;
    o.normalOSAo = float4(input.normalOS, saturate(input.color.r));

    // The ambient probe seen up, level and down: the colours the analytic environment is built from. Constant per
    // object; evaluated here so the fragment shader does one SH lookup, not four.
    o.envZenith = SampleSH(float3(0, 1, 0));
    o.envHorizon = 0.5 * (SampleSH(float3(0.7071, 0, 0.7071)) + SampleSH(float3(-0.7071, 0, -0.7071)));
    o.envGround = SampleSH(float3(0, -1, 0));
    return o;
}

LfSurface LfBaseSurface()
{
    LfSurface s;
    s.albedo = _BaseColor.rgb;
    s.metallic = _Metallic;
    s.roughness = _Roughness;
    s.f0 = _Specular;
    s.coat = _CoatStrength;
    s.coatRoughness = _CoatRoughness;
    s.sheen = _Sheen;
    s.anisotropy = 0.0;
    s.tangentOS = float3(0, 0, 0);
    s.bumpOS = float3(0, 0, 0);
    s.coatFollowsBump = 0.0;
    return s;
}

// Geometric specular anti-aliasing (Kaplanyan/Tokuyoshi): widen the lobe by the pixel's normal variance.
float LfFilteredA2(float roughness, float3 N)
{
    float3 du = ddx(N), dv = ddy(N);
    float variance = 0.25 * (dot(du, du) + dot(dv, dv));
    float a = roughness * roughness;
    return saturate(a * a + min(2.0 * variance, 0.18));
}

half4 InstrumentFragment(Varyings input) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

    float3 nOS = normalize(input.normalOSAo.xyz);
    float ao = input.normalOSAo.w;

    LfSurface s = LfBaseSurface();
    LfApplyPattern(s, input.positionOS, nOS);

    float3 Ngeo = normalize(input.normalWS);
    float3 bumpT = s.bumpOS - dot(s.bumpOS, nOS) * nOS;
    float3 N = dot(bumpT, bumpT) > 0.0 ? normalize(TransformObjectToWorldNormal(nOS - bumpT)) : Ngeo;
    float3 V = normalize(GetCameraPositionWS() - input.positionWS);
    float NoV = max(dot(N, V), 1e-4);

    LfEnvironment env;
    env.zenith = input.envZenith;
    env.horizon = input.envHorizon;
    env.ground = input.envGround;
    env.lightDir = _MainLightPosition.xyz;
    env.lightColor = _MainLightColor.rgb;

    float3 L = _MainLightPosition.xyz;
    float3 Lc = _MainLightColor.rgb;
    float3 H = normalize(L + V);
    float NoL = saturate(dot(N, L));
    float NoH = saturate(dot(N, H));
    float VoH = saturate(dot(V, H));

    float3 diffuseAlbedo = s.albedo * (1.0 - s.metallic);
    float3 f0 = lerp(s.f0.xxx, s.albedo, s.metallic);
    float a2 = LfFilteredA2(s.roughness, N);
    float filteredRoughness = sqrt(sqrt(a2));

    // Specular occlusion from the baked AO (Lagarde).
    float specAo = saturate(pow(abs(NoV + ao), exp2(-16.0 * a2 - 1.0)) - 1.0 + ao);

    // ---- base layer
    float3 bounce = LfLampOn() ? LfLampBounce(input.positionWS) : float3(0, 0, 0);
    float3 ambient = (SampleSH(N) + bounce) * ao;
    float3 diffuse = diffuseAlbedo * (ambient + Lc * NoL);

    float spec;
    UNITY_BRANCH
    if (abs(s.anisotropy) > 0.01)
    {
        float3 T = TransformObjectToWorldDir(s.tangentOS, false);
        T = normalize(T - dot(T, N) * N + 1e-6);
        float3 B = cross(N, T);
        float a = sqrt(a2);
        float at = max(a * (1.0 - s.anisotropy), 0.003);
        float ab = max(a * (1.0 + s.anisotropy), 0.003);
        spec = LfSpecGGXAniso(at, ab, H, L, V, N, T, B);
    }
    else
    {
        spec = LfSpecGGX(a2, NoH, NoV, NoL);
    }
    float3 Fl = LfFresnel(f0, VoH);
    float3 direct = Fl * spec * NoL * Lc;

    float3 R = reflect(-V, N);
    float2 ab = LfEnvBRDF(filteredRoughness, NoV);
    float3 envSpec = (LfEnvironmentColor(env, R, filteredRoughness) + bounce) * (f0 * ab.x + ab.y) * specAo;

    // Cloth sheen (felt, rubber): a soft rim lit by ambient and the main light.
    float rim = LfPow5(1.0 - NoV) * s.sheen;
    float3 sheen = s.albedo * rim * (ambient * 1.5 + Lc * saturate(dot(N, L) * 0.5 + 0.5));

    // Red chart lamp: one analytic spot light (LfLamp.hlsl).
    float3 lampDiffuse = 0, lampSpec = 0;
    float3 Lp = float3(0, 1, 0), E = 0;
    bool lampOn = LfLampOn();
    UNITY_BRANCH
    if (lampOn)
    {
        E = LfLampIrradiance(input.positionWS, Lp);
        float3 Hp = normalize(Lp + V);
        float NoLp = saturate(dot(N, Lp));
        lampDiffuse = diffuseAlbedo * E * NoLp;
        lampSpec = LfFresnel(f0, saturate(dot(V, Hp))) * LfSpecGGX(a2, saturate(dot(N, Hp)), NoV, NoLp) * NoLp * E;
    }

    float3 baseColor = diffuse + direct + envSpec + sheen + lampDiffuse + lampSpec;

    // ---- clear coat (varnish, lacquer, enamel gloss)
    float3 coatColor = 0;
    float coatF = 0;
    UNITY_BRANCH
    if (s.coat > 0.0)
    {
        float3 Nc = s.coatFollowsBump > 0.5 ? N : Ngeo;
        float NoVc = max(dot(Nc, V), 1e-4);
        float ca2 = LfFilteredA2(s.coatRoughness, Nc);
        coatF = s.coat * LfFresnel(0.04, NoVc).x;
        float NoLc = saturate(dot(Nc, L));
        float cspec = LfSpecGGX(ca2, saturate(dot(Nc, H)), NoVc, NoLc);
        float cf = LfFresnel(0.04, VoH).x * s.coat;
        float2 cab = LfEnvBRDF(sqrt(sqrt(ca2)), NoVc);
        float3 Rc = reflect(-V, Nc);
        float cSpecAo = saturate(pow(abs(NoVc + ao), exp2(-16.0 * ca2 - 1.0)) - 1.0 + ao);
        coatColor = cf * cspec * NoLc * Lc
                  + LfEnvironmentColor(env, Rc, sqrt(sqrt(ca2))) * (0.04 * cab.x + cab.y) * s.coat * cSpecAo;
        UNITY_BRANCH
        if (lampOn)
        {
            float3 Hp = normalize(Lp + V);
            float NoLp = saturate(dot(Nc, Lp));
            coatColor += E * NoLp * s.coat * LfFresnel(0.04, saturate(dot(V, Hp))).x
                       * LfSpecGGX(ca2, saturate(dot(Nc, Hp)), NoVc, NoLp);
        }
    }

    float3 color = baseColor * (1.0 - coatF) + coatColor;
    color += _EmissionColor.rgb * _LfLampGlow;

    float alpha = 1.0;
#if defined(_SURFACE_GLASS)
    // Premultiplied: the body (tint, scattering) scales with opacity; reflections add on top and make the pane
    // more opaque at grazing angles.
    float Fv = LfFresnel(0.04, NoV).x;
    float3 body = (diffuse + sheen + lampDiffuse) * _Opacity;
    color = (body + direct + envSpec + lampSpec) * (1.0 - coatF) + coatColor;
    alpha = saturate(_Opacity + Fv * (1.0 - _Opacity));
#endif

    return half4(LfShoulder(color), alpha);
}

#endif
