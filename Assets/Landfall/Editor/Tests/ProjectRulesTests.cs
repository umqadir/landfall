using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Landfall.Editor.Tests
{
    /// <summary>Project structure rules read from the asmdef files and the build settings.</summary>
    public sealed class ProjectRulesTests
    {
        const string Common = "Landfall.Common";
        const string Sky = "Landfall.Sky";
        const string Play = "Landfall.Play";
        const string App = "Landfall.App";
        const string EditorAssembly = "Landfall.Editor";

        [Serializable]
        sealed class AsmDef
        {
            public string name;
            public string[] references = Array.Empty<string>();
            public string[] includePlatforms = Array.Empty<string>();
            public string[] defineConstraints = Array.Empty<string>();

            [NonSerialized] public string path;
            [NonSerialized] public string[] referenceNames;

            public bool IsEditorOnly => includePlatforms.Length == 1 && includePlatforms[0] == "Editor";
            public bool IsTestAssembly => defineConstraints.Contains("UNITY_INCLUDE_TESTS");
        }

        static Dictionary<string, AsmDef> s_AsmDefs;

        // Every asmdef under Assets/, with references resolved to assembly names ("GUID:..." references included).
        static Dictionary<string, AsmDef> AsmDefs()
        {
            if (s_AsmDefs != null) return s_AsmDefs;
            var all = AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".asmdef", StringComparison.Ordinal))
                .Select(p =>
                {
                    var def = JsonUtility.FromJson<AsmDef>(File.ReadAllText(p));
                    def.path = p;
                    return def;
                })
                .ToList();
            foreach (var def in all)
                def.referenceNames = def.references.Select(ResolveReference).ToArray();
            s_AsmDefs = all.ToDictionary(d => d.name);
            return s_AsmDefs;
        }

        static string ResolveReference(string reference)
        {
            if (!reference.StartsWith("GUID:", StringComparison.Ordinal)) return reference;
            var path = AssetDatabase.GUIDToAssetPath(reference.Substring("GUID:".Length));
            return string.IsNullOrEmpty(path) ? reference : JsonUtility.FromJson<AsmDef>(File.ReadAllText(path)).name;
        }

        static AsmDef Get(string name)
        {
            Assert.That(AsmDefs().ContainsKey(name), Is.True, $"assembly definition {name} exists under Assets/");
            return AsmDefs()[name];
        }

        [OneTimeTearDown]
        public void ForgetAsmDefs() => s_AsmDefs = null;

        [TestCase(Sky)]
        [TestCase(Play)]
        public void FeatureAssembly_DoesNotReferenceApp(string feature)
        {
            Assert.That(Get(feature).referenceNames, Has.No.Member(App), $"{feature} references");
        }

        [Test]
        public void Common_ReferencesNoFeatureOrAppAssembly()
        {
            Assert.That(Get(Common).referenceNames.Intersect(new[] { Sky, Play, App }), Is.Empty, $"{Common} references to Sky/Play/App");
        }

        [Test]
        public void OnlyEditorToolingAndEditorTests_ReferenceLandfallEditor()
        {
            Get(EditorAssembly);
            var offenders = AsmDefs().Values
                .Where(d => d.referenceNames.Contains(EditorAssembly))
                .Where(d => !d.IsEditorOnly || !(d.name.StartsWith(EditorAssembly + ".", StringComparison.Ordinal) || d.IsTestAssembly))
                .Select(d => $"{d.name} ({d.path})");
            Assert.That(offenders, Is.Empty,
                $"assemblies referencing {EditorAssembly} must be Editor-only and be {EditorAssembly}.* or a test assembly");
        }

        [Test]
        public void BuildSettings_MainIsTheOnlyEnabledScene()
        {
            var enabled = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path);
            Assert.That(enabled, Is.EqualTo(new[] { SceneBuilder.ScenePath }), "enabled scenes in Build Settings");
            Assert.That(File.Exists(SceneBuilder.ScenePath), Is.True, $"{SceneBuilder.ScenePath} exists");
        }
    }
}
