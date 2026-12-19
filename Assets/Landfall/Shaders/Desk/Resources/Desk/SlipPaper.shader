// Sight slip paper: cream stock with a faint fibre, the printed hairline form (rules passed as rectangles in
// millimetres and box-filtered against the pixel footprint, so hairlines stay crisp and never alias), the sight's
// index-colour band, the pencilled limb mark by the body name, and the hover / pressed / active washes on one cell each. Carries its own shading: wrapped
// diffuse from the main light plus ambient plus a self-illumination floor, so it reads under any sky and under the
// red chart lamp. uv0 = paper position in millimetres (x right, y away from the reader).
Shader "Landfall/Desk/SlipPaper"
{
    Properties
    {
        _PaperColor ("Paper", Color) = (0.86, 0.82, 0.71, 1)
        _InkColor ("Printed ink", Color) = (0.32, 0.20, 0.12, 1)
        _BandColor ("Index colour", Color) = (0.70, 0.22, 0.18, 1)
        _BandWidth ("Index band width (mm)", Float) = 3
        _FibreAmount ("Fibre contrast", Range(0, 0.2)) = 0.045
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.10
        _HoverRect ("Hover cell (mm: x0 y0 x1 y1)", Vector) = (0, 0, 0, 0)
        _HoverAmount ("Hover amount", Range(0, 1)) = 0
        _ActiveRect ("Active cell (mm: x0 y0 x1 y1)", Vector) = (0, 0, 0, 0)
        _ActiveAmount ("Active amount", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "SlipPaper"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Assets/Landfall/Shaders/Instruments/LfLamp.hlsl"

            #define SLIP_MAX_RULES 40

            CBUFFER_START(UnityPerMaterial)
                half4 _PaperColor;
                half4 _InkColor;
                half4 _BandColor;
                float _BandWidth;
                half _FibreAmount;
                half _SelfIllum;
                float4 _HoverRect;
                half _HoverAmount;
                float4 _ActiveRect;
                half _ActiveAmount;
            CBUFFER_END

            // Printed rules: rectangle in mm (x0, y0, x1, y1) and ink strength. Set per slip by SightSlips.
            float4 _Rules[SLIP_MAX_RULES];
            float _RuleInk[SLIP_MAX_RULES];
            float _RuleCount;
            // Limb mark, pencilled: disc centre (mm), radius (mm), side (-1 bar under: lower limb; +1 bar over: upper; 0 none).
            float4 _LimbMark;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 mm : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.mm = v.uv;
                return o;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Noise octave of cell size `cellMm`, faded to its mean as the pixel footprint approaches the cell size.
            float Octave(float2 mm, float2 stretch, float cellMm, float footprintMm)
            {
                float fade = saturate(1.5 - footprintMm / cellMm);
                return (ValueNoise(mm * stretch / cellMm) - 0.5) * fade;
            }

            // Box-filtered coverage of an axis-aligned rectangle by the pixel footprint (2h on each axis).
            float RectCoverage(float2 p, float2 h, float4 r)
            {
                float2 lo = max(p - h, r.xy);
                float2 hi = min(p + h, r.zw);
                float2 c = saturate((hi - lo) / (2.0 * h));
                return c.x * c.y;
            }

            // Soft rounded rectangle mask for the cell washes.
            float CellMask(float2 p, float4 r, float radius, float soft)
            {
                float2 c = 0.5 * (r.xy + r.zw);
                float2 e = 0.5 * (r.zw - r.xy) - radius;
                float2 q = abs(p - c) - e;
                float d = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                return 1.0 - smoothstep(-soft, soft, d);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.mm;
                float2 fw = max(fwidth(p), 1e-4);
                float2 h = 0.5 * fw;
                float footprint = max(fw.x, fw.y);

                // Stock: two fibre octaves along the machine direction plus a broad cloud, all low contrast.
                float fibre = Octave(p, float2(1.0, 0.35), 0.45, footprint) * 0.9
                            + Octave(p + 17.0, float2(0.6, 0.25), 1.6, footprint) * 0.8
                            + Octave(p + 41.0, float2(1.0, 1.0), 14.0, footprint) * 0.9;
                half3 albedo = _PaperColor.rgb * (1.0 + _FibreAmount * fibre);

                // Index-colour band along the left edge, printed into the stock.
                float band = 1.0 - saturate((p.x - _BandWidth) / fw.x + 0.5);
                albedo = lerp(albedo, _BandColor.rgb * (1.0 + 0.5 * _FibreAmount * fibre), band * 0.92);

                // Cell washes: hover is a soft shade, active a highlighter stroke in the index colour.
                // Hover and contact: a light wash of the index colour's hue. Active: a highlighter stroke of it with a
                // solid tick at the cell's left edge. Hue at full brightness, so the washes tint and never dirty.
                half3 hue = _BandColor.rgb / max(max(_BandColor.r, _BandColor.g), max(_BandColor.b, 1e-3));
                float hover = CellMask(p, _HoverRect, 1.4, 0.6) * _HoverAmount;
                albedo *= lerp(half3(1, 1, 1), lerp(half3(1, 1, 1), hue, 0.42) * 0.97, hover);
                float active = CellMask(p, _ActiveRect, 1.4, 0.45) * _ActiveAmount;
                albedo *= lerp(half3(1, 1, 1), lerp(half3(1, 1, 1), hue, 0.55), active);
                float4 tick = float4(_ActiveRect.x + 0.5, _ActiveRect.y + 1.6, _ActiveRect.x + 1.3, _ActiveRect.w - 1.6);
                albedo = lerp(albedo, _BandColor.rgb * 0.9, RectCoverage(p, h, tick) * _ActiveAmount);

                // Printed form.
                float ink = 0.0;
                int ruleCount = (int)_RuleCount;
                [loop] for (int k = 0; k < ruleCount; k++)
                {
                    float cov = RectCoverage(p, h, _Rules[k]) * _RuleInk[k];
                    ink = 1.0 - (1.0 - ink) * (1.0 - cov);
                }
                albedo = lerp(albedo, _InkColor.rgb, ink * 0.92);

                if (_LimbMark.w != 0.0)
                {
                    float r = _LimbMark.z;
                    float disc = saturate((r - length(p - _LimbMark.xy)) / footprint + 0.5);
                    float barY = _LimbMark.y + sign(_LimbMark.w) * (r + 0.9);
                    float4 bar = float4(_LimbMark.x - 1.35 * r, barY - 0.45, _LimbMark.x + 1.35 * r, barY + 0.45);
                    float pencil = max(disc, RectCoverage(p, h, bar));
                    albedo = lerp(albedo, half3(0.02, 0.02, 0.025), pencil);
                }

                // Shading: wrapped diffuse (paper scatters), ambient, and a floor that keeps it readable in the dark.
                Light light = GetMainLight();
                float3 n = normalize(i.normalWS);
                half ndl = saturate((dot(n, light.direction) + 0.35) / 1.35);
                half3 ambient = SampleSH(n);
                half3 lighting = light.color * ndl + ambient + _SelfIllum;
                if (LfLampOn())
                {
                    float3 Lp;
                    float3 E = LfLampIrradiance(i.positionWS, Lp);
                    lighting += E * saturate((dot(n, Lp) + 0.35) / 1.35);
                }
                half3 colour = albedo * lighting;
                return half4(colour, 1.0);
            }
            ENDHLSL
        }
    }
}
