// Sight slip text: TextMeshPro meshes (LiberationSans SDF atlas in _MainTex, atlas uv in uv0.xy) drawn as ink on
// the paper. One shader for both inks: printed (sepia, upright, crisp) and pencilled (dark graphite, heavier, with
// the paper's tooth showing through; optional slant and per-glyph wobble, off by default in SightSlips). The edge is anti-aliased per pixel from
// the screen-space gradient of the distance field, so it stays sharp at the oblique angle the slip is read at.
// _Reveal is an object-space x: glyphs left of it are written, right of it not yet (the write-in on arrival).
// _GradientScale, _WeightNormal, _WeightBold and _ScaleRatioA exist only so TextMeshPro treats this as an SDF
// material (padding, and fallback-font materials built from this one); the shader does not use them.
Shader "Landfall/Desk/SlipInk"
{
    Properties
    {
        _MainTex ("Font atlas", 2D) = "white" {}
        _FaceColor ("Ink", Color) = (0.30, 0.19, 0.11, 1)
        _Dilate ("Weight (distance-field offset)", Range(-0.2, 0.25)) = 0
        _Grain ("Paper tooth in the stroke", Range(0, 1)) = 0
        _Sheen ("Graphite sheen", Range(0, 1)) = 0
        _Slant ("Slant (tan)", Range(0, 0.4)) = 0
        _Jitter ("Per-glyph wobble (object units)", Range(0, 1)) = 0
        _SelfIllum ("Self-illumination floor", Range(0, 1)) = 0.10
        _Reveal ("Write-in edge (object x)", Float) = 100000
        _RevealSoft ("Write-in edge width (object units)", Float) = 3
        _GradientScale ("Gradient scale (TMP)", Float) = 10
        _TextureWidth ("Texture width (TMP)", Float) = 1024
        _TextureHeight ("Texture height (TMP)", Float) = 1024
        _WeightNormal ("Weight normal (TMP)", Float) = 0
        _WeightBold ("Weight bold (TMP)", Float) = 0.5
        _ScaleRatioA ("Scale ratio A (TMP)", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "SlipInk"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _FaceColor;
                float _Dilate;
                half _Grain;
                half _Sheen;
                float _Slant;
                float _Jitter;
                half _SelfIllum;
                float _Reveal;
                float _RevealSoft;
                float _GradientScale;
                float _TextureWidth;
                float _TextureHeight;
                float _WeightNormal;
                float _WeightBold;
                float _ScaleRatioA;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                uint vertexId : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float objectX : TEXCOORD3;
                half alpha : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash11(float x)
            {
                x = frac(x * 0.1031);
                x *= x + 33.33;
                x *= x + x;
                return frac(x);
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

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 pos = v.positionOS.xyz;
                o.objectX = pos.x;
                // Hand: each glyph (four vertices) gets its own small slant and baseline wobble, seeded by the
                // glyph's index and the text object's place, so the same row always wobbles the same way.
                float3 origin = TransformObjectToWorld(float3(0, 0, 0));
                float seed = dot(floor(origin * 1000.0), float3(0.137, 0.731, 0.419));
                float glyph = (float)(v.vertexId >> 2);
                float h1 = Hash11(glyph * 1.37 + seed);
                float h2 = Hash11(glyph * 2.91 + seed + 7.0);
                float slant = _Slant * (1.0 + (h1 - 0.5) * 0.5);
                pos.x += pos.y * slant;
                pos.y += (h2 - 0.5) * _Jitter;

                o.positionWS = TransformObjectToWorld(pos);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(float3(0, 0, -1));
                o.uv = v.uv.xy;
                o.alpha = v.color.a;
                return o;
            }

            half4 frag(Varyings i, bool frontFace : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float d = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                float g = max(length(float2(ddx(d), ddy(d))), 1e-4);
                half a = saturate((d - 0.5 + _Dilate) / g + 0.5);

                // Paper tooth: graphite misses the valleys. Sub-millimetre cells, faded out before they alias.
                float2 mm = i.positionWS.xz * 1000.0;
                float footprint = max(max(fwidth(mm.x), fwidth(mm.y)), 1e-4);
                float tooth = ValueNoise(mm / 0.22) * 0.6 + ValueNoise(mm / 0.09 + 3.1) * 0.4;
                float toothFade = saturate(1.6 - footprint / 0.18);
                a *= 1.0 - _Grain * toothFade * smoothstep(0.55, 0.95, tooth) * 0.55;
                // Away from the tooth scale the stroke reads a touch lighter, as graphite does.
                a *= 1.0 - _Grain * (1.0 - toothFade) * 0.10;

                a *= saturate((_Reveal - i.objectX) / max(_RevealSoft, 1e-3) + 0.5);
                a *= i.alpha * _FaceColor.a;

                float3 n = normalize(i.normalWS) * (frontFace ? 1.0 : -1.0);
                Light light = GetMainLight();
                half ndl = saturate((dot(n, light.direction) + 0.35) / 1.35);
                half3 ambient = SampleSH(n);
                half3 colour = _FaceColor.rgb * (light.color * ndl + ambient + _SelfIllum);

                // Graphite gleams where the light glances off it toward the eye.
                float3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 halfDir = normalize(viewDir + light.direction);
                half spec = pow(saturate(dot(n, halfDir)), 20.0);
                colour += _Sheen * spec * 0.35 * light.color;

                return half4(colour, a);
            }
            ENDHLSL
        }
    }
}
