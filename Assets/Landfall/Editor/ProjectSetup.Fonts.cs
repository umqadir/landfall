using System;
using TMPro;
using UnityEditor;

namespace Landfall.Editor
{
    // TextMeshPro glyphs drawn at run time beyond LiberationSans SDF's static set (Latin-1 and punctuation): the minus
    // sign of DeskFormat and the Greek letters of Bayer star names (SkyPointing). They are baked once into the stock
    // fallback font asset, which is then made static, so a player build never grows an atlas at run time and the asset
    // stops changing in git. Add a character here when run-time text starts using one.
    public static partial class ProjectSetup
    {
        public const string FallbackFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF - Fallback.asset";
        public const string RuntimeExtraGlyphs = "−αβγδεζηθικλμνξοπρςστυφχψω";

        public static void ApplyStaticFontGlyphs()
        {
            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FallbackFontPath)
                ?? throw new InvalidOperationException($"Font asset {FallbackFontPath} not found (TMP Essential Resources).");
            bool complete = true;
            foreach (char c in RuntimeExtraGlyphs) complete &= font.HasCharacter(c);
            if (complete && font.atlasPopulationMode == AtlasPopulationMode.Static) return;

            font.atlasPopulationMode = AtlasPopulationMode.Dynamic;
            if (!font.TryAddCharacters(RuntimeExtraGlyphs, out string missing))
                throw new InvalidOperationException($"{FallbackFontPath}: could not add '{missing}'.");
            font.atlasPopulationMode = AtlasPopulationMode.Static;
            var so = new SerializedObject(font);
            so.FindProperty("m_ClearDynamicDataOnBuild").boolValue = false;  // no public setter; a build must keep the glyphs
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(font);
            AssetDatabase.SaveAssets();
            s_Changes.Add($"fallback font static with {RuntimeExtraGlyphs.Length} baked glyphs");
        }
    }
}
