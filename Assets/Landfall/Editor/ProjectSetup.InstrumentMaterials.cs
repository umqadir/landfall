using System;
using System.Collections.Generic;
using System.Linq;
using Landfall.Play;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Editor
{
    // The shared instrument material set (Landfall.Play.InstrumentMaterials): one asset per contract name, all on the
    // Landfall/Instruments/Surface shader. The look of every material is defined here and nowhere else.
    public static partial class ProjectSetup
    {
        public const string InstrumentShaderPath = "Assets/Landfall/Shaders/Instruments/InstrumentSurface.shader";
        public const string InstrumentMaterialFolder = "Assets/Landfall/Art/Instruments/Resources/" + InstrumentMaterials.ResourceFolder;

        static readonly string[] s_PatternKeywords =
            { "_PATTERN_NONE", "_PATTERN_WOOD", "_PATTERN_TEAK", "_PATTERN_METAL", "_PATTERN_ENAMEL", "_PATTERN_FIBRE", "_PATTERN_WEAVE", "_PATTERN_ROPE" };

        sealed class MaterialSpec
        {
            public string Name;
            public Color Base;                       // sRGB
            public float Metallic, Roughness = 0.5f, F0 = 0.04f;
            public float Coat, CoatRoughness = 0.06f;
            public int Pattern;                      // index into s_PatternKeywords
            public Color PatternColor = Color.gray;  // sRGB
            public float Scale = 100f, Strength = 1f;
            public Vector3 Axis = Vector3.right;
            public float Anisotropy, Sheen;
            public Color Emission = Color.black;     // sRGB, times InstrumentLighting.LampGlow
            public bool Glass;
            public float Opacity = 1f;
        }

        const int None = 0, Wood = 1, Teak = 2, Metal = 3, EnamelPattern = 4, Fibre = 5, Weave = 6, RopePattern = 7;

        static IEnumerable<MaterialSpec> InstrumentMaterialSpecs() => new[]
        {
            // Metals: turned about local Y (lathe parts), lacquer coat on polished brass.
            new MaterialSpec { Name = InstrumentMaterials.Brass, Base = new Color(0.94f, 0.84f, 0.58f), Metallic = 1f, Roughness = 0.30f,
                Coat = 1f, CoatRoughness = 0.05f, Pattern = Metal, Scale = 2600f, Strength = 1f, Axis = Vector3.up, Anisotropy = 0.55f },
            new MaterialSpec { Name = InstrumentMaterials.BrassDark, Base = new Color(0.68f, 0.55f, 0.33f), Metallic = 1f, Roughness = 0.48f,
                Pattern = Metal, Scale = 1800f, Strength = 1.4f, Axis = Vector3.up, Anisotropy = 0.35f },
            new MaterialSpec { Name = InstrumentMaterials.Silver, Base = new Color(0.96f, 0.95f, 0.93f), Metallic = 1f, Roughness = 0.24f,
                Pattern = Metal, Scale = 3200f, Strength = 0.6f, Axis = Vector3.up, Anisotropy = 0.35f },
            new MaterialSpec { Name = InstrumentMaterials.Steel, Base = new Color(0.66f, 0.67f, 0.69f), Metallic = 1f, Roughness = 0.34f,
                Pattern = Metal, Scale = 2800f, Strength = 1f, Axis = Vector3.up, Anisotropy = 0.6f },
            new MaterialSpec { Name = InstrumentMaterials.Mirror, Base = new Color(0.93f, 0.94f, 0.95f), Metallic = 1f, Roughness = 0.03f },

            // Black crackle enamel: dark, semi-gloss wrinkles.
            new MaterialSpec { Name = InstrumentMaterials.Enamel, Base = new Color(0.028f, 0.029f, 0.031f), Roughness = 0.55f,
                Coat = 1f, CoatRoughness = 0.28f, Pattern = EnamelPattern, Scale = 650f, Strength = 1f },

            // Wood: varnished mahogany (grain along local X) and scrubbed teak.
            new MaterialSpec { Name = InstrumentMaterials.Wood, Base = new Color(0.46f, 0.19f, 0.085f), Roughness = 0.65f, F0 = 0.02f,
                Coat = 1f, CoatRoughness = 0.09f, Pattern = Wood, PatternColor = new Color(0.21f, 0.068f, 0.03f), Scale = 140f, Strength = 1f },
            new MaterialSpec { Name = InstrumentMaterials.Teak, Base = new Color(0.58f, 0.43f, 0.27f), Roughness = 0.88f, F0 = 0.03f,
                Pattern = Teak, PatternColor = new Color(0.60f, 0.57f, 0.52f), Scale = 260f, Strength = 1f },
            new MaterialSpec { Name = InstrumentMaterials.Caulk, Base = new Color(0.035f, 0.033f, 0.030f), Roughness = 0.75f,
                Pattern = Fibre, Scale = 500f, Strength = 0.3f },

            // Paint, enamel dial, paper.
            new MaterialSpec { Name = InstrumentMaterials.Paint, Base = new Color(0.90f, 0.89f, 0.85f), Roughness = 0.38f,
                Pattern = EnamelPattern, Scale = 320f, Strength = 0.15f },
            new MaterialSpec { Name = InstrumentMaterials.DialWhite, Base = new Color(0.93f, 0.92f, 0.87f), Roughness = 0.40f,
                Coat = 1f, CoatRoughness = 0.04f, Pattern = EnamelPattern, Scale = 420f, Strength = 0.06f },
            new MaterialSpec { Name = InstrumentMaterials.Paper, Base = new Color(0.90f, 0.87f, 0.78f), Roughness = 0.88f, F0 = 0.03f,
                Pattern = Fibre, Scale = 420f, Strength = 0.08f },

            // Textiles and rubber.
            new MaterialSpec { Name = InstrumentMaterials.Felt, Base = new Color(0.08f, 0.19f, 0.12f), Roughness = 0.95f, F0 = 0.02f,
                Sheen = 0.7f, Pattern = Fibre, Scale = 650f, Strength = 0.5f },
            new MaterialSpec { Name = InstrumentMaterials.Rope, Base = new Color(0.74f, 0.66f, 0.50f), Roughness = 0.88f, F0 = 0.03f,
                Sheen = 0.25f, Pattern = RopePattern, Scale = 45f, Strength = 1f },
            new MaterialSpec { Name = InstrumentMaterials.Canvas, Base = new Color(0.80f, 0.76f, 0.66f), Roughness = 0.86f, F0 = 0.03f,
                Sheen = 0.15f, Pattern = Weave, Scale = 900f, Strength = 0.8f },
            new MaterialSpec { Name = InstrumentMaterials.Rubber, Base = new Color(0.035f, 0.035f, 0.035f), Roughness = 0.62f,
                Sheen = 0.35f, Pattern = Fibre, Scale = 900f, Strength = 0.3f },

            // Transparent glass (premultiplied); shade tint can be overridden per renderer.
            new MaterialSpec { Name = InstrumentMaterials.Glass, Base = new Color(0.86f, 0.93f, 0.95f), Roughness = 0.04f,
                Glass = true, Opacity = 0.05f },
            new MaterialSpec { Name = InstrumentMaterials.GlassShade, Base = new Color(0.10f, 0.30f, 0.15f), Roughness = 0.04f,
                Glass = true, Opacity = 0.62f },

            // Chart lamp lens: red glass, glows with the lamp.
            new MaterialSpec { Name = InstrumentMaterials.LampRed, Base = new Color(0.45f, 0.03f, 0.02f), Roughness = 0.25f,
                Coat = 1f, CoatRoughness = 0.04f, Emission = new Color(0.86f, 0.09f, 0.04f) },
        };

        static void ApplyInstrumentMaterials()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(InstrumentShaderPath)
                ?? throw new InvalidOperationException(InstrumentShaderPath + " not found.");
            EnsureFolder(InstrumentMaterialFolder);
            var specs = InstrumentMaterialSpecs().ToList();
            var missing = InstrumentMaterials.Names.Except(specs.Select(s => s.Name)).ToList();
            if (missing.Count > 0) throw new InvalidOperationException("No material spec for: " + string.Join(", ", missing));
            foreach (var spec in specs) ApplyInstrumentMaterial(shader, spec);
        }

        static void ApplyInstrumentMaterial(Shader shader, MaterialSpec s)
        {
            var path = $"{InstrumentMaterialFolder}/{s.Name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = s.Name };
                AssetDatabase.CreateAsset(m, path);
                s_Changes.Add("created " + path);
            }
            else if (m.shader != shader)
            {
                m.shader = shader;
                s_Changes.Add(path + ".shader");
            }

            SetMaterialColor(m, "_BaseColor", s.Base);
            SetMaterialFloat(m, "_Metallic", s.Metallic);
            SetMaterialFloat(m, "_Roughness", s.Roughness);
            SetMaterialFloat(m, "_Specular", s.F0);
            SetMaterialFloat(m, "_CoatStrength", s.Coat);
            SetMaterialFloat(m, "_CoatRoughness", s.CoatRoughness);
            SetMaterialFloat(m, "_Pattern", s.Pattern);
            SetMaterialColor(m, "_PatternColor", s.PatternColor);
            SetMaterialFloat(m, "_PatternScale", s.Scale);
            SetMaterialFloat(m, "_PatternStrength", s.Strength);
            SetMaterialVector(m, "_PatternAxis", s.Axis.normalized);
            SetMaterialFloat(m, "_Anisotropy", s.Anisotropy);
            SetMaterialFloat(m, "_Sheen", s.Sheen);
            SetMaterialColor(m, "_EmissionColor", s.Emission);
            SetMaterialFloat(m, "_Opacity", s.Opacity);
            SetMaterialFloat(m, "_Glass", s.Glass ? 1f : 0f);
            for (int i = 0; i < s_PatternKeywords.Length; i++)
                SetMaterialKeyword(m, s_PatternKeywords[i], i == s.Pattern);
            SetMaterialKeyword(m, "_SURFACE_GLASS", s.Glass);

            SetMaterialFloat(m, "_SrcBlend", (float)BlendMode.One);
            SetMaterialFloat(m, "_DstBlend", (float)(s.Glass ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            SetMaterialFloat(m, "_ZWrite", s.Glass ? 0f : 1f);
            int queue = s.Glass ? (int)RenderQueue.Transparent : -1;
            if (m.renderQueue != (queue < 0 ? shader.renderQueue : queue)) { m.renderQueue = queue; s_Changes.Add($"{m.name}.renderQueue={queue}"); }
            var tag = s.Glass ? "Transparent" : "Opaque";
            if (m.GetTag("RenderType", false) != tag) { m.SetOverrideTag("RenderType", s.Glass ? tag : ""); s_Changes.Add($"{m.name}.RenderType={tag}"); }
            if (m.GetShaderPassEnabled("DepthOnly") == s.Glass) { m.SetShaderPassEnabled("DepthOnly", !s.Glass); s_Changes.Add($"{m.name}.DepthOnly={!s.Glass}"); }
            if (m.enableInstancing) { m.enableInstancing = false; s_Changes.Add($"{m.name}.instancing=off"); } // SRP Batcher instead
            EditorUtility.SetDirty(m);
        }

        static void SetMaterialVector(Material m, string prop, Vector4 v)
        {
            if (m.GetVector(prop) == v) return;
            m.SetVector(prop, v);
            s_Changes.Add($"{m.name}.{prop}");
        }

        static void SetMaterialKeyword(Material m, string keyword, bool on)
        {
            if (m.IsKeywordEnabled(keyword) == on) return;
            if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword);
            s_Changes.Add($"{m.name}.{keyword}={on}");
        }
    }
}
